using System.Net;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ONEVO.Application.Features.SharedPlatform.Notifications.ServiceInterfaces;
using ONEVO.Application.Features.SharedPlatform.Notifications.WebPush;
using ONEVO.Domain.Features.SharedPlatform.Notifications.Entities;
using ONEVO.Infrastructure.Configuration;

namespace ONEVO.Infrastructure.Services.SharedPlatform.Notifications;

public sealed class WebPushSender(
    IHttpClientFactory http, IOptions<WebPushOptions> options, ILogger<WebPushSender> logger) : IWebPushSender
{
    public const string HttpClientName = "web-push";

    private readonly WebPushOptions _options = options.Value;

    public string? PublicKey => _options.IsComplete ? _options.PublicKey : null;

    public async Task<WebPushOutcome> SendAsync(
        WebPushSubscription subscription, string payloadJson, TimeSpan timeToLive, CancellationToken ct)
    {
        // Checked when it was saved, and again here: this is the line that makes the request.
        if (PublicKey is null || !WebPushEndpoints.IsAllowed(subscription.Endpoint))
            return WebPushOutcome.Rejected;

        using var vapid = new VapidAuthentication(_options.PublicKey, _options.PrivateKey) { Subject = _options.Subject };
        var client = new PushServiceClient(http.CreateClient(HttpClientName))
        {
            DefaultAuthentication = vapid,
            AutoRetryAfter = false // the outbox retries
        };
        var target = new PushSubscription { Endpoint = subscription.Endpoint };
        target.SetKey(PushEncryptionKeyName.P256DH, subscription.P256dh);
        target.SetKey(PushEncryptionKeyName.Auth, subscription.Auth);
        var message = new PushMessage(payloadJson)
        {
            TimeToLive = Math.Max(0, (int)timeToLive.TotalSeconds),
            Urgency = PushMessageUrgency.High
        };

        try
        {
            await client.RequestPushMessageDeliveryAsync(target, message, ct);
            return WebPushOutcome.Accepted;
        }
        catch (PushServiceClientException ex)
        {
            var outcome = ex.StatusCode switch
            {
                HttpStatusCode.NotFound or HttpStatusCode.Gone => WebPushOutcome.Gone,
                HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError => WebPushOutcome.Retry,
                _ => WebPushOutcome.Rejected
            };
            if (outcome != WebPushOutcome.Gone)
                logger.LogWarning("Web push to subscription {SubscriptionId} answered {StatusCode}.", subscription.Id, (int)ex.StatusCode);
            return outcome;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // The type only: the message can carry the endpoint.
            logger.LogWarning("Web push to subscription {SubscriptionId} failed: {Error}.", subscription.Id, ex.GetType().Name);
            return WebPushOutcome.Retry;
        }
    }
}
