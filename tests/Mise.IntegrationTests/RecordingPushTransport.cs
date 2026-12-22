using System.Collections.Concurrent;
using Mise.Server.Data;
using Mise.Server.Notifications;

namespace Mise.IntegrationTests;

/// <summary>
/// Stands in for the push services: keeps what would have been sent, and answers as a push service would. An endpoint
/// ending "/gone" is answered 410 Gone, one ending "/down" fails; everything else is taken.
/// </summary>
public sealed class RecordingPushTransport : IPushTransport
{
    public ConcurrentQueue<(string Endpoint, PushPayload Payload, bool Urgent)> Sent { get; } = new();

    public Task<PushOutcome> SendAsync(PushSubscriptionEntity device, PushPayload payload, TimeSpan timeToLive, bool urgent, CancellationToken ct)
    {
        Sent.Enqueue((device.Endpoint, payload, urgent));
        return Task.FromResult(device.Endpoint.EndsWith("/gone", StringComparison.Ordinal) ? PushOutcome.Gone
            : device.Endpoint.EndsWith("/down", StringComparison.Ordinal) ? PushOutcome.Failed
            : PushOutcome.Delivered);
    }

    /// <summary>What was sent to one endpoint, oldest first.</summary>
    public IReadOnlyList<PushPayload> To(string endpoint) => [.. Sent.Where(s => s.Endpoint == endpoint).Select(s => s.Payload)];
}
