using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.Tenancy.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.Tenancy.Queries.ListTenantAuditLog;

/// <param name="Search">Part of the action, the resource type, the user's e-mail or the IP address; or a whole user or resource id.</param>
public sealed record ListTenantAuditLogQuery(
    Guid TenantId,
    int Page,
    int PageSize,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<TenantAuditLogListResponse>>;
