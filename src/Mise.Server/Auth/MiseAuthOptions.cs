namespace Mise.Server.Auth;

/// <summary>
/// OIDC settings (section "Auth"). The provider is configuration (IDN-003): the first cut points at
/// a mock OIDC server; Entra ID later is a change of these values, not of code.
/// </summary>
public sealed class MiseAuthOptions
{
    public const string Section = "Auth";

    /// <summary>The OIDC issuer, e.g. https://mise-auth.skywalker.net.au/mise.</summary>
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "mise-web";
    public string ClientSecret { get; set; } = "";
    /// <summary>
    /// A PKCS#12 (.pfx) certificate with its private key, used instead of <see cref="ClientSecret"/> to prove who Mise is
    /// at the code exchange (a signed client assertion). Entra ID's preferred credential. Empty: none.
    /// </summary>
    public string ClientCertificatePath { get; set; } = "";
    public string ClientCertificatePassword { get; set; } = "";
    /// <summary>
    /// Scopes asked for at sign-in beyond openid and profile. Entra ID needs Mise's own API scope here
    /// (<c>api://{client-id}/access_as_user</c>) so the access token the pages forward to <c>/v1</c> is for Mise, not Graph.
    /// </summary>
    public string[] Scopes { get; set; } = [];
    /// <summary>The audience API bearer tokens must carry.</summary>
    public string Audience { get; set; } = "mise-api";
    public bool RequireHttpsMetadata { get; set; } = true;
    /// <summary>The token claim whose values are mapped to Mise roles (IDN-030).</summary>
    public string RoleClaimType { get; set; } = "roles";
    /// <summary>Mise role → the claim values that grant it. App-owned vocabulary: parent, child.</summary>
    public Dictionary<string, string[]> RoleMap { get; set; } = new()
    {
        [MiseRoles.Parent] = ["parent"],
        [MiseRoles.Child] = ["child"],
    };
}

public static class MiseRoles
{
    public const string Parent = "parent";
    public const string Child = "child";
    /// <summary>The claim type Mise's own role vocabulary is carried in, distinct from any provider claim.</summary>
    public const string ClaimType = "mise_role";
}

public static class MisePolicies
{
    /// <summary>Any household member: parent or child. The fallback for everything not marked public.</summary>
    public const string Member = "member";
    /// <summary>Changing recipes, the plan, or pushing to Coles.</summary>
    public const string Parent = "parent";
}
