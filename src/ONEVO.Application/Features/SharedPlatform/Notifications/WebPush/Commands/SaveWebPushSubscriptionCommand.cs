using System.Buffers.Text;
using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Exceptions;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.WebPush.Commands;

/// <summary>Registers the caller's browser for popups while the web app is closed. Sent again on every start, and safe to repeat.</summary>
public sealed record SaveWebPushSubscriptionCommand(string Endpoint, string P256dh, string Auth) : IRequest<Result>;

public sealed class SaveWebPushSubscriptionCommandValidator : AbstractValidator<SaveWebPushSubscriptionCommand>
{
    private const int PublicKeyBytes = 65;
    private const int AuthSecretBytes = 16;

    public SaveWebPushSubscriptionCommandValidator()
    {
        RuleFor(x => x.Endpoint)
            .Must(WebPushEndpoints.IsAllowed).WithMessage("This browser's push service is not supported.")
            .MaximumLength(WebPushSubscription.MaxEndpointLength);
        RuleFor(x => x.P256dh).Must(value => IsKey(value, PublicKeyBytes)).WithMessage("The browser key is not valid.");
        RuleFor(x => x.Auth).Must(value => IsKey(value, AuthSecretBytes)).WithMessage("The browser secret is not valid.");
    }

    private static bool IsKey(string? value, int bytes)
        => value is not null && Base64Url.IsValid(value, out var length) && length == bytes;
}

public sealed class SaveWebPushSubscriptionCommandHandler(
    ICurrentUser currentUser, IWebPushSubscriptionRepository subscriptions, IUnitOfWork unitOfWork, IDateTimeProvider clock)
    : IRequestHandler<SaveWebPushSubscriptionCommand, Result>
{
    /// <summary>Browsers per user. Forgotten ones drop out instead of adding up.</summary>
    public const int MaxPerUser = 10;

    public async Task<Result> Handle(SaveWebPushSubscriptionCommand request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");

        var now = clock.UtcNow;
        var subscription = await subscriptions.GetTrackedByEndpointAsync(currentUser.TenantId, request.Endpoint, ct);
        if (subscription is null)
        {
            subscription = new WebPushSubscription
            {
                Id = Guid.NewGuid(), TenantId = currentUser.TenantId, Endpoint = request.Endpoint, CreatedAt = now
            };
            await subscriptions.AddAsync(subscription, ct);
        }

        // On a shared computer the browser keeps its endpoint when someone else signs in: it now belongs to them, so the
        // previous person's popups stop appearing there.
        subscription.UserId = currentUser.UserId;
        subscription.P256dh = request.P256dh;
        subscription.Auth = request.Auth;
        subscription.ConfirmedAt = now;

        var others = (await subscriptions.ListTrackedAsync(currentUser.TenantId, currentUser.UserId, ct))
            .Where(s => s.Id != subscription.Id);
        foreach (var oldest in others.Skip(MaxPerUser - 1))
            subscriptions.Remove(oldest);

        try
        {
            await unitOfWork.SaveChangesAsync(ct);
        }
        catch (UniqueConstraintConflictException)
        {
            // Two tabs started together: the other one just saved this same browser.
        }
        return Result.Success();
    }
}
