using System.Net.Http.Headers;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Mise.Server.Web;
using Testcontainers.PostgreSql;

namespace Mise.IntegrationTests;

/// <summary>
/// Real infrastructure (ARCH-061): PostgreSQL and the mock OIDC provider in containers, the real
/// server in-process. Tokens come from the provider, validated by the real JWT handler.
/// </summary>
public sealed class MiseFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private readonly IContainer oidc = new ContainerBuilder("ghcr.io/navikt/mock-oauth2-server:8.1.0")
        .WithPortBinding(8080, true)
        .WithResourceMapping(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "mock-oidc.json")), FilePath.Of("/config/mock-oidc.json"))
        .WithEnvironment("JSON_CONFIG_PATH", "/config/mock-oidc.json")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPath("/isalive").ForPort(8080)))
        .Build();

    private readonly Dictionary<string, string> tokens = [];
    public MiseFactory Factory { get; private set; } = null!;
    public string Issuer => $"http://{oidc.Hostname}:{oidc.GetMappedPublicPort(8080)}/mise";

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(postgres.StartAsync(), oidc.StartAsync());
        Factory = new MiseFactory(postgres.GetConnectionString(), Issuer);
        _ = Factory.Server; // boot now: migrations run at startup
    }

    public async ValueTask DisposeAsync()
    {
        if (Factory is not null) await Factory.DisposeAsync();
        await postgres.DisposeAsync();
        await oidc.DisposeAsync();
    }

    /// <summary>An API client carrying a token whose role is chosen by scope: parent, child or nobody.</summary>
    public async Task<HttpClient> ApiClientAsync(string? role)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        if (role is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(role));
        }

        return client;
    }

    /// <summary>
    /// An API client signed in as a sign-in of its own: the token's <c>sub</c> and <c>name</c> are
    /// <paramref name="subject"/>, its role "parent" or "child".
    /// </summary>
    public async Task<HttpClient> ApiClientAsync(string role, string subject)
    {
        var scope = role switch
        {
            "parent" => "person",
            "child" => "kidperson",
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "A sign-in is a parent or a child."),
        };
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(scope, subject));
        return client;
    }

    /// <summary>A bearer token whose role is chosen by scope (parent or child), for clients that aren't an HttpClient.</summary>
    public Task<string> TokenForAsync(string role) => TokenAsync(role);

    // The mock provider maps the scope to roles; for the person scopes, sub and name come from the client id.
    private async Task<string> TokenAsync(string scope, string clientId = "mise-tests")
    {
        var cacheKey = $"{scope}|{clientId}";
        if (tokens.TryGetValue(cacheKey, out var cached)) return cached;
        using var http = new HttpClient();
        var response = await http.PostAsync($"{Issuer}/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = clientId,
            ["client_secret"] = "unused",
            ["scope"] = $"openid {scope}",
        }));
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return tokens[cacheKey] = json.RootElement.GetProperty("access_token").GetString()!;
    }
}

public sealed class MiseFactory(string connectionString, string issuer) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:mise", connectionString);
        builder.UseSetting("Auth:Authority", issuer);
        builder.UseSetting("Auth:RequireHttpsMetadata", "false");
        builder.ConfigureTestServices(services =>
            // The web front end reaches the API over HTTP; in-process, that's the test server.
            services.AddHttpClient<MiseApiClient>(c => c.BaseAddress = new Uri("http://localhost/"))
                .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler()));
    }
}

[CollectionDefinition(Name)]
public sealed class MiseCollection : ICollectionFixture<MiseFixture>
{
    public const string Name = "mise";
}
