using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mise.Server.Plans;

namespace Mise.IntegrationTests;

/// <summary><c>/v1/cook-sessions/{id}:finish</c>: marks the meal cooked, freezes the extra and keeps the note.</summary>
[Collection(MiseCollection.Name)]
public class CookSessionFinishApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test plans in its own far-future week, away from the other test classes' weeks.
    private static string FreshSaturday() =>
        new DateOnly(2034, 1, 7).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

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

    private static bool Bool(JsonNode? node, string name) => node?[name]?.GetValue<bool>() ?? false;

    private string Today()
    {
        var services = fixture.Factory.Services;
        return Weeks.ToText(Weeks.Today(services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IConfiguration>()));
    }

    private static async Task<(string Id, string Title)> RecipeAsync(HttpClient parent)
    {
        var title = $"Bolognese {Tag()}";
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new object[]
            {
                new { quantity = 500.0, unit = "g", name = "beef mince", originalText = "500 g beef mince" },
                new { quantity = 400.0, unit = "g", name = "spaghetti", originalText = "400 g spaghetti" },
            },
            method = new object[]
            {
                new { text = "Brown the beef mince." },
                new { text = "Simmer.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 45 } },
                new { text = "Cook the spaghetti.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 10 } },
            },
        }, Ct));
        return (Text(created, "id"), title);
    }

    private static async Task<string> EntryAsync(HttpClient parent, string recipeId, int servings = 5, int extraToFreeze = 4)
    {
        var saturday = FreshSaturday();
        var id = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId, servings, extraToFreeze }, Ct)), "id");
        EntryWeeks[id] = saturday;
        return id;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> EntryWeeks = new();

    private static async Task<JsonNode> StartAsync(HttpClient client, object body) =>
        await ReadAsync(await client.PostAsJsonAsync("/v1/cook-sessions", body, Ct));

    private static Task<HttpResponseMessage> FinishAsync(HttpClient client, string sessionId, object body) =>
        client.PostAsJsonAsync($"/v1/cook-sessions/{sessionId}:finish", body, Ct);

    private static async Task<List<JsonNode>> BatchesAsync(HttpClient parent, string name) =>
        (await ReadAsync(await parent.GetAsync("/v1/freezer-batches", Ct)))["batches"]?.AsArray()
            .Where(b => Text(b, "name") == name).Select(b => b!).ToList() ?? [];

    private static async Task<JsonNode> EntryReadAsync(HttpClient parent, string entryId) =>
        (await ReadAsync(await parent.GetAsync($"/v1/weeks/{EntryWeeks[entryId]}", Ct)))["entries"]!.AsArray()
            .Single(e => Text(e, "id") == entryId)!;

    [Fact]
    public async Task Finishing_a_planned_meal_marks_it_cooked_and_freezes_the_extra()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, title) = await RecipeAsync(parent);
        var entry = await EntryAsync(parent, recipe);
        var session = Text(await StartAsync(parent, new { mealEntryId = entry }), "id");

        var finished = await ReadAsync(await FinishAsync(parent, session, new { markCooked = true, freezePortions = 4, freezePortionsPerContainer = 2, freezePart = " Just the ragu " }));

        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(finished, "state"));
        Assert.True(Bool(finished, "markedCooked"));
        Assert.NotNull(finished["finishTime"]);
        Assert.True(Bool(await EntryReadAsync(parent, entry), "cooked"));
        var batch = Assert.Single(await BatchesAsync(parent, title));
        Assert.Equal(4, Int(batch, "portions"));
        Assert.Equal((2, "Just the ragu"), (Int(batch, "portionsPerContainer"), Text(batch, "part")));
        Assert.Equal(recipe, Text(batch, "recipeId"));
        Assert.Equal(Today(), Text(batch, "frozenOn"));
        Assert.Equal(Text(batch, "id"), Text(finished, "frozenBatchId"));
    }

    [Fact]
    public async Task Finishing_from_a_recipe_freezes_only_when_asked()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, title) = await RecipeAsync(parent);

        var plain = await ReadAsync(await FinishAsync(parent, Text(await StartAsync(parent, new { recipeId = recipe }), "id"), new { }));
        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(plain, "state"));
        Assert.False(Bool(plain, "markedCooked"));
        Assert.Equal("", Text(plain, "frozenBatchId"));
        Assert.Empty(await BatchesAsync(parent, title));

        // Mark cooked means nothing without a meal; the portions still freeze.
        var frozen = await ReadAsync(await FinishAsync(parent, Text(await StartAsync(parent, new { recipeId = recipe }), "id"),
            new { markCooked = true, freezePortions = 3 }));
        Assert.False(Bool(frozen, "markedCooked"));
        var batch = Assert.Single(await BatchesAsync(parent, title));
        Assert.Equal(3, Int(batch, "portions"));
        Assert.Equal(recipe, Text(batch, "recipeId"));
        Assert.Equal(Today(), Text(batch, "frozenOn"));
        Assert.Equal(Text(batch, "id"), Text(frozen, "frozenBatchId"));
    }

    [Fact]
    public async Task A_child_can_finish_but_not_mark_cooked_or_freeze()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, title) = await RecipeAsync(parent);
        var entry = await EntryAsync(parent, recipe);
        var child = await fixture.ApiClientAsync("child", $"kid{Tag()}");
        var session = Text(await StartAsync(parent, new { mealEntryId = entry }), "id");

        foreach (var body in new object[] { new { markCooked = true }, new { freezePortions = 2 } })
        {
            var refused = await FinishAsync(child, session, body);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains("Ask a parent to mark it cooked.", await refused.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal("COOK_SESSION_STATE_ACTIVE", Text(await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{session}", Ct)), "state"));

        var finished = await ReadAsync(await FinishAsync(child, session, new { }));
        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(finished, "state"));
        Assert.False(Bool(finished, "markedCooked"));
        Assert.False(Bool(await EntryReadAsync(parent, entry), "cooked"));
        Assert.Empty(await BatchesAsync(parent, title));
    }

    [Fact]
    public async Task Finish_checks_the_portions_and_the_note()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, _) = await RecipeAsync(parent);
        var session = Text(await StartAsync(parent, new { recipeId = recipe }), "id");

        var fields = await FieldViolationsAsync(await FinishAsync(parent, session, new { freezePortions = 101, note = new string('a', 501) }));

        Assert.Contains("freeze_portions", fields);
        Assert.Contains("note", fields);
        var packed = await FieldViolationsAsync(await FinishAsync(parent, session,
            new { freezePortions = 2, freezePortionsPerContainer = 101, freezePart = new string('a', 101) }));
        Assert.Contains("freeze_portions_per_container", packed);
        Assert.Contains("freeze_part", packed);
        Assert.Equal(HttpStatusCode.BadRequest, (await FinishAsync(parent, session, new { freezePortions = -1 })).StatusCode);
        Assert.Equal("COOK_SESSION_STATE_ACTIVE", Text(await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{session}", Ct)), "state"));
    }

    [Fact]
    public async Task Nothing_changes_a_finished_session()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, _) = await RecipeAsync(parent);
        var started = await StartAsync(parent, new { recipeId = recipe });
        var id = Text(started, "id");
        var timer = Text((await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/timers:start", new { stepNumber = 2 }, Ct)))
            ["timers"]!.AsArray()[0], "id");
        var finished = await ReadAsync(await FinishAsync(parent, id, new { }));

        var attempts = new Func<Task<HttpResponseMessage>>[]
        {
            () => parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/steps/1:claim", new { }, Ct),
            () => parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/steps/1:complete", new { }, Ct),
            () => parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/ingredients/0:tick", new { ticked = true }, Ct),
            () => parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/timers:start", new { label = "Garlic bread", minutes = 5 }, Ct),
            () => parent.PostAsJsonAsync($"/v1/cook-sessions/{id}/timers/{timer}:pause", new { }, Ct),
            () => parent.PostAsJsonAsync($"/v1/cook-sessions/{id}:join", new { }, Ct),
            () => FinishAsync(parent, id, new { freezePortions = 2 }),
        };
        foreach (var attempt in attempts)
        {
            var response = await attempt();
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("This cook session has finished.", await response.Content.ReadAsStringAsync(Ct));
        }

        var read = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{id}", Ct));
        Assert.Equal(finished["version"]!.GetValue<long>(), read["version"]!.GetValue<long>());
        Assert.Equal("", Text(read, "frozenBatchId"));
    }

    [Fact]
    public async Task Finishing_after_the_plan_marked_it_cooked_freezes_nothing_more()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, title) = await RecipeAsync(parent);
        var entry = await EntryAsync(parent, recipe);
        var session = Text(await StartAsync(parent, new { mealEntryId = entry }), "id");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{entry}:cook", new { }, Ct));

        var finished = await ReadAsync(await FinishAsync(parent, session, new { markCooked = true, freezePortions = 4 }));

        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(finished, "state"));
        Assert.True(Bool(finished, "markedCooked"));
        Assert.Equal("", Text(finished, "frozenBatchId"));
        Assert.Single(await BatchesAsync(parent, title));
    }

    [Fact]
    public async Task Finishing_after_the_meal_was_deleted_still_finishes()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, title) = await RecipeAsync(parent);
        var entry = await EntryAsync(parent, recipe);
        var session = Text(await StartAsync(parent, new { mealEntryId = entry }), "id");
        Assert.True((await parent.DeleteAsync($"/v1/meal-entries/{entry}", Ct)).IsSuccessStatusCode);

        var finished = await ReadAsync(await FinishAsync(parent, session, new { markCooked = true, freezePortions = 4 }));

        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(finished, "state"));
        Assert.Equal("", Text(finished, "mealEntryId"));
        Assert.False(Bool(finished, "markedCooked"));
        var batch = Assert.Single(await BatchesAsync(parent, title));
        Assert.Equal(4, Int(batch, "portions"));
        Assert.Equal(Text(batch, "id"), Text(finished, "frozenBatchId"));
    }

    [Fact]
    public async Task A_finished_session_frees_its_meal_for_a_new_one()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, _) = await RecipeAsync(parent);
        var entry = await EntryAsync(parent, recipe);
        await ReadAsync(await FinishAsync(parent, Text(await StartAsync(parent, new { mealEntryId = entry }), "id"), new { }));

        // Finished without marking it cooked: the meal can be cooked again.
        var again = Text(await StartAsync(parent, new { mealEntryId = entry }), "id");
        await ReadAsync(await FinishAsync(parent, again, new { markCooked = true }));

        // Now it is refused only because it is cooked.
        var third = await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = entry }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, third.StatusCode);
        var text = await third.Content.ReadAsStringAsync(Ct);
        Assert.Contains("Only a planned recipe meal that isn't cooked yet can be cooked.", text);
        Assert.DoesNotContain("already cooking this", text);
    }

    [Fact]
    public async Task The_note_is_kept()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (recipe, _) = await RecipeAsync(parent);
        var session = Text(await StartAsync(parent, new { recipeId = recipe }), "id");

        await ReadAsync(await FinishAsync(parent, session, new { note = "  Sam asked for seconds  " }));

        var read = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{session}", Ct));
        Assert.Equal("Sam asked for seconds", Text(read, "note"));
        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(read, "state"));
    }
}
