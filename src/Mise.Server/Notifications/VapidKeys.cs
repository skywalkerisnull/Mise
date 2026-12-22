using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Mise.Server.Data;

namespace Mise.Server.Notifications;

/// <summary>A VAPID key pair (RFC 8292): an uncompressed P-256 public key and its private scalar, both base64url.</summary>
public sealed record VapidKeyPair(string PublicKey, string PrivateKey, string Subject);

/// <summary>
/// The key Mise signs pushes with. Configured (<c>Push:VapidPublicKey</c>, <c>Push:VapidPrivateKey</c>), or else made on
/// first use and kept in the database, so there's no secret to deploy and every instance signs with the same one. Changing
/// it means every device has to subscribe again, so it's never replaced once made.
/// </summary>
public sealed class VapidKeys(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private VapidKeyPair? keys;

    /// <summary>
    /// Who's sending, for push services to get in touch about: <c>Push:Subject</c> (a mailto: or the site's https address),
    /// else Mise's own placeholder. Never someone's own email unless it's configured.
    /// </summary>
    public string Subject => configuration["Push:Subject"] is { Length: > 0 } s ? s : "https://mise.invalid";

    public async Task<VapidKeyPair> GetAsync(CancellationToken ct)
    {
        if (keys is not null) return keys;
        await gate.WaitAsync(ct);
        try
        {
            return keys ??= await LoadAsync(ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<VapidKeyPair> LoadAsync(CancellationToken ct)
    {
        if (configuration["Push:VapidPublicKey"] is { Length: > 0 } pub && configuration["Push:VapidPrivateKey"] is { Length: > 0 } priv)
        {
            return new VapidKeyPair(pub, priv, Subject);
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MiseDbContext>();
        var made = Create();
        // Two instances starting together both try: the first one in wins, and both read it back.
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO vapid_keys (id, public_key, private_key, created_at) VALUES (1, {made.PublicKey}, {made.PrivateKey}, {clock.GetUtcNow()}) ON CONFLICT (id) DO NOTHING", ct);
        var stored = await db.VapidKeys.AsNoTracking().SingleAsync(k => k.Id == 1, ct);
        return new VapidKeyPair(stored.PublicKey, stored.PrivateKey, Subject);
    }

    /// <summary>A new P-256 key pair in the form browsers and push services take.</summary>
    public static VapidKeyPair Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(includePrivateParameters: true);
        var point = new byte[65];
        point[0] = 0x04;
        p.Q.X!.CopyTo(point, 1);
        p.Q.Y!.CopyTo(point, 33);
        return new VapidKeyPair(Base64Url.EncodeToString(point), Base64Url.EncodeToString(p.D!), "");
    }
}
