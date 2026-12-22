using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mise.Server.Data;
using Mise.Server.Notifications;

namespace Mise.UnitTests.Notifications;

/// <summary>
/// The real sender against a stand-in push service (no network): what reaches the push service is encrypted to the browser's
/// keys (RFC 8291, aes128gcm) and signed with Mise's VAPID key (RFC 8292), decrypted and checked here as a browser would.
/// </summary>
public class WebPushTransportTests
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private sealed class PushService(HttpStatusCode status) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public byte[] Body { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            return new HttpResponseMessage(status);
        }
    }

    /// <summary>A browser's side of a subscription: its P-256 key pair and auth secret.</summary>
    private sealed class Browser : IDisposable
    {
        public ECDiffieHellman Key { get; } = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        public byte[] Auth { get; } = RandomNumberGenerator.GetBytes(16);

        public byte[] PublicPoint
        {
            get
            {
                var q = Key.ExportParameters(false).Q;
                return [0x04, .. q.X!, .. q.Y!];
            }
        }

        public PushSubscriptionEntity Subscription(string endpoint) => new()
        {
            Endpoint = endpoint, P256dh = Base64Url.EncodeToString(PublicPoint), Auth = Base64Url.EncodeToString(Auth),
        };

        // RFC 8291 section 3.4 and RFC 8188: what the browser does with the body.
        public byte[] Decrypt(byte[] body)
        {
            var salt = body[..16];
            var idLength = body[20];
            var serverPoint = body[21..(21 + idLength)];
            var cipher = body[(21 + idLength)..];
            using var server = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = serverPoint[1..33], Y = serverPoint[33..65] },
            });
            var secret = Key.DeriveRawSecretAgreement(server.PublicKey);
            byte[] keyInfo = [.. "WebPush: info\0"u8, .. PublicPoint, .. serverPoint];
            var ikm = HKDF.Expand(HashAlgorithmName.SHA256, HKDF.Extract(HashAlgorithmName.SHA256, secret, Auth), 32, keyInfo);
            var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
            var cek = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, "Content-Encoding: aes128gcm\0"u8.ToArray());
            var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, "Content-Encoding: nonce\0"u8.ToArray());
            var plain = new byte[cipher.Length - 16];
            using var aes = new AesGcm(cek, 16);
            aes.Decrypt(nonce, cipher[..^16], cipher[^16..], plain);
            // The last record ends with 0x02, then any padding of zeros.
            var end = Array.LastIndexOf(plain, (byte)0x02);
            return plain[..end];
        }

        public void Dispose() => Key.Dispose();
    }

    private static (WebPushTransport Transport, VapidKeyPair Keys) Transport(PushService service)
    {
        var keys = VapidKeys.Create();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Push:VapidPublicKey"] = keys.PublicKey,
            ["Push:VapidPrivateKey"] = keys.PrivateKey,
            ["Push:Subject"] = "https://mise.example.org",
        }).Build();
        var vapid = new VapidKeys(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), configuration, TimeProvider.System);
        return (new WebPushTransport(new HttpClient(service), vapid, NullLogger<WebPushTransport>.Instance), keys);
    }

    [Fact]
    public async Task A_push_is_encrypted_to_the_browser_and_signed_with_Mises_key()
    {
        var service = new PushService(HttpStatusCode.Created);
        var (transport, keys) = Transport(service);
        using var browser = new Browser();
        var payload = new PushPayload("Time to start Lasagne", "Out of the fridge. Eat at 6:30 pm.", "/cook", "start-1");

        var outcome = await transport.SendAsync(browser.Subscription("https://fcm.googleapis.com/fcm/send/abc"), payload, TimeSpan.FromMinutes(10), urgent: true, Ct);

        Assert.Equal(PushOutcome.Delivered, outcome);
        var request = service.Request!;
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://fcm.googleapis.com/fcm/send/abc", request.RequestUri!.ToString());
        Assert.Equal("aes128gcm", Assert.Single(request.Content!.Headers.ContentEncoding));
        Assert.Equal("600", Assert.Single(request.Headers.GetValues("TTL")));
        Assert.Equal("high", Assert.Single(request.Headers.GetValues("Urgency")));
        Assert.Equal("start-1", Assert.Single(request.Headers.GetValues("Topic")));

        // What the browser reads: the payload as JSON, small.
        var json = JsonDocument.Parse(browser.Decrypt(service.Body)).RootElement;
        Assert.Equal("Time to start Lasagne", json.GetProperty("title").GetString());
        Assert.Equal("Out of the fridge. Eat at 6:30 pm.", json.GetProperty("body").GetString());
        Assert.Equal("/cook", json.GetProperty("url").GetString());
        Assert.Equal("start-1", json.GetProperty("tag").GetString());

        // VAPID: "vapid t=<ES256 JWT>, k=<Mise's public key>", the JWT for this push service, signed by that key.
        var auth = request.Headers.Authorization!;
        Assert.Equal("vapid", auth.Scheme);
        var parts = auth.Parameter!.Split(',', StringSplitOptions.TrimEntries).ToDictionary(p => p[..1], p => p[2..]);
        Assert.Equal(keys.PublicKey, parts["k"].TrimEnd('='));
        var jwt = parts["t"].Split('.');
        var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(jwt[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.Equal("https://mise.example.org", claims.GetProperty("sub").GetString());
        var point = Base64Url.DecodeFromChars(keys.PublicKey);
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = point[1..33], Y = point[33..65] } });
        Assert.True(verifier.VerifyData(Encoding.ASCII.GetBytes($"{jwt[0]}.{jwt[1]}"), Base64Url.DecodeFromChars(jwt[2]), HashAlgorithmName.SHA256));
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, PushOutcome.Gone)]
    [InlineData(HttpStatusCode.NotFound, PushOutcome.Gone)]
    [InlineData(HttpStatusCode.TooManyRequests, PushOutcome.Failed)]
    [InlineData(HttpStatusCode.Forbidden, PushOutcome.Failed)]
    public async Task A_push_service_saying_the_device_is_gone_is_told_apart_from_a_failure(HttpStatusCode status, PushOutcome outcome)
    {
        var (transport, _) = Transport(new PushService(status));
        using var browser = new Browser();

        Assert.Equal(outcome, await transport.SendAsync(browser.Subscription("https://web.push.apple.com/abc"), new PushPayload("t", "b", "/", "x"), TimeSpan.FromMinutes(1), false, Ct));
    }

    [Fact]
    public void A_new_key_pair_is_a_P256_point_and_its_private_scalar()
    {
        var keys = VapidKeys.Create();
        var point = Base64Url.DecodeFromChars(keys.PublicKey);
        Assert.Equal(65, point.Length);
        Assert.Equal(0x04, point[0]);
        Assert.Equal(32, Base64Url.DecodeFromChars(keys.PrivateKey).Length);
        Assert.NotEqual(keys.PublicKey, VapidKeys.Create().PublicKey);
    }
}
