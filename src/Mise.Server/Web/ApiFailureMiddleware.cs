using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace Mise.Server.Web;

/// <summary>
/// When the API rejects the session's token (expired, revoked), drop the cookie and start a fresh sign-in;
/// when it forbids the call, show the denied page. Pages never render a raw 401/403.
/// </summary>
internal sealed class ApiFailureMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (ApiUnauthorizedException) when (!context.Response.HasStarted)
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await context.ChallengeAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties { RedirectUri = context.Request.Path + context.Request.QueryString });
        }
        catch (ApiForbiddenException) when (!context.Response.HasStarted)
        {
            context.Response.Redirect("/denied");
        }
    }
}
