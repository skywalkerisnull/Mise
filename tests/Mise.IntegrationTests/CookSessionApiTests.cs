using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Mise.Server.Data;

namespace Mise.IntegrationTests;

/// <summary><c>/v1/cook-sessions</c>: starting from a recipe or a planned meal, reading, listing and joining.</summary>
[Collection(MiseCollection.Name)]
public class CookSessionApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test plans in its own far-future week, away from the other test classes' weeks.
    private static string FreshSaturday() =>
        new DateOnly(2032, 1, 3).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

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

    private static List<string> CookIds(JsonNode session) =>
        session["cooks"]?.AsArray().Select(c => Text(c, "personId")).ToList() ?? [];

    private static async Task<string> MeAsync(HttpClient client) =>
        Text(await ReadAsync(await client.PostAsJsonAsync("/v1/people:claim", new { }, Ct)), "id");

    private static async Task<string> RecipeAsync(HttpClient parent, string? title = null)
    {
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = title ?? $"Bolognese {Tag()}",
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
        return Text(created, "id");
    }

    private static async Task<string> EntryAsync(HttpClient parent, string recipeId, int servings = 5, int extraToFreeze = 4,
        string status = "MEAL_ENTRY_STATUS_PLANNED") =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = FreshSaturday(), slot = "MEAL_SLOT_DINNER", recipeId, servings, extraToFreeze, status }, Ct)), "id");

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/v1/cook-sessions", body, Ct);

    [Fact]
    public async Task Starting_from_a_recipe_returns_its_plan_and_you_as_a_cook()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await RecipeAsync(parent);
        var me = await MeAsync(parent);

        var session = await ReadAsync(await StartAsync(parent, new { recipeId = recipe, servings = 6, extraToFreeze = 2 }));

        Assert.Equal(1, session["version"]!.GetValue<long>());
        Assert.Equal("COOK_SESSION_STATE_ACTIVE", Text(session, "state"));
        Assert.Equal([me], CookIds(session));
        Assert.Equal(me, Text(session, "startedByPersonId"));
        Assert.Equal(recipe, Text(session, "recipeId"));
        Assert.Equal("", Text(session, "mealEntryId"));
        Assert.Equal(6, Int(session, "servings"));
        Assert.Equal(2, Int(session, "extraToFreeze"));
        Assert.Equal(8, Int(session["plan"], "servings"));
        Assert.Equal(3, session["plan"]!["steps"]!.AsArray().Count);
        Assert.NotEqual("", Text(session["plan"], "startTime"));
        Assert.NotEqual("", Text(session, "createTime"));

        var read = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct));
        Assert.Equal(Text(session["plan"], "startTime"), Text(read["plan"], "startTime"));
        Assert.Contains(Text(session, "id"), (await ReadAsync(await parent.GetAsync("/v1/cook-sessions", Ct)))["sessions"]!.AsArray()
            .Select(s => Text(s, "id")));
    }

    [Fact]
    public async Task Starting_from_a_meal_entry_takes_its_servings_and_extra()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await RecipeAsync(parent);
        var entry = await EntryAsync(parent, recipe, servings: 5, extraToFreeze: 4);

        var session = await ReadAsync(await StartAsync(parent, new { mealEntryId = entry }));

        Assert.Equal(recipe, Text(session, "recipeId"));
        Assert.Equal(entry, Text(session, "mealEntryId"));
        Assert.Equal(5, Int(session, "servings"));
        Assert.Equal(4, Int(session, "extraToFreeze"));
        Assert.Equal(9, Int(session["plan"], "servings"));
    }

    [Fact]
    public async Task A_meal_that_is_not_this_recipe_is_a_field_error()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var entry = await EntryAsync(parent, await RecipeAsync(parent));

        Assert.Contains("meal_entry_id", await FieldViolationsAsync(await StartAsync(parent, new { recipeId = await RecipeAsync(parent), mealEntryId = entry })));
        Assert.Contains("recipe_id", await FieldViolationsAsync(await StartAsync(parent, new { })));
    }

    [Fact]
    public async Task Chosen_cooks_are_added()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var me = await MeAsync(parent);
        var ella = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people",
            new { name = $"Ella{Tag()}", role = "HOUSEHOLD_ROLE_CHILD", portion = 0.75 }, Ct)), "id");

        var session = await ReadAsync(await StartAsync(parent, new { recipeId = await RecipeAsync(parent), cookPersonIds = new[] { ella, me } }));

        Assert.Equal([me, ella], CookIds(session));
    }

    [Fact]
    public async Task An_unknown_cook_is_a_field_error()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await RecipeAsync(parent);

        Assert.Contains("cook_person_ids", await FieldViolationsAsync(await StartAsync(parent, new { recipeId = recipe, cookPersonIds = new[] { Guid.NewGuid().ToString() } })));
        Assert.Contains("cook_person_ids", await FieldViolationsAsync(await StartAsync(parent, new { recipeId = recipe, cookPersonIds = new[] { "not-an-id" } })));
    }

    [Fact]
    public async Task Bad_servings_are_a_field_error()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await RecipeAsync(parent);

        Assert.Contains("servings", await FieldViolationsAsync(await StartAsync(parent, new { recipeId = recipe, servings = 101 })));
        Assert.Contains("extra_to_freeze", await FieldViolationsAsync(await StartAsync(parent, new { recipeId = recipe, extraToFreeze = 101 })));
        Assert.Contains("serve_time", await FieldViolationsAsync(await StartAsync(parent,
            new { recipeId = recipe, serveTime = "2032-01-01T08:00:00Z", startTime = "2032-01-01T07:00:00Z" })));
    }

    [Fact]
    public async Task A_second_session_for_the_same_meal_is_refused()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var entry = await EntryAsync(parent, await RecipeAsync(parent));
        await ReadAsync(await StartAsync(parent, new { mealEntryId = entry }));

        var second = await StartAsync(await fixture.ApiClientAsync("child"), new { mealEntryId = entry });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Contains("already cooking this: join in from the Cook tab.", await second.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_cooked_or_candidate_meal_cannot_be_started()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await RecipeAsync(parent);
        var cooked = await EntryAsync(parent, recipe, extraToFreeze: 0);
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{cooked}:cook", new { }, Ct));
        var candidate = await EntryAsync(parent, recipe, extraToFreeze: 0, status: "MEAL_ENTRY_STATUS_CANDIDATE");

        foreach (var entry in new[] { cooked, candidate })
        {
            var response = await StartAsync(parent, new { mealEntryId = entry });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("Only a planned recipe meal that isn't cooked yet can be cooked.", await response.Content.ReadAsStringAsync(Ct));
        }

        Assert.Equal(HttpStatusCode.NotFound, (await StartAsync(parent, new { mealEntryId = Guid.NewGuid().ToString() })).StatusCode);
    }

    [Fact]
    public async Task Joining_twice_adds_you_once()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var dad = await MeAsync(parent);
        var mum = await fixture.ApiClientAsync("parent", $"Mum{Tag()}");
        var mumId = await MeAsync(mum);
        var id = Text(await ReadAsync(await StartAsync(parent, new { recipeId = await RecipeAsync(parent) })), "id");

        await ReadAsync(await mum.PostAsJsonAsync($"/v1/cook-sessions/{id}:join", new { }, Ct));
        var joined = await ReadAsync(await mum.PostAsJsonAsync($"/v1/cook-sessions/{id}:join", new { }, Ct));

        Assert.Equal([dad, mumId], CookIds(joined));
        Assert.Equal(2, joined["version"]!.GetValue<long>());
        Assert.Equal(HttpStatusCode.NotFound, (await mum.PostAsJsonAsync($"/v1/cook-sessions/{Guid.NewGuid()}:join", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task A_child_can_start_and_join()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await RecipeAsync(parent);
        var child = await fixture.ApiClientAsync("child", $"kid{Tag()}");
        var childId = await MeAsync(child);

        var started = await ReadAsync(await StartAsync(child, new { recipeId = recipe }));
        Assert.Equal([childId], CookIds(started));

        var other = Text(await ReadAsync(await StartAsync(parent, new { recipeId = recipe })), "id");
        var joined = await ReadAsync(await child.PostAsJsonAsync($"/v1/cook-sessions/{other}:join", new { }, Ct));
        Assert.Contains(childId, CookIds(joined));
    }

    [Fact]
    public async Task Old_active_sessions_leave_the_list()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = Guid.Parse(await RecipeAsync(parent));
        var id = Guid.CreateVersion7();
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MiseDbContext>();
            db.CookSessions.Add(new CookSessionEntity
            {
                Id = id,
                RecipeId = recipe,
                Servings = 4,
                State = CookSessionEntity.Active,
                StartTime = DateTimeOffset.UtcNow.AddHours(-25),
                CreatedAt = DateTimeOffset.UtcNow.AddHours(-25),
            });
            await db.SaveChangesAsync(Ct);
        }

        var list = await ReadAsync(await parent.GetAsync("/v1/cook-sessions", Ct));
        Assert.DoesNotContain(id.ToString(), list["sessions"]?.AsArray().Select(s => Text(s, "id")) ?? []);

        var read = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{id}", Ct));
        Assert.Equal("COOK_SESSION_STATE_ACTIVE", Text(read, "state"));
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/v1/cook-sessions/{Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Without_a_token_it_is_401()
    {
        var anonymous = await fixture.ApiClientAsync(null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/v1/cook-sessions", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/v1/cook-sessions", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Cooking_a_meal_entry_still_freezes_its_extra()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var title = $"Goulash {Tag()}";
        var recipe = await RecipeAsync(parent, title);
        var saturday = FreshSaturday();
        var entry = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe, servings = 4, extraToFreeze = 3 }, Ct)), "id");

        var cooked = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{entry}:cook", new { }, Ct));

        Assert.True(cooked["cooked"]!.GetValue<bool>());
        var batch = (await ReadAsync(await parent.GetAsync("/v1/freezer-batches", Ct)))["batches"]!.AsArray()
            .Single(b => Text(b, "name") == title)!;
        Assert.Equal(3, Int(batch, "portions"));
        Assert.Equal(recipe, Text(batch, "recipeId"));
        Assert.Equal(saturday, Text(batch, "frozenOn"));
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync($"/v1/meal-entries/{entry}:cook", new { }, Ct)).StatusCode);
    }
}
