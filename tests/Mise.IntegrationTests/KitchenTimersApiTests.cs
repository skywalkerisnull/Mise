using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace Mise.IntegrationTests;

/// <summary>
/// <c>/v1/kitchen-timers</c>: the household's free-form timers ("Pasta, 10 minutes"). The server keeps when each ends,
/// works out DONE on read, lets any member manage any timer, and announces changes on <c>/hubs/cook</c>.
/// The timers are household-wide and other tests make them too, so each test finds its own by id or label.
/// </summary>
[Collection(MiseCollection.Name)]
public class KitchenTimersApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<List<string>> FieldViolationsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        return body["details"]!.AsArray()
            .SelectMany(d => d!["fieldViolations"]?.AsArray() ?? [])
            .Select(v => v!["field"]!.GetValue<string>())
            .ToList();
    }

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode? node, string name) => node?[name]?.GetValue<int>() ?? 0;

    private static DateTimeOffset Time(JsonNode? node, string name) => DateTimeOffset.Parse(Text(node, name), System.Globalization.CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string label, int seconds, string? session = null) =>
        client.PostAsJsonAsync("/v1/kitchen-timers", new { label, durationSeconds = seconds, cookSessionId = session ?? "" }, Ct);

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonNode timer, string verb, object? body = null) =>
        client.PostAsJsonAsync($"/v1/kitchen-timers/{Text(timer, "id")}:{verb}", body ?? new { }, Ct);

    private static async Task<JsonNode> ListAsync(HttpClient client) => await ReadAsync(await client.GetAsync("/v1/kitchen-timers", Ct));

    private static JsonNode? Find(JsonNode list, JsonNode timer) =>
        (list["timers"]?.AsArray() ?? []).FirstOrDefault(t => Text(t, "id") == Text(timer, "id"));

    [Fact]
    public async Task A_new_timer_runs_for_its_length_and_is_listed_with_the_servers_clock()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var me = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people:claim", new { }, Ct)), "id");
        var before = DateTimeOffset.UtcNow;

        var timer = await ReadAsync(await CreateAsync(parent, $"  Pasta {Tag()} ", 600));

        Assert.StartsWith("Pasta ", Text(timer, "label"));
        Assert.DoesNotMatch(@"\s$", Text(timer, "label"));
        Assert.Equal("KITCHEN_TIMER_STATE_RUNNING", Text(timer, "state"));
        Assert.Equal(600, Int(timer, "durationSeconds"));
        Assert.Equal(me, Text(timer, "createdByPersonId"));
        Assert.Equal("", Text(timer, "cookSessionId"));
        var ends = Time(timer, "endsAt");
        Assert.InRange(ends, before.AddSeconds(599), DateTimeOffset.UtcNow.AddSeconds(601));

        var list = await ListAsync(parent);
        var listed = Find(list, timer);
        Assert.NotNull(listed);
        Assert.Equal(ends, Time(listed, "endsAt"));
        Assert.InRange(Time(list, "now"), before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.True(list["stamp"]!.GetValue<long>() > 0);

        await PostAsync(parent, timer, "dismiss");
    }

    [Fact]
    public async Task A_timer_past_its_end_reads_as_done_with_no_screen_open()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var timer = await ReadAsync(await CreateAsync(parent, $"Eggs {Tag()}", 1));

        await Task.Delay(1300, Ct);

        var listed = Find(await ListAsync(parent), timer);
        Assert.Equal("KITCHEN_TIMER_STATE_DONE", Text(listed, "state"));
        Assert.Equal(Time(timer, "endsAt"), Time(listed, "endsAt"));

        // Done comes first: before any running timer.
        var parentList = (await ListAsync(parent))["timers"]!.AsArray();
        var firstRunning = parentList.Select((t, i) => (t, i)).FirstOrDefault(x => Text(x.t, "state") == "KITCHEN_TIMER_STATE_RUNNING");
        var mine = parentList.Select((t, i) => (t, i)).First(x => Text(x.t, "id") == Text(timer, "id"));
        if (firstRunning.t is not null) Assert.True(mine.i < firstRunning.i);

        // Pausing it is refused; +1 min runs it again for a minute from now.
        var paused = await PostAsync(parent, timer, "pause");
        Assert.Equal(HttpStatusCode.BadRequest, paused.StatusCode);
        Assert.Contains("has finished", await paused.Content.ReadAsStringAsync(Ct));

        var again = await ReadAsync(await PostAsync(parent, timer, "addTime"));
        Assert.Equal("KITCHEN_TIMER_STATE_RUNNING", Text(again, "state"));
        Assert.InRange(Time(again, "endsAt"), DateTimeOffset.UtcNow.AddSeconds(55), DateTimeOffset.UtcNow.AddSeconds(61));
        Assert.Equal(61, Int(again, "durationSeconds"));

        await PostAsync(parent, timer, "dismiss");
    }

    [Fact]
    public async Task Pause_resume_and_plus_one_minute_keep_the_time_on_the_server()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var timer = await ReadAsync(await CreateAsync(parent, $"Rice {Tag()}", 900));

        var paused = await ReadAsync(await PostAsync(parent, timer, "pause"));
        Assert.Equal("KITCHEN_TIMER_STATE_PAUSED", Text(paused, "state"));
        Assert.Null(paused["endsAt"]);
        Assert.InRange(Int(paused, "pausedRemainingSeconds"), 895, 900);

        var more = await ReadAsync(await PostAsync(parent, timer, "addTime", new { seconds = 60 }));
        Assert.Equal("KITCHEN_TIMER_STATE_PAUSED", Text(more, "state"));
        Assert.Equal(Int(paused, "pausedRemainingSeconds") + 60, Int(more, "pausedRemainingSeconds"));

        var resumed = await ReadAsync(await PostAsync(parent, timer, "resume"));
        Assert.Equal("KITCHEN_TIMER_STATE_RUNNING", Text(resumed, "state"));
        var left = (Time(resumed, "endsAt") - DateTimeOffset.UtcNow).TotalSeconds;
        Assert.InRange(left, Int(more, "pausedRemainingSeconds") - 3, Int(more, "pausedRemainingSeconds") + 1);

        var dismissed = await ReadAsync(await PostAsync(parent, timer, "dismiss"));
        Assert.Equal("KITCHEN_TIMER_STATE_DISMISSED", Text(dismissed, "state"));
        Assert.Null(Find(await ListAsync(parent), timer));

        // Dismissing twice changes nothing; anything else on a dismissed timer is refused.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(parent, timer, "dismiss")).StatusCode);
        var add = await PostAsync(parent, timer, "addTime");
        Assert.Equal(HttpStatusCode.BadRequest, add.StatusCode);
        Assert.Contains("has been dismissed", await add.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_child_can_manage_a_parents_timer()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var timer = await ReadAsync(await CreateAsync(parent, $"Garlic bread {Tag()}", 480));

        Assert.NotNull(Find(await ListAsync(child), timer));
        Assert.Equal("KITCHEN_TIMER_STATE_PAUSED", Text(await ReadAsync(await PostAsync(child, timer, "pause")), "state"));
        Assert.Equal("KITCHEN_TIMER_STATE_RUNNING", Text(await ReadAsync(await PostAsync(child, timer, "resume")), "state"));
        Assert.Equal("KITCHEN_TIMER_STATE_DISMISSED", Text(await ReadAsync(await PostAsync(child, timer, "dismiss")), "state"));

        var own = await ReadAsync(await CreateAsync(child, $"Toast {Tag()}", 120));
        Assert.Equal("KITCHEN_TIMER_STATE_RUNNING", Text(own, "state"));
        await PostAsync(child, own, "dismiss");
    }

    [Fact]
    public async Task Anonymous_callers_get_401()
    {
        var anonymous = await fixture.ApiClientAsync(null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/v1/kitchen-timers", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CreateAsync(anonymous, "Pasta", 600)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync($"/v1/kitchen-timers/{Guid.NewGuid()}:dismiss", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_new_timer_needs_a_name_and_a_length_and_a_real_session()
    {
        var parent = await fixture.ApiClientAsync("parent");

        Assert.Contains("label", await FieldViolationsAsync(await CreateAsync(parent, "   ", 600)));
        Assert.Contains("label", await FieldViolationsAsync(await CreateAsync(parent, new string('x', 41), 600)));
        Assert.Contains("duration_seconds", await FieldViolationsAsync(await CreateAsync(parent, "Pasta", 0)));
        Assert.Contains("duration_seconds", await FieldViolationsAsync(await CreateAsync(parent, "Pasta", 86_401)));
        Assert.Contains("cook_session_id", await FieldViolationsAsync(await CreateAsync(parent, "Pasta", 600, Guid.NewGuid().ToString())));
        Assert.Contains("cook_session_id", await FieldViolationsAsync(await CreateAsync(parent, "Pasta", 600, "nope")));
        var peas = await ReadAsync(await CreateAsync(parent, $"Peas {Tag()}", 86_390));
        Assert.Contains("seconds", await FieldViolationsAsync(await PostAsync(parent, peas, "addTime")));
        Assert.Contains("seconds", await FieldViolationsAsync(await PostAsync(parent, peas, "addTime", new { seconds = 3601 })));
        await PostAsync(parent, peas, "dismiss");
    }

    [Fact]
    public async Task An_unknown_timer_is_not_found()
    {
        var parent = await fixture.ApiClientAsync("parent");

        Assert.Equal(HttpStatusCode.NotFound, (await parent.PostAsJsonAsync($"/v1/kitchen-timers/{Guid.NewGuid()}:pause", new { }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.PostAsJsonAsync("/v1/kitchen-timers/nope:dismiss", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_sessions_timer_names_its_session_and_is_heard_by_its_watchers_and_the_kitchen()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Spaghetti {Tag()}",
            servings = 4,
            ingredients = new object[] { new { quantity = 400.0, unit = "g", name = "spaghetti", originalText = "400 g spaghetti" } },
            method = new object[] { new { text = "Cook the spaghetti." } },
        }, Ct)), "id");
        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { recipeId = recipe }, Ct));
        var sessionId = Text(session, "id");

        var (kitchen, kitchenHeard) = await ConnectAsync(h => h.InvokeAsync<long>("WatchKitchen", Ct));
        var (cooks, cooksHeard) = await ConnectAsync(h => h.InvokeAsync<long>("Watch", sessionId, Ct));
        await using var kitchenHub = kitchen;
        await using var cooksHub = cooks;

        var timer = await ReadAsync(await CreateAsync(parent, $"Pasta {Tag()}", 600, sessionId));
        Assert.Equal(sessionId, Text(timer, "cookSessionId"));
        var stamp = (await ListAsync(parent))["stamp"]!.GetValue<long>();

        Assert.True(await HeardAsync(kitchenHeard, s => s >= stamp));
        Assert.True(await HeardAsync(cooksHeard, s => s >= stamp));

        // A standalone timer reaches the kitchen but not the session's watchers.
        var standalone = await ReadAsync(await CreateAsync(parent, $"Kettle {Tag()}", 60));
        var stamp2 = (await ListAsync(parent))["stamp"]!.GetValue<long>();
        Assert.True(await HeardAsync(kitchenHeard, s => s >= stamp2));
        Assert.False(await HeardAsync(cooksHeard, s => s >= stamp2, TimeSpan.FromMilliseconds(700)));

        // WatchKitchen answers the stamp the timers are at, so a page behind it knows to re-fetch.
        await PostAsync(parent, timer, "dismiss");
        await PostAsync(parent, standalone, "dismiss");
        var (late, _) = await ConnectAsync(_ => Task.FromResult(0L));
        await using var lateHub = late;
        Assert.Equal((await ListAsync(parent))["stamp"]!.GetValue<long>(), await late.InvokeAsync<long>("WatchKitchen", Ct));
    }

    /// <summary>A started hub connection (as a parent) that writes every <c>timersChanged</c> it hears to a channel, after
    /// <paramref name="watch"/> has run on it.</summary>
    private async Task<(HubConnection Hub, ChannelReader<long> Heard)> ConnectAsync(Func<HubConnection, Task<long>> watch)
    {
        var token = await fixture.TokenForAsync("parent");
        var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(fixture.Factory.Server.BaseAddress, "hubs/cook"), o =>
            {
                o.Transports = HttpTransportType.LongPolling;
                o.HttpMessageHandlerFactory = _ => fixture.Factory.Server.CreateHandler();
                o.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .Build();
        var heard = Channel.CreateUnbounded<long>();
        hub.On<long>("timersChanged", stamp => heard.Writer.TryWrite(stamp));
        await hub.StartAsync(Ct);
        await watch(hub);
        return (hub, heard.Reader);
    }

    private static async Task<bool> HeardAsync(ChannelReader<long> heard, Func<long, bool> match, TimeSpan? within = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(within ?? TimeSpan.FromSeconds(10));
        try
        {
            while (true)
            {
                if (match(await heard.ReadAsync(timeout.Token))) return true;
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
