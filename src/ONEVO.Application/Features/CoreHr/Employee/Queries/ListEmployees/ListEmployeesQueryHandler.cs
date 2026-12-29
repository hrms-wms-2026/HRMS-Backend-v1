using MediatR;
using ONEVO.Application.Common.Authorization;
using ONEVO.Application.Common.Constants;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.DTOs.Responses;
using ONEVO.Application.Features.CoreHr.Employee.Models;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.Leave.Informing;
using ONEVO.Application.Features.Monitoring.TrayActivation.ServiceInterfaces;
using ONEVO.Application.Features.Storage.File.Helpers;

namespace ONEVO.Application.Features.CoreHr.Employee.Queries.ListEmployees;

public class ListEmployeesQueryHandler : IRequestHandler<ListEmployeesQuery, Result<EmployeeListPageResponse>>
{
    // The directory is relationship-based: who you see comes from your management coverage
    // (plus yourself), not from a permission code.
    private const string RequiredPermission = EmployeeAuthorityVisibilityRequest.RelationshipOnly;
    private const string AttendanceReadPermission = PermissionCatalog.Attendance.Read;

    private static readonly HashSet<string> SortKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "name", "employeeNumber", "position", "department", "employmentType", "manager"
    };

    private readonly IEmployeeRepository _employeeRepository;
    private readonly IEmployeeAuthorityResolver _authorityResolver;
    private readonly Common.RepositoryInterfaces.IEntityAssetRepository _entityAssets;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _dateTime;
    private readonly IEmployeeOnlineStatusReader? _onlineStatus;
    private readonly ICurrentTimeOffReader? _timeOff;

    public ListEmployeesQueryHandler(
        IEmployeeRepository employeeRepository,
        IEmployeeAuthorityResolver authorityResolver,
        Common.RepositoryInterfaces.IEntityAssetRepository entityAssets,
        ICurrentUser currentUser,
        IDateTimeProvider dateTime,
        IEmployeeOnlineStatusReader? onlineStatus = null,
        ICurrentTimeOffReader? timeOff = null)
    {
        _employeeRepository = employeeRepository;
        _authorityResolver = authorityResolver;
        _entityAssets = entityAssets;
        _currentUser = currentUser;
        _dateTime = dateTime;
        _onlineStatus = onlineStatus;
        _timeOff = timeOff;
    }

    public async Task<Result<EmployeeListPageResponse>> Handle(ListEmployeesQuery request, CancellationToken ct)
    {
        var page = Math.Max(request.Page, 1);
        var pageSize = Math.Clamp(request.PageSize, 1, 100);

        // The resolver is inherently legal-entity-scoped (EmployeeAuthorityVisibilityRequest.
        // LegalEntityId is required, not nullable - see EMPLOYEE_AUTHORITY_RESOLVER_BACKEND_PART0).
        // When the caller doesn't name one (the People list's default "all companies" state),
        // fall back to the actor's own default Employee row's legal entity - the same one the
        // company switcher would default a session to (GetDefaultForUserAsync). Coverage records
        // can never span legal entities (AddManualCoverageRecordCommandHandler requires owner and
        // covered target to be looked up in the same request.LegalEntityId), so this is
        // behavior-preserving relative to the legacy tenant-wide coverage scope, not a narrowing.
        var legalEntityId = request.LegalEntityId
            ?? (await _employeeRepository.GetDefaultForUserAsync(_currentUser.TenantId, _currentUser.UserId, ct))?.LegalEntityId;

        if (legalEntityId is null)
        {
            // No Employee row anywhere for this actor: nothing to resolve visibility against,
            // same documented Phase 1 limitation the legacy EmployeeVisibilityScope had.
            return Result<EmployeeListPageResponse>.Success(
                new EmployeeListPageResponse(Array.Empty<EmployeeListItemResponse>(), 0, page, pageSize));
        }

        var visibility = await _authorityResolver.ResolveVisibilityAsync(
            new EmployeeAuthorityVisibilityRequest(
                _currentUser.UserId, legalEntityId.Value, RequiredPermission, true, EmployeeAuthorityPurpose.EmployeeListRead),
            ct);

        var includeAttendanceWarnings = _currentUser.HasPermission(AttendanceReadPermission);
        IReadOnlyList<EmployeeListItemResponse> items;
        int totalCount;

        if (visibility.EmployeeIds.Count == 0)
        {
            items = Array.Empty<EmployeeListItemResponse>();
            totalCount = 0;
        }
        else
        {
            // Deliberately NOT EmployeeVisibilityScope.Unrestricted(): ListVisibleAsync's
            // RestrictToEmployeeIds branch is what actually applies here, so this scope value is
            // never read - but if a future refactor ever drops the RestrictToEmployeeIds branch
            // or passes a null id set by mistake, this must fail closed (nothing visible) rather
            // than fail open (Unrestricted() would fall through to "every tenant employee").
            var noFallbackScope = new EmployeeVisibilityScope(
                false, null, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());
            var sortBy = request.SortBy is not null && SortKeys.TryGetValue(request.SortBy, out var canonicalSort) ? canonicalSort : null;
            var filter = new EmployeeListFilter(
                request.Search,
                request.DepartmentId,
                legalEntityId,
                visibility.EmployeeIds.ToHashSet(),
                request.PositionId,
                request.EmploymentTypeCodes is { Count: > 0 } codes ? codes : null,
                request.ReportingManagerId,
                sortBy,
                request.SortDescending,
                request.ActiveOnly,
                request.DepartmentIds is { Count: > 0 } departmentIds ? departmentIds : null,
                request.PositionIds is { Count: > 0 } positionIds ? positionIds : null,
                request.ReportingManagerIds is { Count: > 0 } managerIds ? managerIds : null);

            (items, totalCount) = includeAttendanceWarnings
                ? await _employeeRepository.ListVisibleAsync(
                    _currentUser.TenantId,
                    noFallbackScope,
                    filter,
                    page,
                    pageSize,
                    ct,
                    new EmployeeListAttendanceOptions(_dateTime.UtcNow))
                : await _employeeRepository.ListVisibleAsync(
                    _currentUser.TenantId,
                    noFallbackScope,
                    filter,
                    page,
                    pageSize,
                    ct);
        }

        // A brand-new invitee has no active position assignment yet, so pure coverage visibility
        // never includes them - but the person who invited them still needs to see/track/resend
        // that invitation until it's accepted, regardless of whether the resolver granted them
        // any managed visibility. Restricted to the resolved legal entity so an invite in a
        // different company never leaks into this legal-entity-scoped page.
        var pendingInvited = await _employeeRepository.ListInvitedPendingByInviterAsync(
            _currentUser.TenantId, _currentUser.UserId, ct);
        var existingIds = items.Select(i => i.Id).ToHashSet();
        var toAdd = pendingInvited
            .Where(i => !existingIds.Contains(i.Id) && i.LegalEntityId == legalEntityId)
            .Select(i => i with { AttendanceSummary = null })
            .ToList();
        if (toAdd.Count > 0)
        {
            items = items.Concat(toAdd).ToList();
            totalCount += toAdd.Count;
        }

        if (!includeAttendanceWarnings)
        {
            // Defense in depth for alternate repository implementations and test doubles: an
            // employee-list caller without attendance:read must never receive sensitive state.
            items = items.Select(i => i with { AttendanceSummary = null }).ToList();
        }

        var avatarFileIdByEmployeeId = await _entityAssets.GetPrimaryFileIdsByOwnerAsync(
            _currentUser.TenantId,
            EntityAssetOwnerTypes.Employee,
            items.Select(i => i.Id).ToList(),
            UploadPurposeCatalog.EmployeeAvatar,
            ct);
        items = items.Select(i => avatarFileIdByEmployeeId.TryGetValue(i.Id, out var fileId)
            ? i with { AvatarFileId = fileId }
            : i with { AvatarFileId = null }).ToList();

        if (_onlineStatus is not null && items.Count > 0)
        {
            var online = await _onlineStatus.GetOnlineEmployeeIdsAsync(
                _currentUser.TenantId, items.Select(i => i.Id).ToList(), ct);
            items = items.Select(i => i with { IsOnline = online.Contains(i.Id) }).ToList();
        }

        if (_timeOff is not null && items.Count > 0)
        {
            var lastDays = await _timeOff.ListLastDaysAsync(
                _currentUser.TenantId, legalEntityId.Value, items.Select(i => i.Id).ToList(), _dateTime.UtcNow, ct);
            items = items.Select(i => lastDays.TryGetValue(i.Id, out var lastDay) ? i with { TimeOffUntil = lastDay } : i).ToList();
        }

        return Result<EmployeeListPageResponse>.Success(
            new EmployeeListPageResponse(items, totalCount, page, pageSize));
    }
}
