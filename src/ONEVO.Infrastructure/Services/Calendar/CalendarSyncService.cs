using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.RepositoryInterfaces;
using ONEVO.Application.Features.Calendar.ServiceInterfaces;
using ONEVO.Application.Features.Calendar.Services;
using ONEVO.Application.Features.WorkManagement.Meetings.RepositoryInterfaces;
using IEmployeeRepository = ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces.IEmployeeRepository;
using ONEVO.Domain.Features.Calendar.Entities;
using ONEVO.Domain.Common;

namespace ONEVO.Infrastructure.Services.Calendar;

public sealed class CalendarSyncService(
    IExternalCalendarConnectionRepository connections,
    IExternalCalendarEventLinkRepository links,
    ICalendarEventRepository events,
    ICalendarConnectionTokenProvider tokenProvider,
    IGoogleCalendarClient googleClient,
    IMicrosoftGraphCalendarClient msClient,
    IEncryptionService encryption,
    IUnitOfWork unitOfWork,
    ILogger<CalendarSyncService> logger,
    ICalendarNotificationSender? notifications = null,
    IEmployeeRepository? employees = null,
    IMeetingRepository? meetings = null,
    IDateTimeProvider? clock = null)
    : ICalendarSyncService
{
    /// <summary>"Now" for the sync windows, from the app clock when one is injected (tests pin it), else the system clock.</summary>
    private DateTimeOffset WindowNow => clock?.UtcNow ?? DateTimeOffset.UtcNow;

    // Links that turned into a two-way conflict during the current run (plan C1 P1-6).
    private int _newConflicts;
    // Meeting-occurrence copies the pull of this run saw deleted remotely: the push creates them again.
    private readonly HashSet<Guid> _remotelyDeletedMeetingLinks = [];

    private static readonly TimeSpan SyncWindowPast = TimeSpan.FromDays(30);
    private static readonly TimeSpan SyncWindowFuture = TimeSpan.FromDays(180);
    private const int BatchLimitPerConnection = 200;

    // This method deliberately does NOT wrap its writes in unitOfWork.ExecuteInTransactionAsync
    // the way every CQRS command handler does - it runs one connection's whole pull+push cycle as
    // a single unit of work bounded by the single SaveChangesAsync call at the end of this method,
    // which is the correct granularity here (a background job syncing one connection, not a
    // user-facing request/response). This is a deliberate deviation from the Global Constraint for
    // CQRS command handlers, not an oversight.
    public async Task SyncConnectionAsync(Guid tenantId, Guid connectionId, CancellationToken ct)
    {
        var connection = await connections.GetTrackedByIdForTenantAsync(tenantId, connectionId, ct);
        if (connection is null || connection.SyncDirection == CalendarSyncDirections.Disabled)
            return;

        // Structural guard, not just a SyncDirection check: Task 2 relies on Zoom connections being
        // created with SyncDirection = Disabled to keep them out of this calendar-sync path, but a
        // connection owner can change SyncDirection afterward via UpdateCalendarConnectionCommand.
        // Without this explicit Provider allow-list, a Zoom connection whose direction was changed
        // away from Disabled would fall into the "microsoft" branch below (since it isn't
        // GoogleCalendar) and drive Microsoft Graph calls with a Zoom access token. Zoom connections
        // are meeting-only - there is no calendar to sync for them at all.
        if (connection.Provider != CalendarExternalSources.GoogleCalendar && connection.Provider != CalendarExternalSources.OutlookCalendar)
            return;

        _newConflicts = 0;
        _remotelyDeletedMeetingLinks.Clear();
        var oauthProvider = connection.Provider == CalendarExternalSources.GoogleCalendar ? "google" : "microsoft";

        var accessToken = await tokenProvider.GetFreshAccessTokenAsync(connection, oauthProvider, ct);
        if (accessToken is null)
            return; // refresh failed - GetFreshAccessTokenAsync already marked ReauthRequired and saved.

        try
        {
            if (connection.SyncDirection is CalendarSyncDirections.PullOnly or CalendarSyncDirections.TwoWay)
                await PullAsync(connection, accessToken, ct);

            // PushAsync returns the watermark to advance LastSuccessfulSyncAt to: DateTimeOffset.UtcNow
            // when every pending manual event was pushed this run, or the timestamp of the last event
            // actually pushed when the batch was truncated by BatchLimitPerConnection - advancing to
            // UtcNow unconditionally in that case would skip the untransmitted remainder forever, since
            // this same field is the "since" cursor PushAsync reads on the next run.
            DateTimeOffset? pushWatermark = null;
            if (connection.SyncDirection is CalendarSyncDirections.PushOnly or CalendarSyncDirections.TwoWay)
            {
                pushWatermark = await PushAsync(connection, accessToken, ct);
                await PushMeetingOccurrencesAsync(connection, accessToken, ct);
            }

            connection.LastSyncedAt = DateTimeOffset.UtcNow;
            connection.LastSuccessfulSyncAt = pushWatermark ?? DateTimeOffset.UtcNow;
            connection.FailureCount = 0;
            connection.LastError = null;
            // Recover a connection that was previously Failed (3 consecutive failures) or
            // ReauthRequired (a token refresh that has since started succeeding again) - without
            // this, EfExternalCalendarConnectionRepository.GetActiveAsync's exclusion of Failed
            // connections would permanently strand it outside all future automatic syncs even after
            // the underlying issue (transient provider outage, expired-then-renewed grant) resolves.
            // A no-op when already Active.
            connection.Status = ExternalCalendarConnectionStatuses.Active;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Calendar sync failed for connection {ConnectionId}.", connection.Id);
            connection.FailureCount++;
            connection.LastError = ex.Message;
            connection.LastSyncedAt = DateTimeOffset.UtcNow;
            if (connection.FailureCount >= ExternalCalendarConnectionStatuses.MaxConsecutiveFailures)
            {
                // The owner hears about it once, on the run that turns the connection Failed (plan C1 P1-6).
                if (notifications is not null && connection.Status != ExternalCalendarConnectionStatuses.Failed)
                    await notifications.NotifyConnectionProblemAsync(connection.TenantId, connection.UserId,
                        CalendarProviderLabels.For(connection.Provider), "failed", ct);
                connection.Status = ExternalCalendarConnectionStatuses.Failed;
            }
        }

        if (notifications is not null && _newConflicts > 0)
            await notifications.NotifyConnectionProblemAsync(connection.TenantId, connection.UserId,
                CalendarProviderLabels.For(connection.Provider), "sync_conflict", ct);
        connections.Update(connection);
        await unitOfWork.SaveChangesAsync(ct);
    }

    private async Task PullAsync(ExternalCalendarConnection connection, string accessToken, CancellationToken ct)
    {
        var calendarId = connection.ExternalCalendarId ?? connection.ExternalAccountEmail;
        var windowStart = WindowNow.Subtract(SyncWindowPast);
        var windowEnd = WindowNow.Add(SyncWindowFuture);
        var syncToken = connection.SyncTokenEncrypted is not null ? encryption.DecryptBytes(connection.SyncTokenEncrypted) : null;

        if (connection.Provider == CalendarExternalSources.GoogleCalendar)
        {
            var page = await googleClient.ListEventsAsync(accessToken, calendarId, syncToken, windowStart, windowEnd, ct);
            // Ingest every event the client returned. The client itself already bounds this to its
            // own MaxPages cap (see GoogleCalendarClient.ListEventsAsync), so there is still an
            // upper bound on work-per-run - just one described by the client's paging cap, not by
            // BatchLimitPerConnection (which is a separate, smaller, push-side batch size and has no
            // business truncating what gets ingested here).
            foreach (var item in page.Events)
                await UpsertPulledEventAsync(connection, item.Id, item.Etag, item.Title, item.Description, item.Start, item.End, item.IsAllDay, item.Timezone, item.Location, item.IsCancelled, item.IsPrivate, ct);
            // Advance the stored sync token exactly when the client says it reached the provider's
            // true final page. The client returns a null token when its own MaxPages cap was hit
            // before the real final page was found (see GoogleCalendarClient.ListEventsAsync) - that
            // is the single source of truth for "was every event in this window actually fetched",
            // now that every event returned above was also applied above. Withholding the token in
            // that case means the NEXT run re-queries from the same starting point and makes
            // progress across multiple runs instead of losing data.
            if (page.NextSyncToken is not null)
                connection.SyncTokenEncrypted = encryption.EncryptBytes(page.NextSyncToken);
        }
        else
        {
            var deltaLink = connection.DeltaLinkEncrypted is not null ? encryption.DecryptBytes(connection.DeltaLinkEncrypted) : null;
            var page = await msClient.ListEventsAsync(accessToken, deltaLink, windowStart, windowEnd, ct);
            // Same reasoning as the Google branch above: ingest everything the client returned
            // (already bounded by the client's own MaxPages cap) and trust the client's own
            // null-when-capped signal for whether the delta link is safe to advance.
            foreach (var item in page.Events)
                await UpsertPulledEventAsync(connection, item.Id, item.Etag, item.Title, item.Description, item.Start, item.End, item.IsAllDay, item.Timezone, item.Location, item.IsCancelled, item.IsPrivate, ct);
            if (page.NextDeltaLink is not null)
                connection.DeltaLinkEncrypted = encryption.EncryptBytes(page.NextDeltaLink);
        }
    }

    private async Task UpsertPulledEventAsync(
        ExternalCalendarConnection connection, string externalEventId, string? etag, string title, string? description,
        DateTimeOffset start, DateTimeOffset end, bool isAllDay, string? timezone, string? location, bool isCancelled, bool isPrivate, CancellationToken ct)
    {
        var link = await links.GetTrackedByConnectionAndExternalEventAsync(connection.TenantId, connection.Id, externalEventId, ct);
        // A pulled-back copy of a meeting occurrence we pushed (spec 5.10): the occurrence is the source of truth, so the
        // pull never creates, updates or deletes anything for it.
        if (link is { CalendarEventId: null })
        {
            // ... except that a copy the organizer deleted in their calendar is pushed again (the occurrence still exists).
            if (isCancelled)
                _remotelyDeletedMeetingLinks.Add(link.Id);
            return;
        }

        if (isCancelled)
        {
            if (link is not null)
            {
                var existingEvent = await events.GetTrackedByIdForTenantAsync(connection.TenantId, link.CalendarEventId!.Value, ct);
                if (existingEvent is not null)
                    events.Remove(existingEvent);
                links.Remove(link);
            }
            return;
        }

        var displayTitle = isPrivate ? "Busy" : title;
        var displayDescription = isPrivate ? null : description;
        var displayLocation = isPrivate ? null : location;

        if (link is null)
        {
            var calendarEvent = new CalendarEvent
            {
                Id = SequentialGuid.NewId(), TenantId = connection.TenantId, Title = displayTitle, Description = displayDescription,
                StartDate = start, EndDate = end, SourceType = CalendarEventSourceTypes.ExternalSync,
                ExternalId = externalEventId, ExternalSource = connection.Provider, IsAllDay = isAllDay,
                Timezone = timezone, IsPrivate = isPrivate, Location = displayLocation,
                CreatedById = connection.UserId, CreatedAt = DateTimeOffset.UtcNow, ExternalUpdatedAt = DateTimeOffset.UtcNow
            };
            await events.AddAsync(calendarEvent, ct);
            await links.AddAsync(new ExternalCalendarEventLink
            {
                Id = SequentialGuid.NewId(), TenantId = connection.TenantId, CalendarEventId = calendarEvent.Id,
                ExternalCalendarConnectionId = connection.Id, Provider = connection.Provider,
                ExternalCalendarId = connection.ExternalCalendarId ?? connection.ExternalAccountEmail, ExternalEventId = externalEventId,
                ExternalEtag = etag, SyncDirection = ExternalCalendarLinkDirections.Inbound,
                SyncStatus = ExternalCalendarSyncStatuses.Synced, LastSyncedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow
            }, ct);
            return;
        }

        var localEvent = await events.GetTrackedByIdForTenantAsync(connection.TenantId, link.CalendarEventId!.Value, ct);
        if (localEvent is null)
            return;

        // Our own push coming back through the delta feed (new etag, same content). Touching the event here would
        // bump UpdatedAt, the next push would PATCH it again, and Outlook would re-send its attendees an update
        // every run - so only the etag moves.
        if (localEvent.Title == displayTitle && localEvent.StartDate == start && localEvent.EndDate == end
            && localEvent.IsAllDay == isAllDay && (localEvent.Location ?? "") == (displayLocation ?? ""))
        {
            link.ExternalEtag = etag;
            link.LastSyncedAt = DateTimeOffset.UtcNow;
            links.Update(link);
            return;
        }

        // Two-way conflict check: both sides changed since the last successful sync -> pull wins,
        // flag the link as conflict for later admin visibility (no resolution UI in this pass).
        // Deliberately compares against LastSuccessfulSyncAt, not LastSyncedAt: LastSyncedAt
        // advances on every attempt (success or failure), so after a failed run it could sit later
        // than a local edit that hasn't actually been accounted for by any successful sync yet,
        // letting that edit silently escape conflict detection.
        var bothSidesChanged = connection.SyncDirection == CalendarSyncDirections.TwoWay
            && link.ExternalEtag != etag
            && connection.LastSuccessfulSyncAt is not null
            && localEvent.UpdatedAt is not null && localEvent.UpdatedAt > connection.LastSuccessfulSyncAt;

        localEvent.Title = displayTitle;
        localEvent.Description = displayDescription;
        localEvent.StartDate = start;
        localEvent.EndDate = end;
        localEvent.IsAllDay = isAllDay;
        localEvent.Timezone = timezone;
        localEvent.Location = displayLocation;
        localEvent.IsPrivate = isPrivate;
        localEvent.ExternalUpdatedAt = DateTimeOffset.UtcNow;
        localEvent.UpdatedAt = DateTimeOffset.UtcNow;
        events.Update(localEvent);

        if (bothSidesChanged && link.SyncStatus != ExternalCalendarSyncStatuses.Conflict)
            _newConflicts++;
        link.ExternalEtag = etag;
        link.LastSyncedAt = DateTimeOffset.UtcNow;
        link.SyncStatus = bothSidesChanged ? ExternalCalendarSyncStatuses.Conflict : ExternalCalendarSyncStatuses.Synced;
        if (bothSidesChanged)
            link.LastError = "Both the local event and the external event changed since the last sync; the external version was kept.";
        links.Update(link);
    }

    private async Task<DateTimeOffset> PushAsync(ExternalCalendarConnection connection, string accessToken, CancellationToken ct)
    {
        // Watermark deliberately reads LastSuccessfulSyncAt, not LastSyncedAt: LastSyncedAt
        // advances even on a failed run (see the catch block above), which would silently move the
        // "since" cutoff past local edits made during that failed run's window, permanently
        // skipping them on every future push. LastSyncedAt itself is left alone elsewhere - it
        // still means "last time we attempted a sync" for observability - only its use as a
        // watermark here (and in the conflict check above) is replaced.
        var since = connection.LastSuccessfulSyncAt ?? WindowNow.Subtract(SyncWindowPast);
        // Ordered ascending by the repository (oldest-changed-first), so if more than
        // BatchLimitPerConnection events are pending, the batch we actually push is a contiguous
        // prefix and the last item's own UpdatedAt/CreatedAt is a safe cursor for the next run.
        var candidates = await events.GetManualEventsUpdatedSinceForUserAsync(connection.TenantId, connection.UserId, since, ct);
        var calendarId = connection.ExternalCalendarId ?? connection.ExternalAccountEmail;

        var batch = candidates.Take(BatchLimitPerConnection).ToList();
        var wasTruncated = candidates.Count > BatchLimitPerConnection;

        foreach (var localEvent in batch)
        {
            var existingLink = await links.GetTrackedByCalendarEventAndConnectionAsync(connection.TenantId, localEvent.Id, connection.Id, ct);

            if (connection.Provider == CalendarExternalSources.GoogleCalendar)
            {
                var dto = new GoogleCalendarEventDto(existingLink?.ExternalEventId ?? string.Empty, existingLink?.ExternalEtag, localEvent.Title,
                    localEvent.Description, localEvent.StartDate, localEvent.EndDate, localEvent.IsAllDay, localEvent.Timezone, localEvent.Location, false, localEvent.IsPrivate);
                var pushed = existingLink is null
                    ? await googleClient.InsertEventAsync(accessToken, calendarId, dto, ct)
                    : await googleClient.PatchEventAsync(accessToken, calendarId, existingLink.ExternalEventId, dto, ct);
                await UpsertOutboundLinkAsync(connection, localEvent.Id, existingLink, pushed.Id, pushed.Etag, calendarId, ct);
            }
            else
            {
                await PushToOutlookAsync(connection, accessToken, localEvent, existingLink, calendarId, ct);
            }
        }

        // Only advance past what we actually pushed. If nothing was truncated, every pending event
        // (including zero pending) got pushed, so UtcNow is safe. If truncated, advancing only to
        // the last pushed event's own timestamp means the next run's "since" query picks up exactly
        // the remainder, instead of skipping it forever.
        if (!wasTruncated || batch.Count == 0)
            return DateTimeOffset.UtcNow;

        var lastPushed = batch[^1];
        // .ToUniversalTime() is required here, not just defensive: this value gets written to
        // LastSuccessfulSyncAt, a `timestamp with time zone` column - Npgsql refuses to write any
        // DateTimeOffset whose Offset isn't exactly zero. CalendarEvent.UpdatedAt/CreatedAt are not
        // guaranteed UTC at the source (confirmed: some existing rows carry a +05:30 offset), so this
        // watermark must be normalized before the caller persists it, even though it represents the
        // same instant either way.
        return (lastPushed.UpdatedAt ?? lastPushed.CreatedAt).ToUniversalTime();
    }

    /// <summary>
    /// The organizer's meeting occurrences (meetings Phase 2, spec 5.10) onto this connection's calendar: a copy of each
    /// materialized occurrence in the sync window, linked by MeetingTaskId - created once, updated only when its content
    /// fingerprint changes, deleted when the occurrence is cancelled or removed. Occurrences of meetings someone else organizes
    /// are never pushed. ONEVO sends the invitations, so the copy carries no attendees. At most BatchLimitPerConnection
    /// changes per run; the rest still differ on the next run. The calendar-event watermark is not involved.
    /// </summary>
    private async Task PushMeetingOccurrencesAsync(ExternalCalendarConnection connection, string accessToken, CancellationToken ct)
    {
        if (meetings is null || employees is null)
            return;
        var organizer = await employees.GetDefaultForUserAsync(connection.TenantId, connection.UserId, ct);
        if (organizer is null)
            return;
        var now = WindowNow;
        var rows = await meetings.ListOrganizerOccurrencesAsync(connection.TenantId, organizer.Id, now.Subtract(SyncWindowPast), now.Add(SyncWindowFuture), ct);
        var linked = (await links.ListTrackedMeetingLinksAsync(connection.TenantId, connection.Id, ct)).ToDictionary(l => l.MeetingTaskId!.Value);
        var calendarId = connection.ExternalCalendarId ?? connection.ExternalAccountEmail;

        // Linked occurrences outside the window keep their copy unless they were cancelled or removed meanwhile.
        var inWindow = rows.Select(r => r.Details.TaskId).ToHashSet();
        var outside = linked.Keys.Where(id => !inWindow.Contains(id)).ToList();
        var stillThere = (await meetings.ListOccurrencesByTaskIdsAsync(connection.TenantId, outside, ct))
            .Where(r => r.Details.CancelledAt is null).Select(r => r.Details.TaskId).ToHashSet();
        var gone = outside.Where(id => !stillThere.Contains(id)).Select(id => linked[id]).ToList();

        var changes = 0;
        foreach (var link in gone)
        {
            if (changes++ >= BatchLimitPerConnection)
                return;
            await IsolatedAsync(link, () => DeleteRemoteAsync(connection, accessToken, calendarId, link, ct));
        }
        foreach (var row in rows)
        {
            var d = row.Details;
            linked.TryGetValue(d.TaskId, out var link);
            var deletedRemotely = link is not null && _remotelyDeletedMeetingLinks.Contains(link.Id);
            if (d.CancelledAt is not null)
            {
                if (link is null)
                    continue;
                if (changes++ >= BatchLimitPerConnection)
                    return;
                if (deletedRemotely)
                    links.Remove(link);
                else
                    await IsolatedAsync(link, () => DeleteRemoteAsync(connection, accessToken, calendarId, link, ct));
                continue;
            }

            // A private meeting shows as busy time only on the organizer's external calendar.
            var title = d.IsPrivate ? "Busy" : row.Title;
            var description = d.IsPrivate ? null : row.Description;
            var location = d.IsPrivate ? null : d.Location;
            var fingerprint = Fingerprint(title, description, d.StartAt, d.EndAt, d.IsAllDay, location, d.IsPrivate);
            if (link?.PushedFingerprint == fingerprint && !deletedRemotely)
                continue;
            if (changes++ >= BatchLimitPerConnection)
                return;

            (string Id, string? Etag)? pushedCopy = null;
            await IsolatedAsync(link, async () =>
            {
                var existingId = deletedRemotely ? null : link?.ExternalEventId;
                pushedCopy = await PushCopyAsync(connection, accessToken, calendarId, existingId, link?.ExternalEtag,
                    title, description, d, location, ct);
            });
            if (pushedCopy is not { } pushedValue)
                continue;
            var (externalId, etag) = pushedValue;

            if (link is null)
            {
                await links.AddAsync(new ExternalCalendarEventLink
                {
                    Id = SequentialGuid.NewId(), TenantId = connection.TenantId, MeetingTaskId = d.TaskId, ExternalCalendarConnectionId = connection.Id,
                    Provider = connection.Provider, ExternalCalendarId = calendarId, ExternalEventId = externalId, ExternalEtag = etag,
                    SyncDirection = ExternalCalendarLinkDirections.Outbound, SyncStatus = ExternalCalendarSyncStatuses.Synced,
                    PushedFingerprint = fingerprint, LastSyncedAt = now, CreatedAt = now,
                }, ct);
                continue;
            }
            link.ExternalEventId = externalId;
            link.ExternalEtag = etag;
            link.PushedFingerprint = fingerprint;
            link.LastSyncedAt = now;
            link.UpdatedAt = now;
            link.SyncStatus = ExternalCalendarSyncStatuses.Synced;
            links.Update(link);
        }
    }

    /// <summary>Creates the copy, or updates it in place; a copy that no longer exists remotely (404/410) is created again.</summary>
    private async Task<(string Id, string? Etag)> PushCopyAsync(ExternalCalendarConnection connection, string accessToken, string calendarId,
        string? existingId, string? etag, string title, string? description, ONEVO.Domain.Features.WorkManagement.Meetings.Entities.MeetingDetails d,
        string? location, CancellationToken ct)
    {
        if (connection.Provider == CalendarExternalSources.GoogleCalendar)
        {
            var dto = new GoogleCalendarEventDto(existingId ?? string.Empty, etag, title, description, d.StartAt, d.EndAt, d.IsAllDay, null,
                location, false, d.IsPrivate);
            if (existingId is not null)
                try
                {
                    var patched = await googleClient.PatchEventAsync(accessToken, calendarId, existingId, dto, ct);
                    return (patched.Id, patched.Etag);
                }
                catch (HttpRequestException ex) when (IsGone(ex)) { }
            var inserted = await googleClient.InsertEventAsync(accessToken, calendarId, dto with { Id = string.Empty, Etag = null }, ct);
            return (inserted.Id, inserted.Etag);
        }

        var graphDto = new GraphEventDto(existingId ?? string.Empty, etag, title, description, d.StartAt, d.EndAt, d.IsAllDay, null, location, false,
            d.IsPrivate, AttendeeEmails: null);
        if (existingId is not null)
            try
            {
                var updated = await msClient.UpdateEventAsync(accessToken, existingId, graphDto, ct);
                return (updated.Id, updated.Etag);
            }
            catch (HttpRequestException ex) when (IsGone(ex)) { }
        var created = await msClient.CreateEventAsync(accessToken, graphDto with { Id = string.Empty, Etag = null }, ct);
        return (created.Id, created.Etag);
    }

    /// <summary>Deletes the copy and its link; a copy already gone remotely (404/410) counts as deleted.</summary>
    private async Task DeleteRemoteAsync(ExternalCalendarConnection connection, string accessToken, string calendarId, ExternalCalendarEventLink link,
        CancellationToken ct)
    {
        try
        {
            if (connection.Provider == CalendarExternalSources.GoogleCalendar)
                await googleClient.DeleteEventAsync(accessToken, calendarId, link.ExternalEventId, ct);
            else
                await msClient.DeleteEventAsync(accessToken, link.ExternalEventId, ct);
        }
        catch (HttpRequestException ex) when (IsGone(ex)) { }
        links.Remove(link);
    }

    private static bool IsGone(HttpRequestException ex) => ex.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone;

    /// <summary>One occurrence's push failing (a provider error on that copy) must not stop the rest of the sync: it is logged,
    /// recorded on its link, and retried next run because its fingerprint still differs.</summary>
    private async Task IsolatedAsync(ExternalCalendarEventLink? link, Func<Task> push)
    {
        try
        {
            await push();
        }
        catch (Exception ex) when (ex is HttpRequestException or MeetingProviderException)
        {
            logger.LogWarning(ex, "Pushing a meeting occurrence copy failed (link {LinkId}); retried next run.", link?.Id);
            if (link is not null)
            {
                link.SyncStatus = ExternalCalendarSyncStatuses.Failed;
                link.LastError = ex.Message;
                links.Update(link);
            }
        }
    }

    /// <summary>What the external copy shows, hashed: a change to any of it re-pushes the occurrence.</summary>
    private static string Fingerprint(string title, string? description, DateTimeOffset start, DateTimeOffset end, bool isAllDay, string? location,
        bool isPrivate)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', title, description ?? "",
            start.ToUniversalTime().ToString("O"), end.ToUniversalTime().ToString("O"), isAllDay, location ?? "", isPrivate))));

    public async Task PushOutlookEventAsync(Guid tenantId, Guid connectionId, Guid calendarEventId, CancellationToken ct)
    {
        var connection = await connections.GetTrackedByIdForTenantAsync(tenantId, connectionId, ct);
        if (connection is null || !CalendarOutlookInvites.PushesToOutlook(connection))
            return;
        var localEvent = await events.GetByIdForTenantAsync(tenantId, calendarEventId, ct);
        if (localEvent is null || !CalendarOutlookInvites.IsPushable(localEvent) || localEvent.CreatedById != connection.UserId)
            return;

        var accessToken = await tokenProvider.GetFreshAccessTokenAsync(connection, "microsoft", ct);
        if (accessToken is null)
            return; // refresh failed - already marked ReauthRequired and saved.

        var existingLink = await links.GetTrackedByCalendarEventAndConnectionAsync(tenantId, localEvent.Id, connection.Id, ct);
        await PushToOutlookAsync(connection, accessToken, localEvent, existingLink, connection.ExternalCalendarId ?? connection.ExternalAccountEmail, ct);
        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task DeleteOutlookEventAsync(Guid tenantId, Guid connectionId, string externalEventId, CancellationToken ct)
    {
        var connection = await connections.GetTrackedByIdForTenantAsync(tenantId, connectionId, ct);
        if (connection is null || connection.Provider != CalendarExternalSources.OutlookCalendar)
            return;
        var accessToken = await tokenProvider.GetFreshAccessTokenAsync(connection, "microsoft", ct);
        if (accessToken is null)
            return;
        await msClient.DeleteEventAsync(accessToken, externalEventId, ct);
    }

    private async Task PushToOutlookAsync(
        ExternalCalendarConnection connection, string accessToken, CalendarEvent localEvent, ExternalCalendarEventLink? existingLink,
        string calendarId, CancellationToken ct)
    {
        var attendees = await AttendeeEmailsAsync(connection, localEvent.Id, ct);
        // Outlook's own invite carries only the body, so the join link has to travel in it.
        var description = string.IsNullOrWhiteSpace(localEvent.MeetingLink)
            ? localEvent.Description
            : $"{localEvent.Description}{(string.IsNullOrWhiteSpace(localEvent.Description) ? "" : "\n\n")}Join: {localEvent.MeetingLink}";
        var dto = new GraphEventDto(existingLink?.ExternalEventId ?? string.Empty, existingLink?.ExternalEtag, localEvent.Title,
            description, localEvent.StartDate, localEvent.EndDate, localEvent.IsAllDay, localEvent.Timezone, localEvent.Location, false,
            localEvent.IsPrivate, attendees);
        var pushed = existingLink is null
            ? await msClient.CreateEventAsync(accessToken, dto, ct)
            : await msClient.UpdateEventAsync(accessToken, existingLink.ExternalEventId, dto, ct);
        await UpsertOutboundLinkAsync(connection, localEvent.Id, existingLink, pushed.Id, pushed.Etag, calendarId, ct);
    }

    // Participants (by their employee email) plus external guests, minus the organizer's own mailbox.
    // Null when employees can't be resolved, so a PATCH leaves Outlook's attendee list as it is.
    private async Task<IReadOnlyList<string>?> AttendeeEmailsAsync(ExternalCalendarConnection connection, Guid eventId, CancellationToken ct)
    {
        if (employees is null)
            return null;
        var emails = new List<string>();
        var participants = await events.GetParticipantsForEventsAsync(connection.TenantId, [eventId], ct);
        if (participants.TryGetValue(eventId, out var list))
            foreach (var participant in list)
            {
                var employee = await employees.GetByIdAsync(connection.TenantId, participant.EmployeeId, ct);
                if (!string.IsNullOrWhiteSpace(employee?.Email))
                    emails.Add(employee.Email);
            }
        emails.AddRange(await CalendarEventAudience.GuestEmailsAsync(events, connection.TenantId, eventId, ct));
        return emails
            .Where(e => !string.Equals(e, connection.ExternalAccountEmail, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task UpsertOutboundLinkAsync(ExternalCalendarConnection connection, Guid calendarEventId, ExternalCalendarEventLink? existingLink, string externalEventId, string? etag, string calendarId, CancellationToken ct)
    {
        if (existingLink is not null)
        {
            existingLink.ExternalEventId = externalEventId;
            existingLink.ExternalEtag = etag;
            existingLink.LastSyncedAt = DateTimeOffset.UtcNow;
            existingLink.SyncStatus = ExternalCalendarSyncStatuses.Synced;
            links.Update(existingLink);
            return;
        }

        await links.AddAsync(new ExternalCalendarEventLink
        {
            Id = SequentialGuid.NewId(), TenantId = connection.TenantId, CalendarEventId = calendarEventId,
            ExternalCalendarConnectionId = connection.Id, Provider = connection.Provider, ExternalCalendarId = calendarId,
            ExternalEventId = externalEventId, ExternalEtag = etag, SyncDirection = ExternalCalendarLinkDirections.Outbound,
            SyncStatus = ExternalCalendarSyncStatuses.Synced, LastSyncedAt = DateTimeOffset.UtcNow, CreatedAt = DateTimeOffset.UtcNow
        }, ct);
    }
}
