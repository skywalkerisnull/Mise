using System.Net;
using System.Net.Sockets;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Playwright;

namespace Mise.EndToEndTests.Stories;

/// <summary>
/// The component catalogue (<c>ui/Mise.Stories</c>, ADR-0005) on Kestrel, and Chromium in the Playwright image on
/// the host network. Needs no Postgres or OIDC: the catalogue renders components from sample data.
/// </summary>
public sealed class StoriesFixture : IAsyncLifetime
{
    private static readonly int BrowserPort = FreePort();

    private readonly IContainer browserServer = new ContainerBuilder("mcr.microsoft.com/playwright:v1.66.0-noble")
        .WithCreateParameterModifier(p => p.HostConfig!.NetworkMode = "host")
        .WithCommand("/bin/sh", "-c", $"npx -y playwright@1.66.0 run-server --port {BrowserPort} --host 127.0.0.1")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Listening on"))
        .Build();

    private readonly List<IBrowserContext> contexts = [];
    private WebApplicationFactory<Mise.Stories.Program>? factory;
    private IPlaywright? playwright;

    public IBrowser Browser { get; private set; } = null!;
    public string BaseUrl { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        var browserStart = browserServer.StartAsync();
        BaseUrl = $"http://localhost:{FreePort()}";

        factory = new WebApplicationFactory<Mise.Stories.Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.UseUrls(BaseUrl);
        });
        factory.UseKestrel();
        factory.StartServer();
        using (var probe = new HttpClient())
        {
            (await probe.GetAsync(BaseUrl + "/mise-assets/css/mise.css")).EnsureSuccessStatusCode();
        }

        await browserStart;
        playwright = await Playwright.CreateAsync();
        Browser = await playwright.Chromium.ConnectAsync($"ws://127.0.0.1:{BrowserPort}/");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var context in contexts)
        {
            try { await context.CloseAsync(); }
            catch (PlaywrightException) { /* the browser may already be gone */ }
        }

        if (Browser is not null) await Browser.DisposeAsync();
        playwright?.Dispose();
        if (factory is not null) await factory.DisposeAsync();
        await browserServer.DisposeAsync();
    }

    /// <summary>A fresh page on the explorer, at phone (390×844) or desktop (1440×900) size.</summary>
    public async Task<IPage> NewPageAsync(bool phone = false)
    {
        var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = phone ? new() { Width = 390, Height = 844 } : new() { Width = 1440, Height = 900 },
        });
        contexts.Add(context);
        return await context.NewPageAsync();
    }

    /// <summary>
    /// Opens one story in a fresh context and returns its preview frame once both theme panes hold an element (not
    /// just Blazor's comment markers, which arrive before the story renders). When
    /// <paramref name="errors"/> is given, every console error and uncaught page error from the explorer or the
    /// preview, from the first request on, is added to it.
    /// </summary>
    public async Task<IFrame> OpenStoryAsync(string title, string story, bool phone = false, ICollection<string>? errors = null)
    {
        var page = await NewPageAsync(phone);
        if (errors is not null)
        {
            page.Console += (_, m) => { if (m.Type == "error") lock (errors) errors.Add($"console: {m.Text}"); };
            page.PageError += (_, e) => { lock (errors) errors.Add($"page error: {e}"); };
        }

        IFrame frame;
        if (phone)
        {
            // At 390 px the explorer's sidebar leaves the preview about 210 px wide, narrower than any phone. A phone
            // story opens the preview page on its own instead, so the story gets the whole phone width.
            await page.GotoAsync($"{BaseUrl}/iframe.html?viewMode=story&id={StoryCatalogue.Slug(title, story)}");
            frame = page.MainFrame;
        }
        else
        {
            await page.GotoAsync($"{BaseUrl}/?path=/story/{StoryCatalogue.Slug(title, story)}");

            var iframe = page.Locator("iframe").First;
            await iframe.WaitForAsync(new() { Timeout = 15_000 });
            frame = await (await iframe.ElementHandleAsync())!.ContentFrameAsync()
                ?? throw new InvalidOperationException($"No preview frame for {title} / {story}.");
        }

        await frame.WaitForFunctionAsync(
            """
            () => {
              const panes = document.querySelectorAll('.story-theme');
              return panes.length === 2 && [...panes].every(p => p.childElementCount > 0);
            }
            """,
            null,
            new() { Timeout = 15_000 });
        return frame;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

[CollectionDefinition(Name)]
public sealed class StoriesCollection : ICollectionFixture<StoriesFixture>
{
    public const string Name = "stories";
}
