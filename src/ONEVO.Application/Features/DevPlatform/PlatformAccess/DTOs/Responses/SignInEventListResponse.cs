namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Responses;

public sealed record SignInEventListResponse(
    IReadOnlyList<PlatformAuthEventResponse> Items,
    int TotalCount,
    int Page,
    int PageSize);
