using MediatR;
using ONEVO.Application.Common.Models;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;

namespace ONEVO.Application.Features.SharedPlatform.Notifications.WebPush.Queries;

public sealed record GetWebPushPublicKeyQuery : IRequest<Result<WebPushPublicKeyResponse>>;

/// <summary><c>PublicKey</c> is null when this server does not send Web Push.</summary>
public sealed record WebPushPublicKeyResponse(string? PublicKey);

public sealed class GetWebPushPublicKeyQueryHandler(ICurrentUser currentUser, IWebPushSender sender)
    : IRequestHandler<GetWebPushPublicKeyQuery, Result<WebPushPublicKeyResponse>>
{
    public Task<Result<WebPushPublicKeyResponse>> Handle(GetWebPushPublicKeyQuery request, CancellationToken ct)
        => Task.FromResult(currentUser.IsAuthenticated
            ? Result<WebPushPublicKeyResponse>.Success(new(sender.PublicKey))
            : Result<WebPushPublicKeyResponse>.Forbidden("Authentication required."));
}
