using System.Diagnostics;
using System.Globalization;

namespace Mise.Server.Infrastructure;

/// <summary>
/// How long a page takes, end to end. Every answer says how long the server spent on it (<c>Server-Timing: app</c>), and
/// js/pwa.js reports each page's own timings to <c>/timing</c>, which logs them: from the tap, through the network and the
/// server, to the first paint. Only times and the address are sent, nothing on the page.
/// </summary>
public static partial class PageTiming
{
    public sealed record Report(string? Path, double Tap, double Worker, double Fetch, double Ttfb, double Server, double End, double Interactive, double Paint, string? Files = null);

    public static void UsePageTiming(this WebApplication app) => app.Use((context, next) =>
    {
        var started = Stopwatch.GetTimestamp();
        context.Response.OnStarting(() =>
        {
            var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            context.Response.Headers["Server-Timing"] = "app;dur=" + ms.ToString("0.0", CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        });
        return next(context);
    });

    public static void MapPageTiming(this WebApplication app) =>
        app.MapPost("/timing", (Report report, ILoggerFactory logs) =>
        {
            var path = report.Path is { Length: > 0 and <= 200 } p && p.StartsWith('/') ? p : "?";
            Logged(logs.CreateLogger("Mise.PageTiming"), path, report.Tap, report.Worker, report.Fetch, report.Ttfb, report.Server, report.End, report.Interactive, report.Paint, report.Files is { Length: <= 600 } f ? f : "");
            return Results.NoContent();
        }).RequireAuthorization(Auth.MisePolicies.Member);

    [LoggerMessage(Level = LogLevel.Information, Message = "Page {Path}: tap to paint {Tap:0} ms; worker {Worker:0}, fetch {Fetch:0}, first byte {Ttfb:0} (server {Server:0}), received {End:0}, interactive {Interactive:0}, painted {Paint:0}; files {Files}")]
    private static partial void Logged(ILogger logger, string path, double tap, double worker, double fetch, double ttfb, double server, double end, double interactive, double paint, string files);
}
