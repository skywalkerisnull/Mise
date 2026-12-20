using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;

namespace Mise.Server.Infrastructure;

/// <summary>
/// Addresses for our scripts and stylesheet that carry a hash of what's in them, so a browser can keep a file for good and show the
/// next page without asking about it. Changed content is another address, so nothing stale can be used. The plain addresses
/// still work and are asked about each time.
/// </summary>
public sealed class AssetVersions(IWebHostEnvironment environment)
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Modified, long Length, string Hash)> hashes = new(StringComparer.Ordinal);

    /// <summary>"css/mise.css" becomes "css/mise.css?v=3f2a…".</summary>
    public string Url(string path) => HashOf("/" + path) is { } hash ? $"{path}?v={hash}" : path;

    /// <summary>How long a browser may keep a file: for good when it was asked for by what's in it. Fonts are never edited: a new one gets a new name.</summary>
    public string CacheControl(HttpRequest request) =>
        request.Path.StartsWithSegments("/fonts") || (request.Query["v"] is [{ Length: > 0 } asked] && asked == HashOf(request.Path.Value!))
            ? "public, max-age=31536000, immutable"
            : "no-cache";

    private string? HashOf(string path)
    {
        var file = environment.WebRootFileProvider.GetFileInfo(path);
        if (!file.Exists) return null;
        if (hashes.TryGetValue(path, out var known) && known.Modified == file.LastModified && known.Length == file.Length) return known.Hash;
        var hash = Hash(file);
        hashes[path] = (file.LastModified, file.Length, hash);
        return hash;
    }

    private static string Hash(IFileInfo file)
    {
        using var stream = file.CreateReadStream();
        return Convert.ToHexStringLower(SHA256.HashData(stream))[..12];
    }
}
