using FluentValidation;
using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.RepositoryInterfaces;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.RepositoryInterfaces;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.WebPush.Commands;

/// <summary>Stops popups in the caller's browser (popups turned off, or signing out). Succeeds when there is nothing to remove.</summary>
public sealed record DeleteWebPushSubscriptionCommand(string Endpoint) : IRequest<Result>;

public sealed class DeleteWebPushSubscriptionCommandValidator : AbstractValidator<DeleteWebPushSubscriptionCommand>
{
    public DeleteWebPushSubscriptionCommandValidator()
        => RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(WebPushSubscription.MaxEndpointLength);
}

public sealed class DeleteWebPushSubscriptionCommandHandler(
    ICurrentUser currentUser, IWebPushSubscriptionRepository subscriptions, IUnitOfWork unitOfWork)
    : IRequestHandler<DeleteWebPushSubscriptionCommand, Result>
{
    public async Task<Result> Handle(DeleteWebPushSubscriptionCommand request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated)
            return Result.Forbidden("Authentication required.");

        var subscription = await subscriptions.GetTrackedByEndpointAsync(currentUser.TenantId, request.Endpoint, ct);
        if (subscription is not null && subscription.UserId == currentUser.UserId)
        {
            subscriptions.Remove(subscription);
            await unitOfWork.SaveChangesAsync(ct);
        }
        return Result.Success();
    }
}
