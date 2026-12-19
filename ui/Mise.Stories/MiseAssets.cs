using System.Reflection;

namespace Mise.Stories;

/// <summary>
/// Serves the app's real stylesheet and font, embedded in this assembly from <c>src/Mise.Server/wwwroot</c>, at
/// <c>/mise-assets/css/mise.css</c> and <c>/mise-assets/fonts/rubik-latin-wght-normal.woff2</c>. The CSS's
/// <c>../fonts/</c> URL resolves to the second. Two literal routes and nothing else: they win over BlazingStory's
/// catch-all route, and nothing on disk is reachable through them.
/// </summary>
public static class MiseAssets
{
    public const string StylesheetPath = "/mise-assets/css/mise.css";
    public const string FontPath = "/mise-assets/fonts/rubik-latin-wght-normal.woff2";

    public static void Map(IEndpointRouteBuilder app)
    {
        MapResource(app, StylesheetPath, "mise.css", "text/css; charset=utf-8");
        MapResource(app, FontPath, "rubik-latin-wght-normal.woff2", "font/woff2");
    }

    private static void MapResource(IEndpointRouteBuilder app, string path, string resource, string contentType)
    {
        var bytes = Read(resource);
        app.MapGet(path, () => Results.Bytes(bytes, contentType));
    }

    private static byte[] Read(string resource)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded resource {resource} is missing from Mise.Stories.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
