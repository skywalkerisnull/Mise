using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Playwright;

namespace Mise.EndToEndTests;

/// <summary>
/// Chromium in the Playwright image (its system libraries included) on the host network, so "localhost" means the same thing to
/// it as to the server and the OIDC container's mapped port. It picks its own port: one chosen here could be taken by another
/// test run before the container is up.
/// </summary>
public sealed partial class BrowserServer : IAsyncDisposable
{
    private readonly IContainer container = new ContainerBuilder("mcr.microsoft.com/playwright:v1.66.0-noble")
        .WithCreateParameterModifier(p => p.HostConfig!.NetworkMode = "host")
        .WithCommand("/bin/sh", "-c", "npx -y playwright@1.66.0 run-server --port 0 --host 127.0.0.1")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Listening on"))
        .Build();

    public Task StartAsync() => container.StartAsync();

    public async Task<IBrowser> ConnectAsync(IPlaywright playwright)
    {
        var (stdout, stderr) = await container.GetLogsAsync();
        var address = Address().Match(stdout + stderr);
        return address.Success ? await playwright.Chromium.ConnectAsync(address.Value) : throw new InvalidOperationException("The browser server didn't say where it's listening: " + stdout + stderr);
    }

    public ValueTask DisposeAsync() => container.DisposeAsync();

    [GeneratedRegex(@"ws://127\.0\.0\.1:\d+/\S*")]
    private static partial Regex Address();
}
