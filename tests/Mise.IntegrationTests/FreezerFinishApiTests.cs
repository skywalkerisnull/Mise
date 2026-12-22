using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>A freezer batch's finishing recipe ("Cook spaghetti" for a frozen ragu): linked, bought for and cooked with the meal.</summary>
[Collection(MiseCollection.Name)]
public class FreezerFinishApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test plans in its own far-future week, clear of the other plan tests' weeks.
    private static DateOnly FreshSaturday() => new DateOnly(2085, 1, 6).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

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
        return body["details"]!.AsArray().SelectMany(d => d!["fieldViolations"]?.AsArray() ?? []).Select(v => v!["field"]!.GetValue<string>()).ToList();
    }

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode? node, string name) => node?[name]?.GetValue<int>() ?? 0;

    /// <summary>"Cook spaghetti": 400 g for 4, a fixed 10-minute boil then an untimed drain.</summary>
    private static async Task<(string Id, string Title, string Pasta)> SpaghettiAsync(HttpClient parent)
    {
        var pasta = $"spaghetti{Tag()}";
        var title = $"Cook spaghetti {Tag()}";
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new[] { new { name = pasta, quantity = 400.0, unit = "g" } },
            method = new object[] { new { text = "Boil the spaghetti.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 10 } }, new { text = "Drain." } },
        }, Ct));
        return (Text(created, "id"), title, pasta);
    }

    private static async Task<JsonNode> BatchAsync(HttpClient parent, string finishRecipeId, int portions = 10) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches",
            new { name = $"Ragu {Tag()}", portions, part = "Just the ragu, no pasta", finishRecipeId, frozenOn = "2026-12-01" }, Ct));

    private static async Task<JsonNode> BatchByIdAsync(HttpClient client, string id) =>
        (await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct)))["batches"]!.AsArray().Single(b => Text(b, "id") == id)!;

    [Fact]
    public async Task A_batch_links_a_finishing_recipe_which_can_be_changed_and_cleared()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (spaghetti, title, _) = await SpaghettiAsync(parent);

        var batch = await BatchAsync(parent, spaghetti);
        Assert.Equal(spaghetti, Text(batch, "finishRecipeId"));
        Assert.Equal(title, Text(batch, "finishRecipeTitle"));
        Assert.Equal(title, Text(await BatchByIdAsync(parent, Text(batch, "id")), "finishRecipeTitle"));

        batch["finishRecipeId"] = "";
        var cleared = await ReadAsync(await parent.PutAsJsonAsync($"/v1/freezer-batches/{Text(batch, "id")}", batch, Ct));
        Assert.Equal("", Text(cleared, "finishRecipeId"));
        Assert.Equal("", Text(cleared, "finishRecipeTitle"));
    }

    [Fact]
    public async Task A_finishing_recipe_that_doesnt_exist_is_a_field_violation()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var made = await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Ragu {Tag()}", portions = 4, finishRecipeId = Guid.NewGuid().ToString() }, Ct);
        Assert.Contains("finish_recipe_id", await FieldViolationsAsync(made));
        var garbled = await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Ragu {Tag()}", portions = 4, finishRecipeId = "not-an-id" }, Ct);
        Assert.Contains("finish_recipe_id", await FieldViolationsAsync(garbled));
    }

    [Fact]
    public async Task Deleting_the_finishing_recipe_clears_the_link_and_keeps_the_batch()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (spaghetti, _, _) = await SpaghettiAsync(parent);
        var batch = await BatchAsync(parent, spaghetti);

        (await parent.DeleteAsync($"/v1/recipes/{spaghetti}", Ct)).EnsureSuccessStatusCode();

        var kept = await BatchByIdAsync(parent, Text(batch, "id"));
        Assert.Equal("", Text(kept, "finishRecipeId"));
        Assert.Equal(10, Int(kept, "portions"));
    }

    [Fact]
    public async Task A_planned_freezer_meal_shows_what_it_still_needs_and_buys_that_recipe_for_its_servings()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (spaghetti, title, pasta) = await SpaghettiAsync(parent);
        var batch = await BatchAsync(parent, spaghetti);
        var saturday = FreshSaturday();

        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(1)), slot = "MEAL_SLOT_DINNER", freezerBatchId = Text(batch, "id"), servings = 6 }, Ct));
        Assert.Equal(spaghetti, Text(entry, "finishRecipeId"));
        Assert.Equal(title, Text(entry, "finishRecipeTitle"));

        var list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{D(saturday)}/shopping-list", Ct));
        var meal = list["meals"]!.AsArray().Single(m => Text(m!["entry"], "id") == Text(entry, "id"))!;
        Assert.Equal(6, Int(meal, "servingsToBuy"));
        var item = list["items"]!.AsArray().Single(i => Text(i, "key") == pasta)!;
        Assert.Equal(600, item["amounts"]![0]!["quantity"]!.GetValue<double>()); // 400 g serves 4; 6 serves
        Assert.Contains(Text(entry, "id"), item["entryIds"]!.AsArray().Select(e => e!.GetValue<string>()));
    }

    [Fact]
    public async Task A_freezer_meal_without_a_finishing_recipe_still_buys_nothing()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var batch = await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Curry {Tag()}", portions = 4 }, Ct));
        var saturday = FreshSaturday();
        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday), slot = "MEAL_SLOT_DINNER", freezerBatchId = Text(batch, "id"), servings = 4 }, Ct));

        var list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{D(saturday)}/shopping-list", Ct));
        Assert.Equal(0, Int(list["meals"]!.AsArray().Single(m => Text(m!["entry"], "id") == Text(entry, "id")), "servingsToBuy"));
    }

    [Fact]
    public async Task An_allergy_in_the_finishing_recipe_warns_on_the_freezer_meal()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var ava = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people",
            new { name = $"Ava{tag}", role = "HOUSEHOLD_ROLE_CHILD", portion = 1.0, allergies = new[] { $"{tag}zorbnuts" } }, Ct)), "id");
        var topping = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Zorbnut crumb {tag}", servings = 4, ingredients = new[] { new { name = $"{tag}zorbnut crumbs", quantity = 50.0, unit = "g" } },
        }, Ct)), "id");
        var batch = await BatchAsync(parent, topping);
        var saturday = FreshSaturday();

        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday), slot = "MEAL_SLOT_DINNER", freezerBatchId = Text(batch, "id"), eaterIds = new[] { ava } }, Ct));

        Assert.Contains(entry["warnings"]!.AsArray(), w => Text(w, "personId") == ava);
    }

    [Fact]
    public async Task Cooking_a_freezer_meal_cooks_its_finishing_recipe_timed_to_the_serve_time()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (spaghetti, title, _) = await SpaghettiAsync(parent);
        var batch = await BatchAsync(parent, spaghetti);
        var saturday = FreshSaturday();
        var entry = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday), slot = "MEAL_SLOT_DINNER", freezerBatchId = Text(batch, "id"), servings = 8, serveTime = "18:30" }, Ct)), "id");
        var serve = "2045-06-01T08:30:00Z";

        var plan = await ReadAsync(await parent.GetAsync($"/v1/recipes/{spaghetti}/cook-plan?servings=8&mealEntryId={entry}&serveTime={serve}", Ct));
        Assert.Equal(2, plan["scale"]!.GetValue<double>());
        Assert.Equal("2045-06-01T08:20:00Z", Text(plan, "startTime"));

        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = entry, serveTime = serve }, Ct));
        Assert.Equal(spaghetti, Text(session, "recipeId"));
        Assert.Equal(title, Text(session, "title"));
        Assert.Equal(8, Int(session, "servings"));
        Assert.Equal(entry, Text(session, "mealEntryId"));
        Assert.Equal($"{Text(batch, "name")} (Just the ragu, no pasta)", Text(session, "withFreezer"));
        Assert.Equal("2045-06-01T08:20:00Z", Text(session["plan"], "startTime"));

        // Finishing marks the meal had and freezes nothing.
        var finished = await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{Text(session, "id")}:finish", new { markCooked = true }, Ct));
        Assert.Equal("", Text(finished, "frozenBatchId"));
        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{D(saturday)}", Ct));
        Assert.True(week["entries"]!.AsArray().Single(e => Text(e, "id") == entry)!["cooked"]!.GetValue<bool>());
        Assert.Equal(2, Int(await BatchByIdAsync(parent, Text(batch, "id")), "portions")); // 10 less the 8 planned, nothing back
    }

    [Fact]
    public async Task A_freezer_meal_with_nothing_to_finish_it_cant_be_cooked_and_a_mismatched_recipe_is_refused()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (spaghetti, _, _) = await SpaghettiAsync(parent);
        var (other, _, _) = await SpaghettiAsync(parent);
        var plain = await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Curry {Tag()}", portions = 4 }, Ct));
        var finished = await BatchAsync(parent, spaghetti);
        var saturday = FreshSaturday();
        var plainEntry = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday), slot = "MEAL_SLOT_DINNER", freezerBatchId = Text(plain, "id"), servings = 2 }, Ct)), "id");
        var finishedEntry = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(1)), slot = "MEAL_SLOT_DINNER", freezerBatchId = Text(finished, "id"), servings = 2 }, Ct)), "id");

        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = plainEntry }, Ct)).StatusCode);
        Assert.Contains("meal_entry_id", await FieldViolationsAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = finishedEntry, recipeId = other }, Ct)));
        var started = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = finishedEntry, recipeId = spaghetti }, Ct));
        Assert.Equal(spaghetti, Text(started, "recipeId"));
    }
}
