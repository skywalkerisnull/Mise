using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary><c>/v1/cook-sessions/{id}/timers</c>: step timers and free timers, shared by every cook.</summary>
[Collection(MiseCollection.Name)]
public class CookSessionTimersApiTests(MiseFixture fixture)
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

    private static JsonArray Timers(JsonNode session) => session["timers"]?.AsArray() ?? [];

    private static async Task<string> MeAsync(HttpClient client) =>
        Text(await ReadAsync(await client.PostAsJsonAsync("/v1/people:claim", new { }, Ct)), "id");

    /// <summary>A session for a recipe whose step 2 has an 8-minute timer and step 1 none.</summary>
    private async Task<(HttpClient Parent, JsonNode Session)> StartAsync()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Bolognese {Tag()}",
            servings = 4,
            ingredients = new object[] { new { quantity = 500.0, unit = "g", name = "beef mince", originalText = "500 g beef mince" } },
            method = new object[]
            {
                new { text = "Chop the onion." },
                new { text = "Brown the beef mince.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 8 } },
            },
        }, Ct)), "id");
        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { recipeId = recipe }, Ct));
        return (parent, session);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonNode session, string path, object? body = null) =>
        client.PostAsJsonAsync($"/v1/cook-sessions/{Text(session, "id")}/{path}", body ?? new { }, Ct);

    [Fact]
    public async Task Starting_a_steps_timer_runs_it_for_the_steps_minutes()
    {
        var (parent, session) = await StartAsync();
        var me = await MeAsync(parent);

        var started = await ReadAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 2 }));

        var timer = Assert.Single(Timers(started))!;
        Assert.Equal(2, Int(timer, "stepNumber"));
        Assert.Equal("", Text(timer, "label"));
        Assert.Equal(480, Int(timer, "durationSeconds"));
        Assert.Equal("COOK_TIMER_STATE_RUNNING", Text(timer, "state"));
        Assert.Equal(me, Text(timer, "startedByPersonId"));
        var ends = DateTimeOffset.Parse(Text(timer, "endTime"));
        Assert.InRange(ends, DateTimeOffset.UtcNow.AddMinutes(8).AddSeconds(-5), DateTimeOffset.UtcNow.AddMinutes(8).AddSeconds(5));
        Assert.Equal(session["version"]!.GetValue<long>() + 1, started["version"]!.GetValue<long>());

        // Starting it again, by step, is the same timer, still running to the same end.
        var again = await ReadAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 2 }));
        Assert.Equal(Text(timer, "id"), Text(Assert.Single(Timers(again)), "id"));
        Assert.Equal(Text(timer, "endTime"), Text(Timers(again)[0], "endTime"));
    }

    [Fact]
    public async Task Pause_then_start_resumes()
    {
        var (parent, session) = await StartAsync();
        var id = Text(Timers(await ReadAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 2 })))[0], "id");

        var paused = Timers(await ReadAsync(await PostAsync(parent, session, $"timers/{id}:pause")))[0]!;
        Assert.Equal("COOK_TIMER_STATE_PAUSED", Text(paused, "state"));
        Assert.InRange(Int(paused, "remainingSeconds"), 470, 480);
        Assert.Equal("", Text(paused, "endTime"));

        var resumed = Timers(await ReadAsync(await PostAsync(parent, session, "timers:start", new { timerId = id })))[0]!;
        Assert.Equal("COOK_TIMER_STATE_RUNNING", Text(resumed, "state"));
        Assert.Equal(0, Int(resumed, "remainingSeconds"));
        var ends = DateTimeOffset.Parse(Text(resumed, "endTime"));
        Assert.InRange(ends, DateTimeOffset.UtcNow.AddSeconds(465), DateTimeOffset.UtcNow.AddSeconds(485));
    }

    [Fact]
    public async Task Reset_removes_it()
    {
        var (parent, session) = await StartAsync();
        var id = Text(Timers(await ReadAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 2 })))[0], "id");

        var reset = await ReadAsync(await PostAsync(parent, session, $"timers/{id}:reset"));

        Assert.Empty(Timers(reset));
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(parent, session, $"timers/{id}:reset")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(parent, session, $"timers/{Guid.NewGuid()}:pause")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(parent, session, $"timers/{Guid.NewGuid()}:stop")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(parent, session, "timers:start", new { timerId = Guid.NewGuid().ToString() })).StatusCode);

        // The step's timer can be started again from scratch.
        var restarted = await ReadAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 2 }));
        Assert.NotEqual(id, Text(Assert.Single(Timers(restarted)), "id"));
    }

    [Fact]
    public async Task Stop_silences_it_for_everyone()
    {
        var (dad, session) = await StartAsync();
        var mum = await fixture.ApiClientAsync("parent", $"Mum{Tag()}");
        var id = Text(Timers(await ReadAsync(await PostAsync(dad, session, "timers:start", new { stepNumber = 2 })))[0], "id");

        await ReadAsync(await PostAsync(dad, session, $"timers/{id}:stop"));

        var seen = Timers(await ReadAsync(await mum.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct)))[0]!;
        Assert.Equal("COOK_TIMER_STATE_STOPPED", Text(seen, "state"));
        Assert.Equal("", Text(seen, "endTime"));

        // Starting a stopped timer restarts it from its full length.
        var restarted = Timers(await ReadAsync(await PostAsync(mum, session, "timers:start", new { timerId = id })))[0]!;
        Assert.Equal("COOK_TIMER_STATE_RUNNING", Text(restarted, "state"));
        Assert.InRange(DateTimeOffset.Parse(Text(restarted, "endTime")),
            DateTimeOffset.UtcNow.AddSeconds(475), DateTimeOffset.UtcNow.AddSeconds(485));
    }

    [Fact]
    public async Task A_step_without_a_timer_cannot_start_one()
    {
        var (parent, session) = await StartAsync();

        var refused = await PostAsync(parent, session, "timers:start", new { stepNumber = 1 });
        Assert.Contains("step_number", await FieldViolationsAsync(refused));
        Assert.Contains("Step 1 has no timer.", await refused.Content.ReadAsStringAsync(Ct));

        Assert.Contains("step_number", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 3 })));
        Assert.Contains("timer_id", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start", new { })));
        Assert.Contains("timer_id", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start",
            new { stepNumber = 2, label = "Garlic bread", minutes = 10 })));
    }

    [Fact]
    public async Task A_free_timer_needs_a_label_and_minutes()
    {
        var (parent, session) = await StartAsync();

        Assert.Contains("label", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start", new { label = "  ", minutes = 10 })));
        Assert.Contains("label", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start", new { label = new string('x', 41), minutes = 10 })));
        Assert.Contains("minutes", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start", new { label = "Garlic bread" })));
        Assert.Contains("minutes", await FieldViolationsAsync(await PostAsync(parent, session, "timers:start", new { label = "Garlic bread", minutes = 1441 })));
        var both = await PostAsync(parent, session, "timers:start", new { label = "", minutes = 0, timerId = "" });
        Assert.Contains("timer_id", await FieldViolationsAsync(both));
    }

    [Fact]
    public async Task A_free_timer_runs()
    {
        var (parent, session) = await StartAsync();
        await ReadAsync(await PostAsync(parent, session, "timers:start", new { label = "Garlic bread", minutes = 10 }));
        await ReadAsync(await PostAsync(parent, session, "timers:start", new { stepNumber = 2 }));

        var read = await ReadAsync(await PostAsync(parent, session, "timers:start", new { label = " Salad ", minutes = 1 }));

        var timers = Timers(read);
        Assert.Equal(3, timers.Count);
        // Step timers first, then free timers oldest first.
        Assert.Equal(2, Int(timers[0], "stepNumber"));
        Assert.Equal(["Garlic bread", "Salad"], timers.Skip(1).Select(t => Text(t, "label")));
        Assert.Equal(0, Int(timers[1], "stepNumber"));
        Assert.Equal(600, Int(timers[1], "durationSeconds"));
        Assert.Equal("COOK_TIMER_STATE_RUNNING", Text(timers[1], "state"));
    }
}
