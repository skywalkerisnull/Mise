using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary><c>/v1/cook-sessions/{id}/steps|ingredients</c>: claims, completions and ingredient ticks, shared by every cook.</summary>
[Collection(MiseCollection.Name)]
public class CookSessionStepsApiTests(MiseFixture fixture)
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

    private static long Version(JsonNode session) => session["version"]!.GetValue<long>();

    private static JsonNode Step(JsonNode session, int number) => session["plan"]!["steps"]!.AsArray()[number - 1]!;

    private static List<int> Ticked(JsonNode session) =>
        session["tickedIngredients"]?.AsArray().Select(i => i!.GetValue<int>()).ToList() ?? [];

    private static async Task<string> MeAsync(HttpClient client) =>
        Text(await ReadAsync(await client.PostAsJsonAsync("/v1/people:claim", new { }, Ct)), "id");

    private static object[] Method(int steps) =>
        Enumerable.Range(1, steps).Select(n => (object)new { text = $"Step {n}: stir the beef mince." }).ToArray();

    private static object RecipeBody(string title, int steps, string? id = null) => new
    {
        id,
        title,
        servings = 4,
        ingredients = new object[]
        {
            new { quantity = 500.0, unit = "g", name = "beef mince", originalText = "500 g beef mince" },
            new { quantity = 400.0, unit = "g", name = "spaghetti", originalText = "400 g spaghetti" },
            new { quantity = 1.0, unit = "", name = "onion", originalText = "1 onion" },
        },
        method = Method(steps),
    };

    private async Task<(HttpClient Parent, string RecipeId, string Title, JsonNode Session)> StartAsync(int steps = 9)
    {
        var parent = await fixture.ApiClientAsync("parent");
        var title = $"Bolognese {Tag()}";
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", RecipeBody(title, steps), Ct)), "id");
        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { recipeId = recipe }, Ct));
        return (parent, recipe, title, session);
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, JsonNode session, string path, object? body = null) =>
        client.PostAsJsonAsync($"/v1/cook-sessions/{Text(session, "id")}/{path}", body ?? new { }, Ct);

    [Fact]
    public async Task Claiming_shows_you_on_the_step_and_bumps_the_version()
    {
        var (parent, _, _, session) = await StartAsync();
        var me = await MeAsync(parent);

        var claimed = await ReadAsync(await PostAsync(parent, session, "steps/4:claim"));

        Assert.Equal(me, Text(Step(claimed, 4), "claimedByPersonId"));
        Assert.Equal("", Text(Step(claimed, 3), "claimedByPersonId"));
        Assert.Equal(Version(session) + 1, Version(claimed));

        var released = await ReadAsync(await PostAsync(parent, session, "steps/4:release"));
        Assert.Equal("", Text(Step(released, 4), "claimedByPersonId"));
        Assert.Equal(Version(session) + 2, Version(released));
    }

    [Fact]
    public async Task Taking_over_moves_the_claim()
    {
        var (dad, _, _, session) = await StartAsync();
        var mum = await fixture.ApiClientAsync("parent", $"Mum{Tag()}");
        var mumId = await MeAsync(mum);
        await ReadAsync(await PostAsync(dad, session, "steps/5:claim"));

        var taken = await ReadAsync(await PostAsync(mum, session, "steps/5:claim"));

        Assert.Equal(mumId, Text(Step(taken, 5), "claimedByPersonId"));
    }

    [Fact]
    public async Task You_cannot_release_someone_elses_claim()
    {
        var (dad, _, _, session) = await StartAsync();
        var dadName = Text(await ReadAsync(await dad.PostAsJsonAsync("/v1/people:claim", new { }, Ct)), "name");
        var mum = await fixture.ApiClientAsync("parent", $"Mum{Tag()}");
        await ReadAsync(await PostAsync(dad, session, "steps/5:claim"));

        var refused = await PostAsync(mum, session, "steps/5:release");

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains($"{dadName} is on this step.", await refused.Content.ReadAsStringAsync(Ct));
        Assert.NotEqual("", Text(Step(await ReadAsync(await dad.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct)), 5),
            "claimedByPersonId"));
    }

    [Fact]
    public async Task Completing_records_who_and_clears_the_claim()
    {
        var (parent, _, _, session) = await StartAsync();
        var me = await MeAsync(parent);
        await ReadAsync(await PostAsync(parent, session, "steps/2:claim"));

        var done = await ReadAsync(await PostAsync(parent, session, "steps/2:complete"));

        var step = Step(done, 2);
        Assert.Equal(me, Text(step, "doneByPersonId"));
        Assert.NotEqual("", Text(step, "doneTime"));
        Assert.Equal("", Text(step, "claimedByPersonId"));
    }

    [Fact]
    public async Task Reopening_undoes_it()
    {
        var (parent, _, _, session) = await StartAsync();
        await ReadAsync(await PostAsync(parent, session, "steps/2:complete"));

        var reopened = await ReadAsync(await PostAsync(parent, session, "steps/2:complete", new { reopen = true }));

        Assert.Equal("", Text(Step(reopened, 2), "doneByPersonId"));
        Assert.Equal("", Text(Step(reopened, 2), "doneTime"));
    }

    [Fact]
    public async Task Ticks_are_shared()
    {
        var (dad, _, _, session) = await StartAsync();
        var mum = await fixture.ApiClientAsync("parent", $"Mum{Tag()}");

        await ReadAsync(await PostAsync(dad, session, "ingredients/2:tick", new { ticked = true }));
        await ReadAsync(await PostAsync(dad, session, "ingredients/0:tick", new { ticked = true }));
        await ReadAsync(await PostAsync(dad, session, "ingredients/0:tick", new { ticked = true }));

        var read = await ReadAsync(await mum.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct));
        Assert.Equal([0, 2], Ticked(read));

        var unticked = await ReadAsync(await PostAsync(mum, session, "ingredients/2:tick", new { ticked = false }));
        Assert.Equal([0], Ticked(unticked));
    }

    [Fact]
    public async Task Acting_joins_you()
    {
        var (_, _, _, session) = await StartAsync();
        var child = await fixture.ApiClientAsync("child", $"kid{Tag()}");
        var childId = await MeAsync(child);

        var claimed = await ReadAsync(await PostAsync(child, session, "steps/1:claim"));

        Assert.Contains(childId, claimed["cooks"]!.AsArray().Select(c => Text(c, "personId")));
        Assert.Equal(childId, Text(Step(claimed, 1), "claimedByPersonId"));
    }

    [Fact]
    public async Task Step_and_ingredient_numbers_out_of_range_are_field_errors()
    {
        var (parent, _, _, session) = await StartAsync();

        foreach (var path in new[] { "steps/0:claim", "steps/10:claim", "steps/10:release", "steps/10:complete" })
            Assert.Contains("number", await FieldViolationsAsync(await PostAsync(parent, session, path)));

        var bad = await PostAsync(parent, session, "steps/12:claim");
        Assert.Contains("There is no step 12.", await bad.Content.ReadAsStringAsync(Ct));

        foreach (var index in new[] { -1, 3 })
            Assert.Contains("index", await FieldViolationsAsync(await PostAsync(parent, session, $"ingredients/{index}:tick", new { ticked = true })));

        var badTick = await PostAsync(parent, session, "ingredients/3:tick", new { ticked = true });
        Assert.Contains("There is no ingredient 3.", await badTick.Content.ReadAsStringAsync(Ct));

        Assert.Equal(HttpStatusCode.NotFound, (await parent.PostAsJsonAsync($"/v1/cook-sessions/{Guid.NewGuid()}/steps/1:claim", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Simultaneous_claims_both_land_and_the_last_one_holds()
    {
        var (dad, _, _, session) = await StartAsync();
        var dadId = await MeAsync(dad);
        var mum = await fixture.ApiClientAsync("parent", $"Mum{Tag()}");
        var mumId = await MeAsync(mum);

        var both = await Task.WhenAll(PostAsync(dad, session, "steps/5:claim"), PostAsync(mum, session, "steps/5:claim"));

        foreach (var response in both) await ReadAsync(response);
        var final = await ReadAsync(await dad.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct));
        // Start, Mum joining by acting, and two claims: Dad is already a cook.
        Assert.Equal(Version(session) + 2, Version(final));
        Assert.Contains(Text(Step(final, 5), "claimedByPersonId"), new[] { dadId, mumId });
        Assert.Contains(mumId, final["cooks"]!.AsArray().Select(c => Text(c, "personId")));
    }

    [Fact]
    public async Task A_shorter_recipe_drops_state_past_its_end()
    {
        var (parent, recipe, title, session) = await StartAsync(steps: 9);
        await ReadAsync(await PostAsync(parent, session, "steps/9:claim"));
        await ReadAsync(await PostAsync(parent, session, "ingredients/2:tick", new { ticked = true }));

        var updated = await parent.PutAsJsonAsync($"/v1/recipes/{recipe}", new
        {
            id = recipe,
            title,
            servings = 4,
            ingredients = new object[] { new { quantity = 500.0, unit = "g", name = "beef mince", originalText = "500 g beef mince" } },
            method = Method(5),
        }, Ct);
        await ReadAsync(updated);

        var read = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct));
        Assert.Equal(5, read["plan"]!["steps"]!.AsArray().Count);
        Assert.All(read["plan"]!["steps"]!.AsArray(), s => Assert.Equal("", Text(s, "claimedByPersonId")));
        Assert.Empty(Ticked(read));

        var refused = await PostAsync(parent, session, "steps/9:claim");
        Assert.Contains("number", await FieldViolationsAsync(refused));
    }
}
