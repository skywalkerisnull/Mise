using System.Net;
using System.Text.Json;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Mise.Server.Data;

namespace Mise.Server.Notifications;

/// <summary>What became of one push: taken by the push service, gone for good (forget the device), or failed this time.</summary>
public enum PushOutcome { Delivered, Gone, Failed }

/// <summary>Hands one encrypted push to a device's push service. Tests swap it for one that only records.</summary>
public interface IPushTransport
{
    Task<PushOutcome> SendAsync(PushSubscriptionEntity device, PushPayload payload, TimeSpan timeToLive, bool urgent, CancellationToken ct);
}

/// <summary>
/// Web Push (RFC 8030) through Lib.Net.Http.WebPush: aes128gcm encryption to the browser's keys (RFC 8291) and a VAPID
/// signature (RFC 8292). Its HttpClient connects only to public addresses (SafeHttp), as the endpoint came from a browser.
/// </summary>
public sealed class WebPushTransport(HttpClient http, VapidKeys vapid, ILogger<WebPushTransport> log) : IPushTransport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PushOutcome> SendAsync(PushSubscriptionEntity device, PushPayload payload, TimeSpan timeToLive, bool urgent, CancellationToken ct)
    {
        var keys = await vapid.GetAsync(ct);
        var client = new PushServiceClient(http) { AutoRetryAfter = false };
        var subscription = new PushSubscription { Endpoint = device.Endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, device.P256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, device.Auth);
        var message = new PushMessage(JsonSerializer.Serialize(payload, Json))
        {
            TimeToLive = (int)Math.Clamp(timeToLive.TotalSeconds, 0, 2419200),
            Urgency = urgent ? PushMessageUrgency.High : PushMessageUrgency.Normal,
            // The same tag replaces what's waiting on the push service too (it may only be letters, digits, - and _).
            Topic = new string([.. payload.Tag.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_').Take(32)]) is { Length: > 0 } topic ? topic : null,
        };
        using var auth = new VapidAuthentication(keys.PublicKey, keys.PrivateKey) { Subject = keys.Subject };
        try
        {
            await client.RequestPushMessageDeliveryAsync(subscription, message, auth, VapidAuthenticationScheme.Vapid, ct);
            return PushOutcome.Delivered;
        }
        catch (PushServiceClientException e) when (e.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return PushOutcome.Gone;
        }
        catch (PushServiceClientException e)
        {
            log.LogWarning("Push to {Service} refused: {Status}", PushEndpoints.Service(device.Endpoint), (int)e.StatusCode);
            return PushOutcome.Failed;
        }
        catch (HttpRequestException e)
        {
            log.LogWarning("Push to {Service} failed: {Message}", PushEndpoints.Service(device.Endpoint), e.Message);
            return PushOutcome.Failed;
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            log.LogWarning("Push to {Service} timed out", PushEndpoints.Service(device.Endpoint));
            return PushOutcome.Failed;
        }
    }
}
