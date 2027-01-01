using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.DTOs;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Commands.UpdateMyNotificationPreference;

/// <summary>Saves the current user's own alert choices. There is no user id on purpose: nobody can change another user's.</summary>
public sealed record UpdateMyNotificationPreferenceCommand(string SoundKey, bool SoundEnabled, bool DesktopEnabled)
    : IRequest<Result<NotificationPreferenceResponse>>;

public sealed class UpdateMyNotificationPreferenceCommandValidator : AbstractValidator<UpdateMyNotificationPreferenceCommand>
{
    public UpdateMyNotificationPreferenceCommandValidator()
    {
        RuleFor(x => x.SoundKey)
            .Must(key => NotificationSounds.All.Contains(key, StringComparer.Ordinal))
            .WithMessage($"Choose one of these sounds: {string.Join(", ", NotificationSounds.All)}.");
    }
}
