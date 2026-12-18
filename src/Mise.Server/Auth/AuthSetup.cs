using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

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
                IsApiRequest(context.Request) ? JwtBearerDefaults.AuthenticationScheme : CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, c =>
            {
                c.Cookie.Name = "mise.auth";
                c.Cookie.HttpOnly = true;
                c.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                c.Cookie.SameSite = SameSiteMode.Lax;
                c.AccessDeniedPath = "/denied";
                c.ForwardChallenge = OpenIdConnectDefaults.AuthenticationScheme;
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
                oidc.TokenValidationParameters.NameClaimType = "name";
                oidc.TokenValidationParameters.RoleClaimType = MiseRoles.ClaimType;
                oidc.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                oidc.SignedOutRedirectUri = "/";
                // Link the sign-in to its person in the household as it arrives (by first name, else a new person).
                oidc.Events.OnTokenValidated = Household.ClaimOnSignIn.HandleAsync;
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
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(MisePolicies.Member, p => p.RequireAuthenticatedUser().RequireClaim(MiseRoles.ClaimType, MiseRoles.Parent, MiseRoles.Child))
            .AddPolicy(MisePolicies.Parent, p => p.RequireAuthenticatedUser().RequireClaim(MiseRoles.ClaimType, MiseRoles.Parent))
            // Deny by default (IDN-032): anything not explicitly public needs a household role.
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().RequireClaim(MiseRoles.ClaimType, MiseRoles.Parent, MiseRoles.Child).Build());

        return services;
    }

    /// <summary>The transcoded REST surface and native gRPC: bearer tokens, never a cookie or a redirect.</summary>
    public static bool IsApiRequest(HttpRequest request) =>
        request.Path.StartsWithSegments("/v1")
        || (request.Path.Value?.StartsWith("/mise.", StringComparison.Ordinal) ?? false)
        || (request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) ?? false);
}
