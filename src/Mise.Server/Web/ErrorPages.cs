using Microsoft.AspNetCore.Diagnostics;
using Mise.Server.Auth;

namespace Mise.Server.Web;

/// <summary>
/// Failures and missing pages render a page in the app shell (<c>Pages/Error.razor</c>: m-error, and d-notfound for 404)
/// with nothing of the failure in it. A plain form post that fails gets the page too. The API (<c>/v1</c>, gRPC), the hub,
/// health checks and htmx requests keep their own bare error responses: htmx shows its toast (<c>js/errors.js</c>).
/// </summary>
public static class ErrorPages
{
    /// <summary>Where "Try again" goes, worked out from the request that failed (see <see cref="TryAgainUrl"/>).</summary>
    public const string TryAgainKey = "mise.error.try-again";

    /// <summary>The exception handler and status-code pages, re-executing <c>/error</c> and <c>/error/{status}</c>.</summary>
    public static WebApplication UseMiseErrorPages(this WebApplication app)
    {
        app.UseExceptionHandler("/error", createScopeForErrors: true);
        app.UseStatusCodePagesWithReExecute("/error/{0}", createScopeForStatusCodePages: true);
        app.Use(async (context, next) =>
        {
            var failed = context.Features.Get<IExceptionHandlerPathFeature>();
            var status = context.Features.Get<IStatusCodeReExecuteFeature>();
            if (failed is not null || status is not null)
            {
                // Re-executed: whatever failed (a form post too), the error page renders as a page.
                context.Items[TryAgainKey] = TryAgainUrl(
                    context.Request.Method,
                    failed is not null ? failed.Path + context.Request.QueryString : status!.OriginalPath + status.OriginalQueryString,
                    context.Request.Headers.Referer.ToString(),
                    context.Request.Host);
                context.Request.Method = HttpMethods.Get;
            }
            else if (KeepsItsOwnErrors(context.Request) && context.Features.Get<IStatusCodePagesFeature>() is { } pages)
            {
                pages.Enabled = false;
            }

            await next(context);
        });
        return app;
    }

    /// <summary>The API, the hub, health checks and htmx requests: no page rendered into their error responses.</summary>
    public static bool KeepsItsOwnErrors(HttpRequest request) =>
        AuthSetup.IsApiRequest(request)
        || AuthSetup.IsHubRequest(request)
        || request.Path.StartsWithSegments("/health")
        || request.Headers.ContainsKey("HX-Request");

    /// <summary>
    /// A failed GET is tried again by loading it again. A post can't be repeated by a link, so it goes back to the page it
    /// came from (a same-site referrer), else the plan.
    /// </summary>
    public static string TryAgainUrl(string method, string failedUrl, string? referrer, HostString host)
    {
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)) return Theme.SafeReturnUrl(failedUrl);
        if (Uri.TryCreate(referrer, UriKind.Absolute, out var from) && string.Equals(from.Authority, host.Value, StringComparison.OrdinalIgnoreCase))
        {
            return Theme.SafeReturnUrl(from.PathAndQuery);
        }

        return Theme.SafeReturnUrl(null);
    }
}
