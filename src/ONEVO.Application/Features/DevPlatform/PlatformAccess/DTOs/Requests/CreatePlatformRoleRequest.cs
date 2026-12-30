namespace ONEVO.Application.Features.DevPlatform.PlatformAccess.DTOs.Requests;

public record CreatePlatformRoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions);
