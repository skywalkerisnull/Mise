using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace Mise.IntegrationTests;

/// <summary>
/// <c>/hubs/cook</c> (ADR-0004): open pages watch a session and hear <c>changed(id, version)</c> after every commit.
/// The hub carries no state and takes no changes; an unauthenticated request gets 401, never a sign-in redirect.
/// </summary>
[Collection(MiseCollection.Name)]
public class CookHubTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static long Version(JsonNode session) => session["version"]!.GetValue<long>();

    private async Task<(HttpClient Parent, JsonNode Session)> StartAsync()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Bolognese {Tag()}",
            servings = 4,
            ingredients = new object[] { new { quantity = 500.0, unit = "g", name = "beef mince", originalText = "500 g beef mince" } },
            method = new object[] { new { text = "Brown the beef mince." }, new { text = "Simmer the sauce." } },
        }, Ct)), "id");
        return (parent, await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { recipeId = recipe }, Ct)));
    }

    /// <summary>A started hub connection that writes every <c>changed</c> it hears to a channel.</summary>
    private async Task<(HubConnection Hub, ChannelReader<(string Id, long Version)> Heard)> ConnectAsync(string role = "parent")
    {
        var token = await fixture.TokenForAsync(role);
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(fixture.Factory.Server.BaseAddress, "hubs/cook"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => fixture.Factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        var heard = Channel.CreateUnbounded<(string, long)>();
        hub.On<string, long>("changed", (id, version) => heard.Writer.TryWrite((id, version)));
        await hub.StartAsync(Ct);
        return (hub, heard.Reader);
    }

    private static async Task<(string Id, long Version)?> NextAsync(ChannelReader<(string Id, long Version)> heard, TimeSpan within)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(within);
        try
        {
            return await heard.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            return null;
        }
    }

    [Fact]
    public async Task A_watcher_hears_a_claim_with_the_new_version()
    {
        var (parent, session) = await StartAsync();
        var id = Text(session, "id");
        var (hub, heard) = await ConnectAsync("child");
        await using var _ = hub;
        await hub.InvokeAsync("Watch", id, Ct);

        var claimed = await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/steps/1:claim", new { }, Ct));

        var change = await NextAsync(heard, TimeSpan.FromSeconds(5));
        Assert.NotNull(change);
        Assert.Equal((id, Version(claimed)), change.Value);
    }

    [Fact]
    public async Task Watch_answers_the_version_it_is_watching_from()
    {
        // A page re-fetches after Watch only when something changed since it was rendered (cook-live.js).
        var (parent, session) = await StartAsync();
        var id = Text(session, "id");
        var claimed = await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/steps/1:claim", new { }, Ct));
        var (hub, _) = await ConnectAsync("child");
        await using var _hub = hub;

        var version = await hub.InvokeAsync<long>("Watch", id, Ct);

        Assert.Equal(Version(claimed), version);
    }

    [Fact]
    public async Task A_watcher_of_another_session_hears_nothing()
    {
        var (_, watched) = await StartAsync();
        var (parent, other) = await StartAsync();
        var (hub, heard) = await ConnectAsync();
        await using var _ = hub;
        await hub.InvokeAsync("Watch", Text(watched, "id"), Ct);

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{Text(other, "id")}/steps/1:claim", new { }, Ct));

        Assert.Null(await NextAsync(heard, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task Watching_an_unknown_session_fails()
    {
        var (hub, _) = await ConnectAsync();
        await using var _ = hub;

        var unknown = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("Watch", Guid.NewGuid().ToString(), Ct));
        Assert.Contains("No such cook session.", unknown.Message);
        var malformed = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("Watch", "not-an-id", Ct));
        Assert.Contains("No such cook session.", malformed.Message);
    }

    [Fact]
    public async Task Without_a_token_the_hub_answers_401_not_a_redirect()
    {
        var anonymous = await fixture.ApiClientAsync(null);

        var response = await anonymous.PostAsync("/hubs/cook/negotiate?negotiateVersion=1", null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Every_change_is_announced()
    {
        var (parent, session) = await StartAsync();
        var id = Text(session, "id");
        var child = await fixture.ApiClientAsync("child", $"kid-{Tag()}");
        var (hub, heard) = await ConnectAsync();
        await using var _ = hub;
        await hub.InvokeAsync("Watch", id, Ct);

        var versions = new List<long>
        {
            Version(await ReadAsync(await child.PostAsJsonAsync($"/v1/cook-sessions/{id}:join", new { }, Ct))),
            Version(await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/ingredients/0:tick", new { ticked = true }, Ct))),
            Version(await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/timers:start", new { label = "Garlic bread", minutes = 10 }, Ct))),
            Version(await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}:finish", new { }, Ct))),
        };

        var announced = new List<long>();
        while (announced.Count < versions.Count && await NextAsync(heard, TimeSpan.FromSeconds(5)) is { } change)
        {
            Assert.Equal(id, change.Id);
            announced.Add(change.Version);
        }

        Assert.Equal(versions, announced);
        Assert.Equal(versions.Order(), versions);
        Assert.Equal(versions.Count, versions.Distinct().Count());
        Assert.Null(await NextAsync(heard, TimeSpan.FromMilliseconds(500)));
    }
}
