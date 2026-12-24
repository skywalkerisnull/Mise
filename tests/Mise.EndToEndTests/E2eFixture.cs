using System.Net;
using System.Net.Sockets;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Testcontainers.PostgreSql;

namespace Mise.EndToEndTests;

/// <summary>
/// The whole system as a browser sees it: Postgres and the mock OIDC provider in containers, the real
/// server on Kestrel, and Chromium driving it through the provider's login page.
/// </summary>
public class E2eFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    private readonly IContainer oidc = new ContainerBuilder("ghcr.io/navikt/mock-oauth2-server:8.1.0")
        .WithPortBinding(8080, true)
        .WithResourceMapping(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "mock-oidc.json")), FilePath.Of("/config/mock-oidc.json"))
        .WithEnvironment("JSON_CONFIG_PATH", "/config/mock-oidc.json")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPath("/isalive").ForPort(8080)))
        .Build();

    // The browser runs in the Playwright image (its system libraries included) on the host network,
    // so "localhost" means the same thing to it as to the server and the OIDC container's mapped port.
    private static readonly int BrowserPort = FreePort();

    private readonly IContainer browserServer = new ContainerBuilder("mcr.microsoft.com/playwright:v1.66.0-noble")
        .WithCreateParameterModifier(p => p.HostConfig!.NetworkMode = "host")
        .WithCommand("/bin/sh", "-c", $"npx -y playwright@1.66.0 run-server --port {BrowserPort} --host 127.0.0.1")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Listening on"))
        .Build();

    private WebApplicationFactory<Program>? factory;
    private IPlaywright? playwright;
    public IBrowser Browser { get; private set; } = null!;
    /// <summary>Every push the server sent, instead of a push service.</summary>
    public RecordingPushTransport Pushes { get; } = new();
    public string BaseUrl { get; private set; } = "";
    private string issuer = "";

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(postgres.StartAsync(), oidc.StartAsync(), browserServer.StartAsync());
        var port = FreePort();
        BaseUrl = $"http://localhost:{port}";
        issuer = $"http://localhost:{oidc.GetMappedPublicPort(8080)}/mise";

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:mise", postgres.GetConnectionString());
            b.UseSetting("Auth:Authority", issuer);
            b.UseSetting("Auth:RequireHttpsMetadata", "false");
            b.UseSetting("Api:BaseUrl", BaseUrl + "/");
            b.UseSetting("Coles:Enabled", "true");
            b.UseSetting("Coles:PartnerHost", "partner");
            b.UseSetting("Coles:SearchPartner", "partner");
            b.UseUrls(BaseUrl);
            b.ConfigureServices(s => s.AddSingleton<IStartupFilter, AwayFromHome>());
            // Never a real push service from a test: pushes are only counted.
            b.ConfigureTestServices(s =>
            {
                s.AddSingleton<Mise.Server.Notifications.IPushTransport>(Pushes);
                s.AddSingleton<Mise.Server.Coles.IProductSearch, CannedProductSearch>();
                ConfigureTestServices(s);
            });
        });
        factory.UseKestrel();
        factory.StartServer();
        using (var probe = new HttpClient())
        {
            var addresses = factory.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?.Addresses;
            try
            {
                (await probe.GetAsync(BaseUrl + "/health/live")).EnsureSuccessStatusCode();
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException($"Server not reachable at {BaseUrl}; listening on: {string.Join(", ", addresses ?? [])}", ex);
            }
        }

        playwright = await Playwright.CreateAsync();
        Browser = await playwright.Chromium.ConnectAsync($"ws://127.0.0.1:{BrowserPort}/");
    }

    /// <summary>The mock provider's issuer, for a subclass that needs its own tokens.</summary>
    protected string Issuer => issuer;

    /// <summary>A subclass's own test services (e.g. a clock), registered after the fixture's.</summary>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }

    public async ValueTask DisposeAsync()
    {
        if (Browser is not null) await Browser.DisposeAsync();
        playwright?.Dispose();
        if (factory is not null) await factory.DisposeAsync();
        await postgres.DisposeAsync();
        await oidc.DisposeAsync();
        await browserServer.DisposeAsync();
    }

    /// <summary>A fresh browser context signed in through the provider's login page as <paramref name="username"/>.
    /// Usernames starting "child-" get the child role; anything else is a parent.</summary>
    public async Task<IPage> SignInAsync(
        string username, bool javaScript = true, int width = 1280, int height = 800, ColorScheme? colorScheme = null, bool serviceWorker = false,
        string? planRange = "week")
    {
        var context = await Browser.NewContextAsync(new()
        {
            JavaScriptEnabled = javaScript,
            TimezoneId = serviceWorker ? "Australia/Brisbane" : null, // it works out this week from the phone's clock
            // Off unless it's what the test is about: Playwright can't route requests a service worker answers.
            ServiceWorkers = serviceWorker ? ServiceWorkerPolicy.Allow : ServiceWorkerPolicy.Block,
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = colorScheme,
        });
        // On this week, tests that plan a day of it find it whatever today is; null is a device that has never chosen.
        if (planRange is not null) await context.AddCookiesAsync([new() { Name = "mise-plan-range", Value = planRange, Url = BaseUrl }]);
        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl + "/recipes");
        await page.FillAsync("input[name=username]", username);
        await page.ClickAsync("input[type=submit]");
        await page.WaitForURLAsync(url => url.StartsWith(BaseUrl + "/recipes", StringComparison.Ordinal));
        return page;
    }

    /// <summary>
    /// A REST client for Mise's /v1 routes with a bearer token whose role is chosen by scope ("parent" or "child"), for
    /// setting up what the editor can't yet say. The caller disposes it.
    /// </summary>
    public async Task<HttpClient> ApiClientAsync(string role)
    {
        using var provider = new HttpClient();
        var response = await provider.PostAsync($"{issuer}/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = "mise-e2e",
            ["client_secret"] = "unused",
            ["scope"] = $"openid {role}",
        }));
        response.EnsureSuccessStatusCode();
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var client = new HttpClient { BaseAddress = new Uri(BaseUrl + "/") };
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            json.RootElement.GetProperty("access_token").GetString());
        return client;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

/// <summary>
/// Stands in for what's in front of Mise: a browser with the <c>test-away</c> cookie gets the proxy's bare 403, as away from
/// home, and one with <c>test-version</c> is told that build is now running.
/// </summary>
internal sealed class AwayFromHome : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, rest) =>
        {
            if (context.Request.Cookies.ContainsKey("test-away"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsync("Forbidden");
                return;
            }

            if (context.Request.Cookies["test-version"] is { } version)
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers["X-Mise"] = version;
                    return Task.CompletedTask;
                });
                if (context.Request.Path == "/sw.js")
                {
                    // That build's worker has its id written in.
                    var body = context.Response.Body;
                    using var buffer = new MemoryStream();
                    context.Response.Body = buffer;
                    await rest(context);
                    context.Response.Body = body;
                    context.Response.ContentLength = null;
                    await context.Response.WriteAsync(System.Text.Encoding.UTF8.GetString(buffer.ToArray())
                        .Replace(Mise.Server.Infrastructure.AppVersion.Id, version, StringComparison.Ordinal));
                    return;
                }
            }

            await rest(context);
        });
        next(app);
    };
}

[CollectionDefinition(Name)]
public sealed class E2eCollection : ICollectionFixture<E2eFixture>
{
    public const string Name = "e2e";
}

/// <summary>Stands in for the push services: keeps what would have been sent, and says it was taken.</summary>
public sealed class RecordingPushTransport : Mise.Server.Notifications.IPushTransport
{
    public System.Collections.Concurrent.ConcurrentQueue<(string Endpoint, Mise.Server.Notifications.PushPayload Payload)> Sent { get; } = new();

    public Task<Mise.Server.Notifications.PushOutcome> SendAsync(Mise.Server.Data.PushSubscriptionEntity device, Mise.Server.Notifications.PushPayload payload,
        TimeSpan timeToLive, bool urgent, CancellationToken ct)
    {
        Sent.Enqueue((device.Endpoint, payload));
        return Task.FromResult(Mise.Server.Notifications.PushOutcome.Delivered);
    }
}

/// <summary>Stands in for the real product search: two products for whatever starts "cocoa", nothing for the rest.</summary>
public sealed class CannedProductSearch : Mise.Server.Coles.IProductSearch
{
    public Task<IReadOnlyList<Mise.Server.Coles.FoundProduct>> SearchAsync(string words, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Mise.Server.Coles.FoundProduct>>(!words.StartsWith("cocoa", StringComparison.OrdinalIgnoreCase) ? [] :
        [
            new("8966229", "Nestle", "Bakers' Choice Baking Cocoa Powder", "Cocoa powder", 190, "g", 800),
            new("1838060", "Coles", "Cocoa Powder", "Cocoa powder", 0.25m, "kg", 500),
        ]);
}
