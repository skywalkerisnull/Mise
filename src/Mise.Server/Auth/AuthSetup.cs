using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using ModelContextProtocol.AspNetCore.Authentication;

namespace Mise.Server.Auth;

internal static class AuthSetup
{
    public const string Smart = "smart";

    /// <summary>
    /// Browsers sign in with OIDC authorization code + PKCE into a cookie; the API takes bearer tokens only
    /// (IDN-022). One policy scheme picks between them so the API never answers with a login redirect.
    /// </summary>
    public static IServiceCollection AddMiseAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(MiseAuthOptions.Section);
        services.Configure<MiseAuthOptions>(section);
        var o = section.Get<MiseAuthOptions>() ?? new MiseAuthOptions();
        if (string.IsNullOrWhiteSpace(o.Authority))
        {
            throw new InvalidOperationException("Auth:Authority is not configured. Mise has no anonymous mode.");
        }

        services.AddTransient<IClaimsTransformation, RoleClaimsTransformation>();

        services.AddAuthentication(a =>
            {
                a.DefaultScheme = Smart;
                a.DefaultChallengeScheme = Smart;
            })
            .AddPolicyScheme(Smart, "Cookie or bearer", p => p.ForwardDefaultSelector = context =>
                IsApiRequest(context.Request) || IsBearerHubRequest(context.Request)
                    ? JwtBearerDefaults.AuthenticationScheme
                    : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, c =>
            {
                c.Cookie.Name = "mise.auth";
                c.Cookie.HttpOnly = true;
                c.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                c.Cookie.SameSite = SameSiteMode.Lax;
                c.AccessDeniedPath = "/denied";
                c.ForwardChallenge = OpenIdConnectDefaults.AuthenticationScheme;
                // The hub is no page, and htmx swaps fragments: a member without the role gets 403 there (htmx shows
                // its error toast), not the denied page.
                var deny = c.Events.OnRedirectToAccessDenied;
                c.Events.OnRedirectToAccessDenied = context =>
                {
                    if (!IsHubRequest(context.Request) && !context.Request.Headers.ContainsKey("HX-Request")) return deny(context);
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, oidc =>
            {
                oidc.Authority = o.Authority;
                oidc.ClientId = o.ClientId;
                oidc.ClientSecret = string.IsNullOrEmpty(o.ClientSecret) ? null : o.ClientSecret;
                oidc.RequireHttpsMetadata = o.RequireHttpsMetadata;
                oidc.ResponseType = OpenIdConnectResponseType.Code;
                oidc.UsePkce = true;
                // Query, not form_post: the callback must not depend on JavaScript to auto-submit.
                oidc.ResponseMode = OpenIdConnectResponseMode.Query;
                oidc.SaveTokens = true;
                oidc.UseTokenLifetime = true;
                oidc.MapInboundClaims = false;
                oidc.GetClaimsFromUserInfoEndpoint = false;
                oidc.Scope.Clear();
                oidc.Scope.Add("openid");
                oidc.Scope.Add("profile");
                foreach (var scope in o.Scopes.Where(s => !string.IsNullOrWhiteSpace(s)))
                {
                    oidc.Scope.Add(scope.Trim());
                }
                oidc.TokenValidationParameters.NameClaimType = "name";
                oidc.TokenValidationParameters.RoleClaimType = MiseRoles.ClaimType;
                oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                oidc.SignedOutRedirectUri = "/";
                // Link the sign-in to its person in the household as it arrives (by first name, else a new person).
                oidc.Events.OnTokenValidated = context =>
                {
                    // No role means every page is refused: say which values came, never the token or who it was (IDN-051).
                    var values = context.Principal!.FindAll(o.RoleClaimType).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
                    if (!o.RoleMap.Values.Any(granting => granting.Any(values.Contains)))
                    {
                        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(AuthSetup))
                            .LogWarning("A sign-in has no household role: its {RoleClaimType} claim held [{Values}], and Auth:RoleMap grants a role for none of them.",
                                o.RoleClaimType, string.Join(", ", values));
                    }

                    return Household.ClaimOnSignIn.HandleAsync(context);
                };
                if (!string.IsNullOrWhiteSpace(o.ClientCertificatePath))
                {
                    // A certificate, not a secret, proves who Mise is at the code exchange.
                    var certificate = ClientAssertion.Load(o.ClientCertificatePath, o.ClientCertificatePassword);
                    oidc.ClientSecret = null;
                    oidc.Events.OnAuthorizationCodeReceived = async context =>
                    {
                        if (context.TokenEndpointRequest is not { } request) return;
                        var endpoint = request.TokenEndpoint is { Length: > 0 } e ? e
                            : context.Options.Configuration?.TokenEndpoint
                            ?? (await context.Options.ConfigurationManager!.GetConfigurationAsync(context.HttpContext.RequestAborted)).TokenEndpoint;
                        var clock = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();
                        request.ClientSecret = null;
                        request.ClientAssertionType = ClientAssertion.Type;
                        request.ClientAssertion = ClientAssertion.Create(certificate, context.Options.ClientId!, endpoint, clock.GetUtcNow());
                    };
                }
                // The hub is no page: signed out, it answers 401 rather than sending a script to sign in.
                oidc.Events.OnRedirectToIdentityProvider = context =>
                {
                    if (IsHubRequest(context.Request))
                    {
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.HandleResponse();
                    }

                    return Task.CompletedTask;
                };
            })
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, jwt =>
            {
                jwt.Authority = o.Authority;
                jwt.Audience = o.Audience;
                jwt.RequireHttpsMetadata = o.RequireHttpsMetadata;
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters.ValidateIssuer = true;
                jwt.TokenValidationParameters.ValidateAudience = true;
                jwt.TokenValidationParameters.ValidateLifetime = true;
                jwt.TokenValidationParameters.ClockSkew = TimeSpan.FromMinutes(1);
                jwt.TokenValidationParameters.NameClaimType = "name";
                jwt.TokenValidationParameters.RoleClaimType = MiseRoles.ClaimType;
                // An MCP client learns where to sign in from its 401 (RFC 9728).
                jwt.Events = new JwtBearerEvents
                {
                    OnChallenge = async context =>
                    {
                        if (!IsMcpRequest(context.Request)) return;
                        context.HandleResponse();
                        await context.HttpContext.ChallengeAsync(McpAuthenticationDefaults.AuthenticationScheme);
                    },
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(MisePolicies.Member, p => p.RequireAuthenticatedUser().RequireClaim(MiseRoles.ClaimType, MiseRoles.Parent, MiseRoles.Child))
            .AddPolicy(MisePolicies.Parent, p => p.RequireAuthenticatedUser().RequireClaim(MiseRoles.ClaimType, MiseRoles.Parent))
            // Deny by default (IDN-032): anything not explicitly public needs a household role.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim(MiseRoles.ClaimType, MiseRoles.Parent, MiseRoles.Child).Build());

        return services;
    }

    /// <summary>The notify-only SignalR hubs (ADR-0004): pages connect with their cookie, other clients with a bearer.</summary>
    public static bool IsHubRequest(HttpRequest request) => request.Path.StartsWithSegments("/hubs");

    /// <summary>A hub request that sent a bearer token: the JWT handler checks it, never the cookie.</summary>
    private static bool IsBearerHubRequest(HttpRequest request) =>
        IsHubRequest(request)
        && request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    /// <summary>The MCP server (ADR-0008): bearer tokens only, like the API it calls.</summary>
    public static bool IsMcpRequest(HttpRequest request) => request.Path.StartsWithSegments(Mcp.McpSetup.Path);

    /// <summary>The transcoded REST surface, native gRPC and MCP: bearer tokens, never a cookie or a redirect.</summary>
    public static bool IsApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/v1")
        || IsMcpRequest(request)
        || (request.Path.Value?.StartsWith("/mise.", StringComparison.Ordinal) ?? false)
        || (request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) ?? false);
}
