using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.DTOs;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Queries.GetMyNotificationPreference;

public sealed class GetMyNotificationPreferenceQueryHandler(
    ICurrentUser currentUser, IUserNotificationPreferenceRepository preferences)
    : IRequestHandler<GetMyNotificationPreferenceQuery, Result<NotificationPreferenceResponse>>
{
    public async Task<Result<NotificationPreferenceResponse>> Handle(GetMyNotificationPreferenceQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<NotificationPreferenceResponse>.Forbidden("Authentication required.");

        var preference = await preferences.GetAsync(currentUser.TenantId, currentUser.UserId, ct);
        return Result<NotificationPreferenceResponse>.Success(NotificationPreferenceResponse.From(preference));
    }
}
