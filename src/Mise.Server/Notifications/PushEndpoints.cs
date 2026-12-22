using System.Buffers.Text;
using System.Net;
using Mise.Server.Recipes;

namespace Mise.Server.Notifications;

/// <summary>
/// Checks a push subscription a browser hands over. Mise sends to the endpoint, and anyone signed in can submit one, so it
/// must be https on a public host: never an address on the home network (sends also go through <see cref="SafeHttp"/>,
/// which checks the address again when it connects).
/// </summary>
public static class PushEndpoints
{
    public const int MaxLabel = 60;

    /// <summary>Why the subscription can't be kept, by field; empty when it's fine.</summary>
    public static Dictionary<string, string> Problems(string endpoint, string p256dh, string auth)
    {
        var errors = new Dictionary<string, string>();
        if (EndpointProblem(endpoint) is { } problem) errors["endpoint"] = problem;
        // The browser's key is an uncompressed P-256 point (65 bytes); its auth secret 16 bytes.
        if (Bytes(p256dh) is not { Length: 65 } key || key[0] != 0x04) errors["p256dh"] = "Give the subscription's p256dh key, as the browser gave it.";
        if (Bytes(auth) is not { Length: 16 }) errors["auth"] = "Give the subscription's auth secret, as the browser gave it.";
        return errors;
    }

    public static string? EndpointProblem(string endpoint)
    {
        if (endpoint.Length is 0 or > 2000 || !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return "Give the subscription's endpoint, as the browser gave it.";
        if (uri.Scheme != Uri.UriSchemeHttps) return "A push endpoint is https.";
        if (uri.UserInfo.Length > 0 || !uri.IsDefaultPort) return "That isn't a push service's address.";
        var host = uri.IdnHost.TrimEnd('.');
        if (IPAddress.TryParse(host.Trim('[', ']'), out var address)) return SafeHttp.IsPublic(address) ? null : "That push endpoint isn't on the internet.";
        // A name for somewhere on the home network: a bare word or a name that never leaves the network.
        if (!host.Contains('.') || host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || new[] { ".localhost", ".local", ".internal", ".lan", ".home", ".home.arpa", ".localdomain", ".invalid", ".test", ".example" }
                .Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase)))
        {
            return "That push endpoint isn't on the internet.";
        }

        return null;
    }

    /// <summary>The push service's host ("web.push.apple.com").</summary>
    public static string Service(string endpoint) => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ? uri.Host : "";

    /// <summary>A label for the device from the browser's User-Agent when none is given: "iPhone", "Android", "Mac" and so on.</summary>
    public static string LabelFor(string? userAgent, string endpoint)
    {
        var ua = userAgent ?? "";
        string? device = ua.Contains("iPhone", StringComparison.Ordinal) ? "iPhone"
            : ua.Contains("iPad", StringComparison.Ordinal) ? "iPad"
            : ua.Contains("Android", StringComparison.Ordinal) ? "Android"
            : ua.Contains("Macintosh", StringComparison.Ordinal) ? "Mac"
            : ua.Contains("Windows", StringComparison.Ordinal) ? "Windows"
            : ua.Contains("Linux", StringComparison.Ordinal) ? "Linux"
            : null;
        string? browser = ua.Contains("Edg/", StringComparison.Ordinal) ? "Edge"
            : ua.Contains("Firefox/", StringComparison.Ordinal) ? "Firefox"
            : ua.Contains("Chrome/", StringComparison.Ordinal) || ua.Contains("CriOS/", StringComparison.Ordinal) ? "Chrome"
            : ua.Contains("Safari/", StringComparison.Ordinal) ? "Safari"
            : null;
        // On an iPhone every browser is Safari underneath, and a Home Screen app has no browser to speak of.
        var label = device is "iPhone" or "iPad" ? device : device is null ? browser : browser is null ? device : $"{device} · {browser}";
        return label ?? Service(endpoint);
    }

    private static byte[]? Bytes(string text)
    {
        if (text.Length is 0 or > 200) return null;
        try
        {
            return Base64Url.DecodeFromChars(text.TrimEnd('='));
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
