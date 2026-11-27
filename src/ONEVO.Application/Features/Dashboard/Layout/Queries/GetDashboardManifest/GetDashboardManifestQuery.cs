using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;

namespace ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifest;

public sealed record GetDashboardManifestQuery(Guid DashboardId, string Breakpoint)
    : IRequest<Result<DashboardManifestDto>>;
