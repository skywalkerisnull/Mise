using System.Security.Claims;
using Microsoft.Extensions.Options;
using Mise.Server.Auth;

namespace Mise.UnitTests;

public class RoleClaimsTransformationTests
{
    private static ClaimsPrincipal User(params (string Type, string Value)[] claims) =>
        new(new ClaimsIdentity(claims.Select(c => new Claim(c.Type, c.Value)), "test"));

    private static RoleClaimsTransformation Transform(MiseAuthOptions? options = null) =>
        new(new StaticOptions(options ?? new MiseAuthOptions()));

    [Fact]
    public async Task Maps_configured_claim_values_to_mise_roles()
    {
        var principal = await Transform().TransformAsync(User(("roles", "parent")));

        Assert.Equal(["parent"], principal.FindAll(MiseRoles.ClaimType).Select(c => c.Value));
    }

    [Fact]
    public async Task Unmapped_claims_grant_nothing()
    {
        var principal = await Transform().TransformAsync(User(("roles", "admin"), ("groups", "parent")));

        Assert.Empty(principal.FindAll(MiseRoles.ClaimType));
    }

    [Fact]
    public async Task The_mapping_is_configuration_not_code()
    {
        var options = new MiseAuthOptions
        {
            RoleClaimType = "groups",
            RoleMap = new() { [MiseRoles.Parent] = ["0b9c-entra-group"], [MiseRoles.Child] = ["kids"] },
        };

        var principal = await Transform(options).TransformAsync(User(("groups", "kids")));

        Assert.Equal(["child"], principal.FindAll(MiseRoles.ClaimType).Select(c => c.Value));
    }

    [Fact]
    public async Task Is_idempotent()
    {
        var t = Transform();
        var principal = await t.TransformAsync(await t.TransformAsync(User(("roles", "parent"))));

        Assert.Single(principal.FindAll(MiseRoles.ClaimType));
    }

    private sealed class StaticOptions(MiseAuthOptions value) : IOptionsMonitor<MiseAuthOptions>
    {
        public MiseAuthOptions CurrentValue => value;
        public MiseAuthOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<MiseAuthOptions, string?> listener) => null;
    }
}
