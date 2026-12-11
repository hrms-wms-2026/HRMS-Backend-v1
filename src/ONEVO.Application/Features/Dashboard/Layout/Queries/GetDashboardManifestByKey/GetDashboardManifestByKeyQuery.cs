using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.Dashboard.Layout.DTOs;

namespace ONEVO.Application.Features.Dashboard.Layout.Queries.GetDashboardManifestByKey;

public sealed record GetDashboardManifestByKeyQuery(string DashboardKey, string Breakpoint)
    : IRequest<Result<DashboardManifestDto>>;
