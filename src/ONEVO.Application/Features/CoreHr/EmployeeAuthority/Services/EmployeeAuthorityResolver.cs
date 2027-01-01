using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.Employee.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.Models;
using ONEVO.Application.Features.CoreHr.EmployeeAuthority.ServiceInterfaces;
using ONEVO.Application.Features.CoreHr.EmployeeHierarchyClosure.RepositoryInterfaces;
using ONEVO.Application.Features.CoreHr.PositionAssignment.Models;
using ONEVO.Application.Features.CoreHr.PositionAssignment.RepositoryInterfaces;
using ONEVO.Application.Features.Auth.Permission.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.RepositoryInterfaces;
using ONEVO.Application.Features.OrgStructure.Services;
using ONEVO.Domain.Features.OrgStructure.Entities;

namespace ONEVO.Application.Features.CoreHr.EmployeeAuthority.Services;

/// <summary>
/// Generic employee authority resolver: visibility (who can an actor see/manage) and approval
/// routing (who is the eligible approver for a subject employee). Composes only Application-layer
/// repository interfaces - no EF Core dependency - so it can be unit tested with fakes and lives
/// safely in the Application layer per the existing architecture tests.
///
/// Tenant context is always taken from ICurrentUser.TenantId; callers never pass a TenantId, and
/// every downstream repository call is tenant-scoped, so a foreign-tenant ActorUserId/
/// SubjectEmployeeId simply resolves to "not found" / "no visibility" rather than leaking data.
/// </summary>
public sealed class EmployeeAuthorityResolver : IEmployeeAuthorityResolver
{
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly IEmployeeRepository _employeeRepository;
    private readonly IPositionAssignmentRepository _positionAssignmentRepository;
    private readonly IPositionRepository _positionRepository;
    private readonly IEmployeeHierarchyClosureRepository _closureRepository;
    private readonly IDepartmentRepository _departmentRepository;
    private readonly IPermissionRepository _permissionRepository;

    public EmployeeAuthorityResolver(
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        IEmployeeRepository employeeRepository,
        IPositionAssignmentRepository positionAssignmentRepository,
        IPositionRepository positionRepository,
        IEmployeeHierarchyClosureRepository closureRepository,
        IDepartmentRepository departmentRepository,
        IPermissionRepository permissionRepository)
    {
        _currentUser = currentUser;
        _clock = clock;
        _employeeRepository = employeeRepository;
        _positionAssignmentRepository = positionAssignmentRepository;
        _positionRepository = positionRepository;
        _closureRepository = closureRepository;
        _departmentRepository = departmentRepository;
        _permissionRepository = permissionRepository;
    }

    // Request-scoped memo of the permission-INDEPENDENT half of visibility resolution: the actor's
    // employee record in a legal entity and the expanded management-coverage candidate set. This
    // resolver is registered AddScoped, so the memo lives exactly one HTTP request / one DI scope
    // and never crosses users or requests (spec 2026-09-29-my-team-dashboard-design.md §13.1). The
    // permission check is deliberately NEVER memoized: every call re-checks its own
    // RequiredPermission, so the memo can never grant coverage for a permission the actor lacks.
    //
    // Safety precondition (clarification 2, 2026-09-30 review): nothing in this DI scope may
    // mutate ManagementCoverageRecords and then call ResolveVisibilityAsync again expecting fresh
    // data - MyTeamBoundaryArchitectureTests.NoHandler_MutatesCoverageAndAlsoResolvesVisibility_
    // InTheSameFile guards this by scanning for a single class doing both. If a future command
    // ever legitimately needs both in one scope, add an explicit InvalidateCoverageMemo() call
    // after the mutation - do not silently rely on cache staleness being harmless.
    private readonly Dictionary<(Guid TenantId, Guid ActorUserId, Guid LegalEntityId), ActorCoverage> _coverageMemo = new();

    private sealed class ActorCoverage
    {
        public ActorCoverage(ONEVO.Domain.Features.CoreHr.Entities.Employee? actor) => Actor = actor;

        public ONEVO.Domain.Features.CoreHr.Entities.Employee? Actor { get; }

        /// <summary>Null until first expanded; expansion only happens once a caller has passed the
        /// permission check.</summary>
        public IReadOnlySet<Guid>? ManagedCandidateIds { get; set; }
    }

    private async Task<ActorCoverage> GetActorCoverageAsync(
        Guid tenantId, Guid actorUserId, Guid legalEntityId, CancellationToken ct)
    {
        var key = (tenantId, actorUserId, legalEntityId);
        if (_coverageMemo.TryGetValue(key, out var cached))
            return cached;

        var actor = await _employeeRepository.GetByUserAndLegalEntityAsync(tenantId, actorUserId, legalEntityId, ct);
        var entry = new ActorCoverage(actor);
        _coverageMemo[key] = entry;
        return entry;
    }

    private async Task<IReadOnlySet<Guid>> ExpandManagedVisibilityAsync(
        Guid tenantId, Guid legalEntityId, Guid actorEmployeeId, CancellationToken ct)
    {
        var managed = new HashSet<Guid>();
        var actorAssignment = await _positionAssignmentRepository.GetActivePrimaryAsync(tenantId, actorEmployeeId, ct);
        if (actorAssignment is not null)
            await AddManagedVisibilityAsync(tenantId, legalEntityId, actorAssignment.PositionId, managed, ct);
        return managed;
    }

    public async Task<EmployeeAuthorityVisibilityScope> ResolveVisibilityAsync(
        EmployeeAuthorityVisibilityRequest request, CancellationToken cancellationToken = default)
    {
        var tenantId = _currentUser.TenantId;
        var now = _clock.UtcNow;

        var coverage = await GetActorCoverageAsync(tenantId, request.ActorUserId, request.LegalEntityId, cancellationToken);
        var actorEmployee = coverage.Actor;

        var candidateIds = new HashSet<Guid>();
        var includesSelf = false;

        if (request.IncludeSelf && actorEmployee is not null)
        {
            candidateIds.Add(actorEmployee.Id);
            includesSelf = true;
        }

        // An empty RequiredPermission means relationship-only visibility (employee directory):
        // the management coverage itself is the grant, no permission code is involved.
        var hasPermission = string.IsNullOrEmpty(request.RequiredPermission)
            || await _permissionRepository.UserHasPermissionCodeAsync(
                request.ActorUserId, request.RequiredPermission, now, cancellationToken);

        if (hasPermission && actorEmployee is not null)
        {
            coverage.ManagedCandidateIds ??= await ExpandManagedVisibilityAsync(
                tenantId, request.LegalEntityId, actorEmployee.Id, cancellationToken);
            candidateIds.UnionWith(coverage.ManagedCandidateIds);
        }

        if (candidateIds.Count == 0)
        {
            return new EmployeeAuthorityVisibilityScope(
                request.ActorUserId, request.LegalEntityId, includesSelf, Array.Empty<Guid>());
        }

        var finalIds = await _employeeRepository.ListActiveEmployeeIdsByIdsAsync(
            tenantId, request.LegalEntityId, candidateIds, cancellationToken);

        // The self channel is not permission-gated, but must still survive the same
        // tenant/legal-entity/active-status chokepoint every other candidate does.
        includesSelf = includesSelf && actorEmployee is not null && finalIds.Contains(actorEmployee.Id);

        return new EmployeeAuthorityVisibilityScope(request.ActorUserId, request.LegalEntityId, includesSelf, finalIds);
    }

    public async Task<bool> HasAnyManagedCoverageAsync(
        EmployeeAuthorityVisibilityRequest request, CancellationToken cancellationToken = default)
    {
        var tenantId = _currentUser.TenantId;
        var now = _clock.UtcNow;

        var hasPermission = string.IsNullOrEmpty(request.RequiredPermission)
            || await _permissionRepository.UserHasPermissionCodeAsync(
                request.ActorUserId, request.RequiredPermission, now, cancellationToken);
        if (!hasPermission)
            return false;

        var coverage = await GetActorCoverageAsync(tenantId, request.ActorUserId, request.LegalEntityId, cancellationToken);
        if (coverage.Actor is null)
            return false;

        var actorAssignment = await _positionAssignmentRepository.GetActivePrimaryAsync(
            tenantId, coverage.Actor.Id, cancellationToken);
        if (actorAssignment is null)
            return false;

        var coverageRows = await _positionRepository.ListCoverageByOwnerPositionAsync(
            tenantId, request.LegalEntityId, actorAssignment.PositionId, cancellationToken);
        return coverageRows.Any(c => c.Status == ManagementCoverageRecord.StatusActive);
    }

    private async Task AddManagedVisibilityAsync(
        Guid tenantId, Guid legalEntityId, Guid ownerPositionId, HashSet<Guid> candidateIds, CancellationToken ct)
    {
        // One load of the legal entity's active coverage: the actor's own rows, plus the
        // reporting-structure rows the position-tree walk below follows.
        var activeCoverage = await _positionRepository.ListActiveCoverageByLegalEntityAsync(
            tenantId, legalEntityId, ct);
        var coverageRows = activeCoverage.Where(c => c.OwnerPositionId == ownerPositionId).ToList();

        var directlyCoveredPositionIds = coverageRows
            .Where(c => c.CoveredTargetType == ManagementCoverageRecord.TargetPosition && c.CoveredPositionId is not null)
            .Select(c => c.CoveredPositionId!.Value);
        var coveredPositionIds = ManagementCoverageTree.ExpandReportingStructure(
            activeCoverage, directlyCoveredPositionIds, ownerPositionId).ToList();

        var coveredDepartmentIds = coverageRows
            .Where(c => c.CoveredTargetType == ManagementCoverageRecord.TargetDepartment && c.CoveredDepartmentId is not null)
            .Select(c => c.CoveredDepartmentId!.Value)
            .ToList();

        var hasCompanyWideCoverage = coverageRows.Any(c => c.CoveredTargetType == ManagementCoverageRecord.TargetCompany);

        // Position coverage: direct holder(s) of each covered position (one batched lookup for
        // every covered position), plus their full reporting-line subtree.
        var positionHolderIds = new HashSet<Guid>();
        if (coveredPositionIds.Count > 0)
        {
            var holdersByPosition = await _positionAssignmentRepository.GetActiveHoldersByPositionIdsAsync(
                tenantId, coveredPositionIds, ct);
            foreach (var holders in holdersByPosition.Values)
            {
                foreach (var holder in holders)
                    positionHolderIds.Add(holder.EmployeeId);
            }
        }

        if (positionHolderIds.Count > 0)
        {
            candidateIds.UnionWith(positionHolderIds);
            var descendantIds = await _closureRepository.GetDescendantEmployeeIdsAsync(tenantId, positionHolderIds, ct);
            candidateIds.UnionWith(descendantIds);
        }

        // Department coverage: employees directly in each covered department or any of its
        // descendant departments.
        var expandedDepartmentIds = new HashSet<Guid>(coveredDepartmentIds);
        if (coveredDepartmentIds.Count > 0)
        {
            var descendantDeptIds = await _departmentRepository.GetDescendantDepartmentIdsAsync(
                tenantId, legalEntityId, coveredDepartmentIds, ct);
            expandedDepartmentIds.UnionWith(descendantDeptIds);
        }

        if (expandedDepartmentIds.Count > 0)
        {
            var departmentEmployeeIds = await _employeeRepository.ListActiveEmployeeIdsAsync(
                tenantId, legalEntityId, expandedDepartmentIds, ct);
            candidateIds.UnionWith(departmentEmployeeIds);
        }

        // Company-wide coverage: every active employee in the legal entity.
        if (hasCompanyWideCoverage)
        {
            var allEmployeeIds = await _employeeRepository.ListActiveEmployeeIdsAsync(
                tenantId, legalEntityId, null, ct);
            candidateIds.UnionWith(allEmployeeIds);
        }
    }

    public async Task<Result<EmployeeApprovalRoute>> ResolveApproverAsync(
        EmployeeApprovalRouteRequest request, CancellationToken cancellationToken = default)
    {
        var tenantId = _currentUser.TenantId;
        var now = _clock.UtcNow;

        var subject = await _employeeRepository.GetByIdAsync(tenantId, request.SubjectEmployeeId, cancellationToken);
        if (subject is null || subject.LegalEntityId != request.LegalEntityId)
        {
            return Result<EmployeeApprovalRoute>.NotFound(
                "Subject employee was not found in the requested legal entity.");
        }

        // The subject's upward reporting chain (nearest manager first) is the walk order for the
        // reporting-line fallback tier, which must stay upward-only. It is NOT used to gate
        // coverage-based candidates any more - manual management coverage is authoritative and can
        // legitimately name an owner outside the subject's reporting line (e.g. an HR business
        // partner covering a department they don't formally manage). See
        // "Manual coverage owner eligibility correction" in the Part 0 report.
        var ancestorChain = await _closureRepository.GetAncestorChainEmployeeIdsAsync(
            tenantId, subject.Id, cancellationToken);

        // Coverage-based candidates only need the narrower guard: never the subject themselves,
        // and never a subordinate of the subject (which would let a report approve their own
        // manager's request - a reverse-approval hole regardless of how coverage is configured).
        var descendantsOfSubject = await _closureRepository.GetDescendantEmployeeIdsAsync(
            tenantId, new[] { subject.Id }, cancellationToken);
        var descendantSet = descendantsOfSubject.ToHashSet();

        var subjectAssignment = await _positionAssignmentRepository.GetActivePrimaryAsync(
            tenantId, subject.Id, cancellationToken);

        IReadOnlyList<ManagementCoverageRecord> positionCoverage = Array.Empty<ManagementCoverageRecord>();
        if (subjectAssignment is not null)
        {
            positionCoverage = await _positionRepository.ListActiveCoverageByCoveredTargetAsync(
                tenantId, request.LegalEntityId, ManagementCoverageRecord.TargetPosition,
                subjectAssignment.PositionId, null, null, cancellationToken);
        }

        IReadOnlyList<ManagementCoverageRecord> departmentCoverage = Array.Empty<ManagementCoverageRecord>();
        if (subject.DepartmentId is { } subjectDepartmentId)
        {
            departmentCoverage = await _positionRepository.ListActiveCoverageByCoveredTargetAsync(
                tenantId, request.LegalEntityId, ManagementCoverageRecord.TargetDepartment,
                null, subjectDepartmentId, null, cancellationToken);
        }

        foreach (var (records, source) in OrderCoverageTiers(positionCoverage, departmentCoverage))
        {
            var route = await TryResolveFromCoverageAsync(
                tenantId, request, records, subject.Id, descendantSet, source, now, cancellationToken);
            if (route is not null)
                return Result<EmployeeApprovalRoute>.Success(route);
        }

        // Reporting-line tier: the whole chain's employees, permission grants and primary assignments are
        // loaded in one query each (Improvements task 14), then walked nearest-first in memory.
        if (ancestorChain.Count == 0)
        {
            return Result<EmployeeApprovalRoute>.UnprocessableEntity(
                "No eligible approver was found for this employee and action.");
        }

        var ancestorsById = await _employeeRepository.ListByIdsAsync(tenantId, ancestorChain, cancellationToken);
        var ancestorsInLegalEntity = ancestorsById.Values.Where(e => e.LegalEntityId == request.LegalEntityId).ToList();
        var ancestorUserIdsWithPermission = await _permissionRepository.ListUserIdsHoldingPermissionAsync(
            ancestorsInLegalEntity.Select(e => e.UserId).Distinct().ToList(), request.RequiredPermission, now, cancellationToken);
        var ancestorPrimaryByEmployeeId = await _positionAssignmentRepository.GetActivePrimaryByEmployeeIdsAsync(
            tenantId, ancestorsInLegalEntity.Select(e => e.Id).ToList(), cancellationToken);

        foreach (var ancestorEmployeeId in ancestorChain)
        {
            if (!ancestorsById.TryGetValue(ancestorEmployeeId, out var ancestorEmployee)
                || ancestorEmployee.LegalEntityId != request.LegalEntityId)
                continue;

            if (!ancestorUserIdsWithPermission.Contains(ancestorEmployee.UserId))
                continue;

            if (!ancestorPrimaryByEmployeeId.TryGetValue(ancestorEmployeeId, out var ancestorAssignment))
                continue;

            return Result<EmployeeApprovalRoute>.Success(new EmployeeApprovalRoute(
                ancestorEmployeeId, ancestorEmployee.UserId, ancestorAssignment.PositionId,
                request.RequiredPermission, request.Purpose, EmployeeApprovalRouteSource.ReportingLine, null));
        }

        return Result<EmployeeApprovalRoute>.UnprocessableEntity(
            "No eligible approver was found for this employee and action.");
    }

    public async Task<IReadOnlyCollection<Guid>> ResolveApprovalInboxScopeAsync(
        EmployeeApprovalInboxScopeRequest request, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.IsAuthenticated || _currentUser.UserId == Guid.Empty || _currentUser.TenantId == Guid.Empty)
            return Array.Empty<Guid>();
        if (request.CandidateEmployeeIds.Count == 0)
            return Array.Empty<Guid>();

        var tenantId = _currentUser.TenantId;
        var now = _clock.UtcNow;

        var reviewerEmployee = await _employeeRepository.GetByUserAndLegalEntityAsync(
            tenantId, _currentUser.UserId, request.LegalEntityId, cancellationToken);
        if (reviewerEmployee is null)
            return Array.Empty<Guid>();

        var reviewerHasPermission = await _permissionRepository.UserHasPermissionCodeAsync(
            _currentUser.UserId, request.RequiredPermission, now, cancellationToken);
        if (!reviewerHasPermission)
            return Array.Empty<Guid>();

        var candidateIds = request.CandidateEmployeeIds.Distinct().ToList();
        var routes = await ResolveApproversAsync(
            new EmployeeApprovalRoutesRequest(request.LegalEntityId, request.RequiredPermission, request.Purpose, candidateIds),
            cancellationToken);
        return candidateIds
            .Where(id => routes.TryGetValue(id, out var route) && route.ApproverUserId == _currentUser.UserId)
            .ToList();
    }

    /// <summary>Subjects per batch: keeps the id lists well under SQL Server's parameter limit for a whole company.</summary>
    private const int SubjectBatchSize = 500;

    public async Task<IReadOnlyDictionary<Guid, EmployeeApprovalRoute>> ResolveApproversAsync(
        EmployeeApprovalRoutesRequest request, CancellationToken cancellationToken = default)
    {
        var routes = new Dictionary<Guid, EmployeeApprovalRoute>();
        foreach (var batch in request.SubjectEmployeeIds.Distinct().Chunk(SubjectBatchSize))
            await ResolveApproverBatchAsync(request, batch, routes, cancellationToken);
        return routes;
    }

    private async Task ResolveApproverBatchAsync(
        EmployeeApprovalRoutesRequest request, IReadOnlyCollection<Guid> candidateIds,
        Dictionary<Guid, EmployeeApprovalRoute> routes, CancellationToken cancellationToken)
    {
        var tenantId = _currentUser.TenantId;
        var now = _clock.UtcNow;

        // Phase 1: subjects + their active primary assignments, one batch each.
        var subjectsById = await _employeeRepository.ListByIdsAsync(tenantId, candidateIds, cancellationToken);
        var subjects = candidateIds
            .Select(id => subjectsById.TryGetValue(id, out var e) ? e : null)
            .Where(e => e is not null && e!.LegalEntityId == request.LegalEntityId)
            .Cast<ONEVO.Domain.Features.CoreHr.Entities.Employee>()
            .ToList();
        if (subjects.Count == 0)
            return;

        var subjectPrimaryByEmployeeId = await _positionAssignmentRepository.GetActivePrimaryByEmployeeIdsAsync(
            tenantId, subjects.Select(s => s.Id).ToList(), cancellationToken);

        // Phase 2: coverage rows for every covered position/department the subjects touch.
        var subjectPositionIds = subjectPrimaryByEmployeeId.Values.Select(pa => pa.PositionId).Distinct().ToList();
        var subjectDepartmentIds = subjects.Where(s => s.DepartmentId is not null)
            .Select(s => s.DepartmentId!.Value).Distinct().ToList();

        var positionCoverageByCoveredPositionId = await _positionRepository.ListActivePositionCoverageByCoveredPositionIdsAsync(
            tenantId, request.LegalEntityId, subjectPositionIds, cancellationToken);
        var departmentCoverageByCoveredDepartmentId = await _positionRepository.ListActiveDepartmentCoverageByCoveredDepartmentIdsAsync(
            tenantId, request.LegalEntityId, subjectDepartmentIds, cancellationToken);

        // Phase 3: owner positions, their active holders, and ancestor chains for every subject
        // plus every holder discovered - a holder's ancestor chain tells us whether they are a
        // subordinate of a given subject (holder in descendants(subject) iff subject in
        // ancestors(holder)), avoiding a separate descendant-expansion query entirely.
        var ownerPositionIds = positionCoverageByCoveredPositionId.Values.SelectMany(rows => rows)
            .Concat(departmentCoverageByCoveredDepartmentId.Values.SelectMany(rows => rows))
            .Select(r => r.OwnerPositionId).Distinct().ToList();

        var ownerPositionsById = (await _positionRepository.GetByIdsAsync(tenantId, ownerPositionIds, cancellationToken))
            .ToDictionary(p => p.Id);
        var holdersByOwnerPositionId = await _positionAssignmentRepository.GetActiveHoldersByPositionIdsAsync(
            tenantId, ownerPositionIds, cancellationToken);

        var allHolderEmployeeIds = holdersByOwnerPositionId.Values.SelectMany(h => h)
            .Select(h => h.EmployeeId).Distinct().ToList();
        var ancestorLookupIds = subjects.Select(s => s.Id).Concat(allHolderEmployeeIds).Distinct().ToList();
        var ancestorChainsByEmployeeId = await _closureRepository.GetAncestorChainsAsync(
            tenantId, ancestorLookupIds, cancellationToken);

        // Phase 4: every employee a holder or a reporting-line ancestor could resolve to, plus
        // their active-primary-assignment status (needed for the reporting-line tier's "ancestor
        // must have an active primary assignment" gate) and permission grants - all batched over
        // the full id union discovered so far, one call each, regardless of candidate count.
        var allAncestorIds = ancestorChainsByEmployeeId.Values.SelectMany(chain => chain).Distinct().ToList();
        var resolvableEmployeeIds = allHolderEmployeeIds.Concat(allAncestorIds).Distinct().ToList();

        var activeHolderIdsInLegalEntity = (await _employeeRepository.ListActiveEmployeeIdsByIdsAsync(
            tenantId, request.LegalEntityId, allHolderEmployeeIds, cancellationToken)).ToHashSet();
        var resolvableEmployeesById = await _employeeRepository.ListByIdsAsync(
            tenantId, resolvableEmployeeIds, cancellationToken);
        var ancestorPrimaryByEmployeeId = await _positionAssignmentRepository.GetActivePrimaryByEmployeeIdsAsync(
            tenantId, allAncestorIds, cancellationToken);

        var allPermissionUserIds = resolvableEmployeesById.Values.Select(e => e.UserId).Distinct().ToList();
        var userIdsWithPermission = await _permissionRepository.ListUserIdsHoldingPermissionAsync(
            allPermissionUserIds, request.RequiredPermission, now, cancellationToken);

        // Phase 5: replay ResolveApproverAsync's exact priority walk in memory, per subject - no
        // further database calls from here on.
        foreach (var subject in subjects)
        {
            EmployeeApprovalRoute? route = null;

            var positionCoverage = subjectPrimaryByEmployeeId.TryGetValue(subject.Id, out var primary)
                && positionCoverageByCoveredPositionId.TryGetValue(primary.PositionId, out var positionRows)
                    ? positionRows
                    : Array.Empty<ManagementCoverageRecord>();
            var departmentCoverage = subject.DepartmentId is { } departmentId
                && departmentCoverageByCoveredDepartmentId.TryGetValue(departmentId, out var departmentRows)
                    ? departmentRows
                    : Array.Empty<ManagementCoverageRecord>();

            foreach (var (records, source) in OrderCoverageTiers(positionCoverage, departmentCoverage))
            {
                route = TryResolveFromCoverageInMemory(
                    request, records, source, subject.Id, ownerPositionsById, holdersByOwnerPositionId,
                    ancestorChainsByEmployeeId, activeHolderIdsInLegalEntity, resolvableEmployeesById,
                    userIdsWithPermission);
                if (route is not null)
                    break;
            }

            if (route is null && ancestorChainsByEmployeeId.TryGetValue(subject.Id, out var ownAncestors))
            {
                foreach (var ancestorEmployeeId in ownAncestors)
                {
                    if (!resolvableEmployeesById.TryGetValue(ancestorEmployeeId, out var ancestorEmployee)
                        || ancestorEmployee.LegalEntityId != request.LegalEntityId
                        || !userIdsWithPermission.Contains(ancestorEmployee.UserId)
                        || !ancestorPrimaryByEmployeeId.TryGetValue(ancestorEmployeeId, out var ancestorAssignment))
                        continue;

                    route = new EmployeeApprovalRoute(
                        ancestorEmployeeId, ancestorEmployee.UserId, ancestorAssignment.PositionId,
                        request.RequiredPermission, request.Purpose, EmployeeApprovalRouteSource.ReportingLine, null);
                    break;
                }
            }

            if (route is not null)
                routes[subject.Id] = route;
        }
    }

    /// <summary>The coverage tiers an approver is looked up in, in order. Coverage someone set up by
    /// hand outranks the coverage generated from the reporting structure: an admin who names an
    /// owner for a position or department means that owner, even when the position also reports
    /// to someone. So manual position coverage, then manual department coverage, then the
    /// reporting-structure rows (position, then department). Each tier keeps its rows' OwnerOrder.
    /// ResolveApproverAsync and ResolveApproversAsync must both walk this same order.</summary>
    private static IEnumerable<(IReadOnlyList<ManagementCoverageRecord> Records, EmployeeApprovalRouteSource Source)>
        OrderCoverageTiers(
            IReadOnlyList<ManagementCoverageRecord> positionCoverage,
            IReadOnlyList<ManagementCoverageRecord> departmentCoverage)
    {
        yield return (positionCoverage.Where(IsManual).ToList(), EmployeeApprovalRouteSource.PositionCoverage);
        yield return (departmentCoverage.Where(IsManual).ToList(), EmployeeApprovalRouteSource.DepartmentCoverage);
        yield return (positionCoverage.Where(r => !IsManual(r)).ToList(), EmployeeApprovalRouteSource.PositionCoverage);
        yield return (departmentCoverage.Where(r => !IsManual(r)).ToList(), EmployeeApprovalRouteSource.DepartmentCoverage);
    }

    private static bool IsManual(ManagementCoverageRecord r) =>
        string.Equals(r.Source, ManagementCoverageRecord.SourceManual, StringComparison.OrdinalIgnoreCase);

    private static EmployeeApprovalRoute? TryResolveFromCoverageInMemory(
        EmployeeApprovalRoutesRequest request,
        IReadOnlyList<ManagementCoverageRecord> records,
        EmployeeApprovalRouteSource source,
        Guid subjectEmployeeId,
        IReadOnlyDictionary<Guid, ONEVO.Domain.Features.OrgStructure.Entities.Position> ownerPositionsById,
        IReadOnlyDictionary<Guid, IReadOnlyList<PositionActiveHolder>> holdersByOwnerPositionId,
        IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> ancestorChainsByEmployeeId,
        IReadOnlyCollection<Guid> activeHolderIdsInLegalEntity,
        IReadOnlyDictionary<Guid, ONEVO.Domain.Features.CoreHr.Entities.Employee> resolvableEmployeesById,
        IReadOnlyCollection<Guid> userIdsWithPermission)
    {
        foreach (var record in records)
        {
            if (!ownerPositionsById.TryGetValue(record.OwnerPositionId, out var ownerPosition) || !ownerPosition.IsActive)
                continue;
            if (!holdersByOwnerPositionId.TryGetValue(record.OwnerPositionId, out var holders))
                continue;

            var resolvedHolder = holders.Count switch
            {
                0 => null,
                1 => holders[0],
                _ => record.ResponsibleEmployeeId is { } chosenId
                    ? holders.FirstOrDefault(h => h.EmployeeId == chosenId)
                    : null,
            };
            if (resolvedHolder is null)
                continue;
            if (resolvedHolder.EmployeeId == subjectEmployeeId)
                continue;
            // holder in descendants(subject) iff subject in ancestors(holder).
            if (ancestorChainsByEmployeeId.TryGetValue(resolvedHolder.EmployeeId, out var holderAncestors)
                && holderAncestors.Contains(subjectEmployeeId))
                continue;
            if (!activeHolderIdsInLegalEntity.Contains(resolvedHolder.EmployeeId))
                continue;
            if (!resolvableEmployeesById.TryGetValue(resolvedHolder.EmployeeId, out var candidateEmployee))
                continue;
            if (!userIdsWithPermission.Contains(candidateEmployee.UserId))
                continue;

            return new EmployeeApprovalRoute(
                resolvedHolder.EmployeeId, candidateEmployee.UserId, record.OwnerPositionId,
                request.RequiredPermission, request.Purpose, source, record.OwnerOrder, !IsManual(record));
        }
        return null;
    }

    /// <summary>Walks one ordered set of coverage records (already sorted by OwnerOrder ascending)
    /// looking for the first owner-level whose resolved holder is eligible, legal-entity matched,
    /// and holds the required permission - mirroring GetCoverageResolutionQueryHandler's holder-
    /// disambiguation exactly: a single holder resolves automatically, multiple holders require
    /// ResponsibleEmployeeId, and an unresolved level is skipped (not treated as a dead end) so the
    /// next backup order is still tried.
    ///
    /// Manual management coverage is authoritative: the resolved owner is NOT required to be a
    /// reporting-line ancestor of the subject (an HR business partner or other manually configured
    /// owner outside the org chart is a legitimate, intended case - see "Manual coverage owner
    /// eligibility correction" in the Part 0 report). The only hierarchy-derived guard kept here is
    /// that the owner must not be a subordinate of the subject, which would otherwise let a report
    /// approve their own manager's request.</summary>
    private async Task<EmployeeApprovalRoute?> TryResolveFromCoverageAsync(
        Guid tenantId,
        EmployeeApprovalRouteRequest request,
        IReadOnlyList<ManagementCoverageRecord> records,
        Guid subjectEmployeeId,
        HashSet<Guid> descendantsOfSubject,
        EmployeeApprovalRouteSource source,
        DateTimeOffset now,
        CancellationToken ct)
    {
        if (records.Count == 0)
            return null;

        // Every owner position, its holders, and the resolved holders' status, employee row and permission
        // are loaded in one query each for the whole record list (Improvements task 14); the walk below is the
        // same record-by-record priority walk, in memory.
        var ownerPositionIds = records.Select(r => r.OwnerPositionId).Distinct().ToList();
        var ownerPositionsById = (await _positionRepository.GetByIdsAsync(tenantId, ownerPositionIds, ct))
            .ToDictionary(p => p.Id);
        var holdersByOwnerPositionId = await _positionAssignmentRepository.GetActiveHoldersByPositionIdsAsync(
            tenantId, ownerPositionIds, ct);

        var resolvedHolderByRecord = new Dictionary<ManagementCoverageRecord, PositionActiveHolder>();
        foreach (var record in records)
        {
            if (!ownerPositionsById.TryGetValue(record.OwnerPositionId, out var ownerPosition) || !ownerPosition.IsActive)
                continue;

            var holders = holdersByOwnerPositionId.GetValueOrDefault(record.OwnerPositionId) ?? Array.Empty<PositionActiveHolder>();
            var resolvedHolder = holders.Count switch
            {
                0 => null,
                1 => holders[0],
                _ => record.ResponsibleEmployeeId is { } chosenId
                    ? holders.FirstOrDefault(h => h.EmployeeId == chosenId)
                    : null,
            };

            if (resolvedHolder is null)
                continue;

            // Never the subject's own position/self.
            if (resolvedHolder.EmployeeId == subjectEmployeeId)
                continue;

            // Never a subordinate of the subject - manual coverage is authoritative outside the
            // reporting line, but never in the reverse-approval direction.
            if (descendantsOfSubject.Contains(resolvedHolder.EmployeeId))
                continue;

            resolvedHolderByRecord[record] = resolvedHolder;
        }

        if (resolvedHolderByRecord.Count == 0)
            return null;

        var candidateIds = resolvedHolderByRecord.Values.Select(h => h.EmployeeId).Distinct().ToList();

        // Same tenant + same legal entity + active employee, in one chokepoint call - the resolved holder's
        // PositionAssignment being active does not by itself guarantee the employee's own employment status
        // is still active.
        var activeCandidateIds = (await _employeeRepository.ListActiveEmployeeIdsByIdsAsync(
            tenantId, request.LegalEntityId, candidateIds, ct)).ToHashSet();
        var candidatesById = await _employeeRepository.ListByIdsAsync(tenantId, candidateIds, ct);
        var candidateUserIdsWithPermission = await _permissionRepository.ListUserIdsHoldingPermissionAsync(
            candidatesById.Values.Where(e => activeCandidateIds.Contains(e.Id)).Select(e => e.UserId).Distinct().ToList(),
            request.RequiredPermission, now, ct);

        foreach (var record in records)
        {
            if (!resolvedHolderByRecord.TryGetValue(record, out var resolvedHolder))
                continue;
            if (!activeCandidateIds.Contains(resolvedHolder.EmployeeId))
                continue;
            if (!candidatesById.TryGetValue(resolvedHolder.EmployeeId, out var candidateEmployee))
                continue;
            if (!candidateUserIdsWithPermission.Contains(candidateEmployee.UserId))
                continue;

            return new EmployeeApprovalRoute(
                resolvedHolder.EmployeeId,
                candidateEmployee.UserId,
                record.OwnerPositionId,
                request.RequiredPermission,
                request.Purpose,
                source,
                record.OwnerOrder,
                !IsManual(record));
        }

        return null;
    }
}
