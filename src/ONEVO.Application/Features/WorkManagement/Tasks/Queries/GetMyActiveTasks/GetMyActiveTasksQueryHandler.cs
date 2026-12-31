using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.WorkManagement.Common.Services;
using ONEVO.Application.Features.WorkManagement.Tasks.DTOs.Responses;
using ONEVO.Application.Features.WorkManagement.Tasks.RepositoryInterfaces;

namespace ONEVO.Application.Features.WorkManagement.Tasks.Queries.GetMyActiveTasks;

public sealed class GetMyActiveTasksQueryHandler(
    ICurrentUser currentUser,
    IDateTimeProvider dateTime,
    ICallerIdentityResolver identity,
    IWorkTaskRepository tasks,
    Services.ITaskCoverReader? covers = null)
    : IRequestHandler<GetMyActiveTasksQuery, Result<MyTasksResponse>>
{
    public async Task<Result<MyTasksResponse>> Handle(GetMyActiveTasksQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<MyTasksResponse>.Forbidden();

        var tenantId = currentUser.TenantId;
        var employeeId = await identity.ResolveCallerEmployeeIdAsync(tenantId, currentUser.UserId, ct);
        if (employeeId is null)
            return Result<MyTasksResponse>.Forbidden("No employee record for the current user.");

        var today = DateOnly.FromDateTime(dateTime.UtcNow.UtcDateTime);
        var upcomingCutoff = today.AddDays(Math.Max(0, request.UpcomingDays));

        var rows = await tasks.GetMyActiveTasksAsync(tenantId, employeeId.Value, upcomingCutoff, ct);

        // Tasks covered today for a colleague who is away sit among the caller's own, marked as such.
        var coveredIds = covers is null ? null : await covers.ListCoveredTaskIdsAsync(tenantId, employeeId.Value, ct);
        var covered = coveredIds is { Count: > 0 }
            ? await tasks.GetActiveTasksAsync(tenantId, coveredIds, upcomingCutoff, ct)
            : [];

        MyTaskItem Item(MyTaskRow r, bool covering) => new(
            r.Id, r.ShortId, r.Title, r.DueDate, r.DueDate < today,
            r.ProjectId, r.ProjectName, r.ObjectiveId, r.Priority, covering);
        var items = rows.Select(r => Item(r, false)).Concat(covered.Select(r => Item(r, true)))
            .DistinctBy(i => i.TaskId).OrderBy(i => i.DueDate).ToList();

        return Result<MyTasksResponse>.Success(new MyTasksResponse(items));
    }
}
