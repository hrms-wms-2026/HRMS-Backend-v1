using Microsoft.Extensions.Logging;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.ServiceInterfaces;

namespace ONEVO.Infrastructure.ExternalServices.Email;

/// <summary>
/// IEmailService implementation for transactional/system email (invites, password
/// resets). Renders templates locally and delegates delivery to
/// ITransactionalEmailSender, which resolves the ONEVO-owned provider key from
/// platform_providers plus platform_service_keys. A failed send throws with the sanitized error so the outbox
/// retry model (attempt_count / next_attempt_at / last_error) applies unchanged; the
/// thrown message never contains key material.
/// </summary>
public class TransactionalEmailService : IEmailService
{
    private readonly ITransactionalEmailSender _sender;
    private readonly IEmailTemplateRenderer _renderer;
    private readonly ILogger<TransactionalEmailService> _logger;
    private readonly IOutboxDispatchContext? _dispatchContext;

    /// <param name="dispatchContext">When the send happens inside an outbox dispatch, each request
    /// carries the message id and a stable idempotency key so a retry of the same message reuses
    /// it. Optional so request-time callers and existing tests construct the service unchanged.</param>
    public TransactionalEmailService(
        ITransactionalEmailSender sender,
        IEmailTemplateRenderer renderer,
        ILogger<TransactionalEmailService> logger,
        IOutboxDispatchContext? dispatchContext = null)
    {
        _sender = sender;
        _renderer = renderer;
        _logger = logger;
        _dispatchContext = dispatchContext;
    }

    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
        => SendInternalAsync(to, subject, htmlBody, textBody: null, ct);

    public Task SendTemplateAsync(string to, string templateId, object templateData, CancellationToken ct = default)
    {
        var rendered = _renderer.Render(templateId, templateData);
        return SendInternalAsync(to, rendered.Subject, rendered.HtmlBody, rendered.TextBody, ct);
    }

    public Task SendPasswordResetAsync(string to, string resetToken, string? tenantSlug = null, CancellationToken ct = default)
        => SendTemplateAsync(to, "password_reset", new { reset_token = resetToken, tenant_slug = tenantSlug }, ct);

    public Task SendAdminPasswordResetAsync(string to, string resetToken, CancellationToken ct = default)
        => SendTemplateAsync(to, "admin_password_reset", new { reset_token = resetToken }, ct);

    public Task SendCalendarEventInviteAsync(string to, string recipientName, string eventTitle, DateTimeOffset startDateUtc, string? location, string organizerName, string? meetingLink = null, CancellationToken ct = default)
        => SendTemplateAsync(to, "calendar_event_invite", new { recipientName, eventTitle, startDateUtc, location, organizerName, meetingLink }, ct);

    public Task SendCalendarEventEmailAsync(CalendarEventEmailMessage message, CancellationToken ct = default)
    {
        var templateId = message.Kind switch
        {
            "updated" => "calendar_event_updated",
            "cancelled" => "calendar_event_cancelled",
            "removed" => "calendar_event_removed",
            "link_removed" => "calendar_event_link_removed",
            _ => "calendar_event_invite",
        };
        var rendered = _renderer.Render(templateId, new
        {
            recipientName = message.RecipientName, eventTitle = message.EventTitle, startDateUtc = message.StartDateUtc,
            location = message.Location, organizerName = message.OrganizerName, meetingLink = message.MeetingLink,
            timeZoneId = message.TimeZoneId, endDateUtc = message.EndDateUtc, recurrenceRule = message.RecurrenceRule,
        });
        IReadOnlyList<EmailAttachment>? attachments = message.IcsContent is null
            ? null
            : [new EmailAttachment(
                message.IcsMethod == "CANCEL" ? "cancel.ics" : "invite.ics",
                $"text/calendar; method={message.IcsMethod ?? "REQUEST"}; charset=UTF-8",
                System.Text.Encoding.UTF8.GetBytes(message.IcsContent))];
        return SendInternalAsync(message.To, rendered.Subject, rendered.HtmlBody, rendered.TextBody, ct, attachments);
    }

    public Task SendAdminPasswordChangedAsync(string to, CancellationToken ct = default)
        => SendTemplateAsync(to, "admin_password_changed", new { }, ct);

    public Task SendPlatformManagerInviteAsync(string to, string fullName, string inviteToken, CancellationToken ct = default)
        => SendTemplateAsync(to, "platform_manager_invite", new { full_name = fullName, invite_token = inviteToken }, ct);

    public Task SendEmployeeOnboardingInviteAsync(string to, string firstName, string lastName, string inviteToken, string? tenantSlug = null, CancellationToken ct = default)
        => SendTemplateAsync(to, "employee_onboarding_invite", new { first_name = firstName, last_name = lastName, invite_token = inviteToken, tenant_slug = tenantSlug }, ct);

    public Task SendInvoiceEmailAsync(string to, object templateData, CancellationToken ct = default)
        => SendTemplateAsync(to, "invoice_email", templateData, ct);

    public Task SendPositionChangeApprovalRequestAsync(string to, string employeeName, string positionName, string? changeReason, CancellationToken ct = default, string? tenantSlug = null)
        => SendTemplateAsync(to, "position_change_approval_request", new { employeeName, positionName, changeReason, tenant_slug = tenantSlug }, ct);

    private async Task SendInternalAsync(
        string to,
        string subject,
        string htmlBody,
        string? textBody,
        CancellationToken ct,
        IReadOnlyList<EmailAttachment>? attachments = null)
    {
        var request = new TransactionalEmailRequest(
            TenantId: null,
            RecipientEmail: to,
            Subject: subject,
            HtmlBody: htmlBody,
            TextBody: textBody,
            OutboxMessageId: _dispatchContext?.CurrentMessageId,
            Attachments: attachments,
            IdempotencyKey: _dispatchContext?.NextIdempotencyKey());

        var result = await _sender.SendAsync(request, ct);
        if (result.Success)
            return;

        var safeError = string.IsNullOrWhiteSpace(result.SafeError)
            ? $"Email send failed via provider '{result.Provider}'."
            : result.SafeError;

        _logger.LogWarning("Email to {To} via {Provider} failed: {SafeError}",
            ONEVO.Application.Common.Observability.LogRedaction.MaskEmail(to), result.Provider, safeError);

        if (safeError is TransactionalEmailFailureCodes.ProviderUnavailable or
            TransactionalEmailFailureCodes.ProviderAmbiguous)
        {
            throw new ServiceUnavailableException(safeError);
        }

        throw new InvalidOperationException(safeError);
    }
}
