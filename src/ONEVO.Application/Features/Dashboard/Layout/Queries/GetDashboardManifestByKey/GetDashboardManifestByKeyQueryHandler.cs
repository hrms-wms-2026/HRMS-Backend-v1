using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;
using ONEVO.Application.Features.Dashboard.Layout.Services;

namespace ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifestByKey;

public sealed class GetDashboardManifestByKeyQueryHandler(DashboardManifestBuilder manifestBuilder)
    : IRequestHandler<GetDashboardManifestByKeyQuery, Result<DashboardManifestDto>>
{
    public async Task<Result<DashboardManifestDto>> Handle(
        GetDashboardManifestByKeyQuery query,
        CancellationToken ct)
    {
        var built = await manifestBuilder.BuildByKeyAsync(query.DashboardKey, query.Breakpoint, ct);
        if (!built.IsSuccess)
        {
            return Result<DashboardManifestDto>.Failure(
                built.Error ?? "Dashboard request failed.",
                built.StatusCode ?? 400,
                built.ErrorCode);
        }

        return Result<DashboardManifestDto>.Success(DashboardManifestDtoFactory.Create(built.Value!));
    }
}
