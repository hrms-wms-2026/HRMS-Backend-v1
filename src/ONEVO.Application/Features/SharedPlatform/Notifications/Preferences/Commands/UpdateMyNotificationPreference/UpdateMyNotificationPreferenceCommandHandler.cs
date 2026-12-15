using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.DTOs;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Commands.UpdateMyNotificationPreference;

public sealed class UpdateMyNotificationPreferenceCommandHandler(
    ICurrentUser currentUser, IUserNotificationPreferenceRepository preferences, IUnitOfWork unitOfWork, IDateTimeProvider clock)
    : IRequestHandler<UpdateMyNotificationPreferenceCommand, Result<NotificationPreferenceResponse>>
{
    public async Task<Result<NotificationPreferenceResponse>> Handle(UpdateMyNotificationPreferenceCommand request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result<NotificationPreferenceResponse>.Forbidden("Authentication required.");

        var preference = await preferences.GetTrackedAsync(currentUser.TenantId, currentUser.UserId, ct);
        if (preference is null)
        {
            preference = new UserNotificationPreference
            {
                Id = Guid.NewGuid(), TenantId = currentUser.TenantId, UserId = currentUser.UserId
            };
            await preferences.AddAsync(preference, ct);
        }

        preference.SoundKey = request.SoundKey;
        preference.SoundEnabled = request.SoundEnabled;
        preference.DesktopEnabled = request.DesktopEnabled;
        preference.UpdatedAt = clock.UtcNow;

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (UniqueConstraintConflictException)
        {
            // Two first saves at once (double click, two tabs): the other one created the row.
            return Result<NotificationPreferenceResponse>.Conflict("Your preferences were just saved from another window. Try again.");
        }

        return Result<NotificationPreferenceResponse>.Success(NotificationPreferenceResponse.From(preference));
    }
}
