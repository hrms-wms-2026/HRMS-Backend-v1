using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Responses;

namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.Queries.ListSignInEvents;

/// <summary>One page of platform admin sign-in and access events, newest first.</summary>
/// <param name="Search">Part of the admin's name or e-mail, the IP address or the user agent; or a whole user id.</param>
public sealed record ListSignInEventsQuery(
    int Page,
    int PageSize,
    string? EventType = null,
    string? Search = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null) : IRequest<Result<SignInEventListResponse>>;
