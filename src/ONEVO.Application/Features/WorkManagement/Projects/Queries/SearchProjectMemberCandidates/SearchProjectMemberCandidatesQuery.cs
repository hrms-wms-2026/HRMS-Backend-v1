using MediatR;
using ONEVO.Application.Common.Models;

namespace ONEVO.Application.Features.WorkManagement.Projects.Queries.SearchProjectMemberCandidates;

/// <summary>People who can be added to a project, by name ('' or null = everyone, alphabetically).</summary>
public sealed record SearchProjectMemberCandidatesQuery(string? Search) : IRequest<Result<IReadOnlyList<ProjectMemberCandidateResponse>>>;

/// <summary>A pickable person: display name, avatar, and their primary position and department (null when none) so
/// same-named people can be told apart.</summary>
public sealed record ProjectMemberCandidateResponse(
    Guid EmployeeId, string Name, Guid? AvatarFileId, string? PositionName = null, string? DepartmentName = null);
