using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Mise.Server.Auth;
using Mise.Server.Mcp;
using ModelContextProtocol.AspNetCore.Authentication;

namespace Mise.UnitTests;

/// <summary>What signing in with Entra ID needs (docs/entra-id.md), all of it configuration, none of it changing the defaults.</summary>
public class EntraAuthOptionsTests
{
    private static ServiceProvider Services(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:Authority"] = "https://login.example.com/tenant/v2.0" })
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMiseAuth(configuration);
        services.AddMiseMcp();
        return services.BuildServiceProvider();
    }

    private static OpenIdConnectOptions Oidc(ServiceProvider sp) =>
        sp.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(OpenIdConnectDefaults.AuthenticationScheme);

    [Fact]
    public void Sign_in_asks_for_openid_and_profile_only_by_default()
    {
        using var sp = Services([]);

        Assert.Equal(["openid", "profile"], Oidc(sp).Scope);
        Assert.Null(Oidc(sp).ClientSecret);
    }

    [Fact]
    public void Configured_scopes_are_asked_for_at_sign_in_and_advertised_to_mcp_clients()
    {
        using var sp = Services(new() { ["Auth:Scopes:0"] = "api://5f1c-mise/access_as_user", ["Auth:Scopes:1"] = " " });

        Assert.Equal(["openid", "profile", "api://5f1c-mise/access_as_user"], Oidc(sp).Scope);
        var mcp = sp.GetRequiredService<IOptionsMonitor<McpAuthenticationOptions>>().Get(McpAuthenticationDefaults.AuthenticationScheme);
        Assert.Contains("api://5f1c-mise/access_as_user", mcp.ResourceMetadata!.ScopesSupported);
    }

    [Fact]
    public void A_certificate_replaces_the_client_secret()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mise-{Guid.NewGuid():N}.pfx");
        using var cert = Certificate();
        File.WriteAllBytes(path, cert.Export(X509ContentType.Pfx, "pw"));
        try
        {
            using var sp = Services(new()
            {
                ["Auth:ClientSecret"] = "not-used",
                ["Auth:ClientCertificatePath"] = path,
                ["Auth:ClientCertificatePassword"] = "pw",
            });

            Assert.Null(Oidc(sp).ClientSecret);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_client_assertion_is_a_short_lived_ps256_jwt_naming_the_client_and_the_token_endpoint()
    {
        using var cert = Certificate();
        var now = DateTimeOffset.UtcNow;
        const string endpoint = "https://login.example.com/tenant/oauth2/v2.0/token";

        var assertion = ClientAssertion.Create(cert, "5f1c-mise", endpoint, now);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(assertion, new TokenValidationParameters
        {
            ValidIssuer = "5f1c-mise",
            ValidAudience = endpoint,
            IssuerSigningKey = new X509SecurityKey(cert),
        });
        Assert.True(result.IsValid, result.Exception?.Message);
        var jwt = (JsonWebToken)result.SecurityToken;
        Assert.Equal("PS256", jwt.Alg);
        Assert.Equal("5f1c-mise", jwt.Subject);
        Assert.False(string.IsNullOrEmpty(jwt.Id));
        Assert.Equal(Base64UrlEncoder.Encode(cert.GetCertHash(HashAlgorithmName.SHA256)), jwt.GetHeaderValue<string>("x5t#S256"));
        Assert.InRange(jwt.ValidTo, now.UtcDateTime.AddMinutes(4), now.UtcDateTime.AddMinutes(6));
    }

    [Fact]
    public void A_certificate_without_its_private_key_is_refused()
    {
        using var cert = Certificate();
        using var publicOnly = X509CertificateLoader.LoadCertificate(cert.Export(X509ContentType.Cert));

        Assert.Throws<InvalidOperationException>(() => ClientAssertion.Create(publicOnly, "c", "https://e/token", DateTimeOffset.UtcNow));
    }

    private static X509Certificate2 Certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=mise-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
