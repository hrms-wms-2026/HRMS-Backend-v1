using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.DTOs;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.Preferences.Queries.GetMyNotificationPreference;

public sealed record GetMyNotificationPreferenceQuery : IRequest<Result<NotificationPreferenceResponse>>;
