using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Mise.Server.Web;

namespace Mise.Server.Household;

/// <summary>
/// Links a browser sign-in to its person as it happens, by calling the API's ClaimMyPerson with the
/// fresh access token. A failure is logged and never blocks signing in: the API claims lazily too.
/// </summary>
internal static class ClaimOnSignIn
{
    public static async Task HandleAsync(TokenValidatedContext context)
    {
        var token = context.TokenEndpointResponse?.AccessToken;
        if (string.IsNullOrEmpty(token)) return;

        var services = context.HttpContext.RequestServices;
        try
        {
            await services.GetRequiredService<MiseApiClient>().ClaimMyPersonAsync(token, context.HttpContext.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ClaimOnSignIn))
                .LogWarning(ex, "Couldn't link the sign-in to a person; the API will try again when it needs to.");
        }
    }
}
