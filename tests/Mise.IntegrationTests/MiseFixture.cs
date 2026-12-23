using System.Net.Http.Headers;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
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

    /// <summary>Every push the server sent, instead of a push service.</summary>
    public RecordingPushTransport Pushes => Factory.Pushes;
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

    /// <summary>
    /// A browser-like client signed in to the pages (cookie session) as <paramref name="username"/>, through the real
    /// code + PKCE sign-in against the mock provider. A username starting "child-" signs in as a child.
    /// </summary>
    public async Task<HttpClient> PageClientAsync(string username)
    {
        // https, so the Secure session and correlation cookies are kept and sent back.
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        var challenge = await client.GetAsync("/plan");
        var authorize = challenge.Headers.Location ?? throw new InvalidOperationException($"No sign-in redirect: {(int)challenge.StatusCode}");
        using var provider = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var login = await provider.PostAsync(authorize, new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = username }));
        var callback = login.Headers.Location ?? throw new InvalidOperationException($"The provider didn't sign in: {(int)login.StatusCode}");
        var signedIn = await client.GetAsync(callback.PathAndQuery);
        if (signedIn.Headers.Location is null) throw new InvalidOperationException($"The callback didn't sign in: {(int)signedIn.StatusCode}");
        return client;
    }

    /// <summary>A bearer token whose role is chosen by scope (parent or child), for clients that aren't an HttpClient.</summary>
    public Task<string> TokenForAsync(string role) => TokenAsync(role);

    /// <summary>An API client against a host with the Coles integration switched on (the "Coles" feature flag).</summary>
    public async Task<HttpClient> ColesEnabledApiClientAsync(string role)
    {
        var client = Factory.WithWebHostBuilder(b => b.UseSetting("Coles:Enabled", "true").UseSetting("Coles:PartnerHost", "partner").UseSetting("Coles:SearchPartner", "partner")
            // Never the real search from a test.
            .ConfigureTestServices(s => s.AddSingleton<Mise.Server.Coles.IProductSearch, CannedProductSearch>()))
            .CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync(role));
        return client;
    }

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
        {
            // The web front end reaches the API over HTTP; in-process, that's the test server.
            services.AddHttpClient<MiseApiClient>(c => c.BaseAddress = new Uri("http://localhost/"))
                .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler());
            services.AddSingleton<IStartupFilter, FailingRouteFilter>();
            // Never a real push service from a test: pushes are recorded (NotificationApiTests reads them).
            services.AddSingleton<Mise.Server.Notifications.IPushTransport>(Pushes);
        });
    }

    /// <summary>Every push the server sent, instead of a push service.</summary>
    public RecordingPushTransport Pushes { get; } = new();

    /// <summary>The message of the failure <see cref="FailingRouteFilter"/> throws: it must never reach the page.</summary>
    public const string FailureSecret = "kaboom-internal-detail";

    /// <summary>
    /// Adds <c>/_test/fail</c>, which throws, to the end of the pipeline (after the app's endpoints, so it only runs for
    /// a request no endpoint takes): the stand-in for any page or form post that fails.
    /// </summary>
    private sealed class FailingRouteFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Use((HttpContext context, RequestDelegate rest) =>
                context.Request.Path == "/_test/fail" ? throw new InvalidOperationException(FailureSecret) : rest(context));
        };
    }
}

[CollectionDefinition(Name)]
public sealed class MiseCollection : ICollectionFixture<MiseFixture>
{
    public const string Name = "mise";
}

/// <summary>Knows cocoa powder; "down" isn't answering.</summary>
public sealed class CannedProductSearch : Mise.Server.Coles.IProductSearch
{
    public Task<IReadOnlyList<Mise.Server.Coles.FoundProduct>> SearchAsync(string words, CancellationToken ct) => words switch
    {
        "down" => throw new HttpRequestException("down"),
        "cocoa powder" => Task.FromResult<IReadOnlyList<Mise.Server.Coles.FoundProduct>>([
            new("99", "Coles", "Cocoa Powder Cake Mix", "Cake mix", 400, "g", 300),
            new("1838060", "Coles", "Cocoa Powder", "Cocoa powder", 0.25m, "kg", 500)]),
        _ => Task.FromResult<IReadOnlyList<Mise.Server.Coles.FoundProduct>>([]),
    };
}
