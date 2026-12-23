using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>A planned roast's weight and doneness (<c>:roast</c>, <c>weight_grams</c> and <c>doneness</c> on create), over
/// REST, and a roast dish with its weight cooked with its meal (GetCookPlan, StartCookSession).</summary>
[Collection(MiseCollection.Name)]
public class MealRoastApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week so tests never see each other's entries.
    private static string FreshSaturday() => new DateOnly(2081, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static int Grams(JsonNode entry) => entry["weightGrams"]?.GetValue<int>() ?? 0;

    private static string Doneness(JsonNode entry) => entry["doneness"]?.GetValue<string>() ?? "DONENESS_UNSPECIFIED";

    /// <summary>A rib eye roast on the seeded guide: bench, oven, rest.</summary>
    private static async Task<string> RoastRecipeAsync(HttpClient parent, string title = "Rib eye")
    {
        var profiles = (await ReadAsync(await parent.GetAsync("/v1/roast-profiles", Ct)))["profiles"]!.AsArray();
        var ribEye = Text(profiles.First(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye"))!, "id");
        return Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"{title} {Tag()}",
            servings = 6,
            roastProfileId = ribEye,
            ingredients = new object[] { new { name = "rolled rib eye", quantity = 2.0, unit = "kg" } },
            method = new object[]
            {
                new { text = "Out of the fridge", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_BENCH" } },
                new { text = "Into the oven", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_OVEN" } },
                new { text = "Carve and serve" },
            },
        }, Ct)), "id");
    }

    private static async Task<string> PlainRecipeAsync(HttpClient parent, string title = "Gravy") =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"{title} {Tag()}",
            servings = 4,
            ingredients = new object[] { new { name = "stock", quantity = 500.0, unit = "ml" } },
            method = new object[] { new { text = "Simmer it.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 10 } } },
        }, Ct)), "id");

    private static async Task<JsonNode> PlanAsync(HttpClient parent, string date, string recipeId, object? extra = null)
    {
        var body = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(new { date, slot = "MEAL_SLOT_DINNER", recipeId, servings = 6 }))!.AsObject();
        if (extra is not null)
        {
            foreach (var (k, v) in JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(extra))!.AsObject()) body[k] = v?.DeepClone();
        }

        return await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", body, Ct));
    }

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string id, int weightGrams, string? doneness = null) =>
        client.PostAsJsonAsync($"/v1/meal-entries/{id}:roast", new { weightGrams, doneness }, Ct);

    private static async Task<JsonNode> EntryAsync(HttpClient client, string week, string id) =>
        (await ReadAsync(await client.GetAsync($"/v1/weeks/{week}", Ct)))["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!;

    [Fact]
    public async Task A_roast_weight_is_set_kept_on_the_week_and_cleared()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var id = Text(await PlanAsync(parent, saturday, await RoastRecipeAsync(parent)), "id");

        var set = await ReadAsync(await SetAsync(parent, id, 2900, "DONENESS_MEDIUM"));
        Assert.Equal((2900, "DONENESS_MEDIUM"), (Grams(set), Doneness(set)));
        var week = await EntryAsync(parent, saturday, id);
        Assert.Equal((2900, "DONENESS_MEDIUM"), (Grams(week), Doneness(week)));

        // Unspecified is the guide's default, kept as unspecified.
        Assert.Equal((2500, "DONENESS_UNSPECIFIED"), (Grams(await ReadAsync(await SetAsync(parent, id, 2500))), Doneness(await EntryAsync(parent, saturday, id))));

        var cleared = await ReadAsync(await SetAsync(parent, id, 0, "DONENESS_RARE"));
        Assert.Equal((0, "DONENESS_UNSPECIFIED"), (Grams(cleared), Doneness(cleared)));
        Assert.Equal(0, Grams(await EntryAsync(parent, saturday, id)));
    }

    [Fact]
    public async Task A_roast_can_be_planned_with_its_weight()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RoastRecipeAsync(parent);
        var meal = await PlanAsync(parent, saturday, recipe, new { weightGrams = 1800, doneness = "DONENESS_RARE" });
        Assert.Equal((1800, "DONENESS_RARE"), (Grams(meal), Doneness(meal)));

        var tooHeavy = await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = recipe, weightGrams = 20000 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooHeavy.StatusCode);
        Assert.Contains("weight_grams", await tooHeavy.Content.ReadAsStringAsync(Ct));
        var notARoast = await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = await PlainRecipeAsync(parent), weightGrams = 1500 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, notARoast.StatusCode);
        Assert.Contains("Only a recipe with a roast guide or a per-kg step has a weight.", await notARoast.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData(99, null, "weight_grams", "Weigh it between 0.1 and 15 kg.")]
    [InlineData(15001, null, "weight_grams", "Weigh it between 0.1 and 15 kg.")]
    [InlineData(-5, null, "weight_grams", "Weigh it between 0.1 and 15 kg.")]
    [InlineData(2000, "DONENESS_MEDIUM_WELL", "doneness", "This guide covers")]
    public async Task A_weight_out_of_range_or_a_doneness_the_guide_lacks_is_refused(int grams, string? doneness, string field, string message)
    {
        var parent = await fixture.ApiClientAsync("parent");
        var id = Text(await PlanAsync(parent, FreshSaturday(), await RoastRecipeAsync(parent)), "id");

        var refused = await SetAsync(parent, id, grams, doneness);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Contains(field, body);
        Assert.Contains(message, body);
    }

    [Fact]
    public async Task A_meal_that_needs_no_weight_is_refused_one()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var id = Text(await PlanAsync(parent, FreshSaturday(), await PlainRecipeAsync(parent)), "id");

        var refused = await SetAsync(parent, id, 1500);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("weight_grams", await refused.Content.ReadAsStringAsync(Ct));
        // Clearing is always fine.
        Assert.Equal(0, Grams(await ReadAsync(await SetAsync(parent, id, 0))));
    }

    [Fact]
    public async Task A_child_may_set_it_and_nobody_signed_in_may_not()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var id = Text(await PlanAsync(parent, FreshSaturday(), await RoastRecipeAsync(parent)), "id");

        Assert.Equal(3100, Grams(await ReadAsync(await SetAsync(child, id, 3100))));

        var nobody = await fixture.ApiClientAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetAsync(nobody, id, 2000)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SetAsync(parent, Guid.NewGuid().ToString(), 2000)).StatusCode);
    }

    [Fact]
    public async Task It_is_refused_once_the_meal_is_cooked_or_skipped()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RoastRecipeAsync(parent);
        var cooked = Text(await PlanAsync(parent, saturday, recipe), "id");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{cooked}:cook", new { }, Ct));
        var skipped = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = recipe }, Ct)), "id");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{skipped}:skip", new { reason = "Out" }, Ct));

        foreach (var id in new[] { cooked, skipped })
        {
            var refused = await SetAsync(parent, id, 2000);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode); // FAILED_PRECONDITION
            Assert.Contains(id == cooked ? "already cooked" : "skipped", await refused.Content.ReadAsStringAsync(Ct));
        }
    }

    [Fact]
    public async Task A_dishs_weight_is_its_own_and_a_weighed_roast_dish_is_cooked_with_its_meal()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var gravy = await PlainRecipeAsync(parent);
        var main = Text(await PlanAsync(parent, saturday, gravy), "id");
        var roastRecipe = await RoastRecipeAsync(parent, "Rib eye dish");
        var dish = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { recipeId = roastRecipe, withEntryId = main }, Ct)), "id");

        // Not yet weighed: left out of the meal's plan.
        var before = await ReadAsync(await parent.GetAsync($"/v1/recipes/{gravy}/cook-plan?mealEntryId={main}&serveTime={saturday}T08:30:00Z", Ct));
        Assert.StartsWith("Rib eye dish", before["leftOut"]![0]!.GetValue<string>());
        Assert.Null(before["dishes"]?.AsArray().FirstOrDefault()); // the gravy by itself

        var set = await ReadAsync(await SetAsync(parent, dish, 2600, "DONENESS_RARE"));
        Assert.Equal(dish, Text(set, "id"));
        Assert.Equal(0, Grams(await EntryAsync(parent, saturday, main)));

        var plan = await ReadAsync(await parent.GetAsync($"/v1/recipes/{gravy}/cook-plan?mealEntryId={main}&serveTime={saturday}T08:30:00Z", Ct));
        Assert.Null(plan["leftOut"]?.AsArray().FirstOrDefault());
        Assert.Equal([gravy, roastRecipe], plan["dishes"]!.AsArray().Select(d => Text(d!, "recipeId")));
        // The roast's bench step starts the meal: the rib eye's own plan at 2.6 kg, rare.
        var alone = await ReadAsync(await parent.GetAsync($"/v1/recipes/{roastRecipe}/cook-plan?weightGrams=2600&doneness=DONENESS_RARE&serveTime={saturday}T08:30:00Z", Ct));
        Assert.Equal(Text(alone, "startTime"), Text(plan, "startTime"));
        Assert.Contains(plan["steps"]!.AsArray(), s => Text(s!, "text") == "Into the oven" && s!["minutes"]!.GetValue<int>() == alone["steps"]![1]!["minutes"]!.GetValue<int>());
        Assert.Contains(plan["heat"]!.AsArray(), h => Text(h!, "appliance") == "APPLIANCE_OVEN" && Text(h!, "dish").StartsWith("Rib eye dish"));

        // A cook of the whole meal keeps the dish's weight, fixed at the start.
        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = main, serveTime = $"{saturday}T08:30:00Z" }, Ct));
        Assert.Equal(2, session["plan"]!["dishes"]!.AsArray().Count);
        Assert.Equal(Text(alone, "startTime"), Text(session["plan"]!, "startTime"));
        await ReadAsync(await SetAsync(parent, dish, 1200, "DONENESS_RARE"));
        var again = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{Text(session, "id")}", Ct));
        Assert.Equal(Text(alone, "startTime"), Text(again["plan"]!, "startTime"));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{Text(session, "id")}:finish", new { }, Ct));
    }

    [Fact]
    public async Task Planning_and_starting_the_meal_without_a_weight_use_the_one_kept_on_it()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RoastRecipeAsync(parent);
        var meal = Text(await PlanAsync(parent, saturday, recipe), "id");
        var serve = $"{saturday}T08:30:00Z";

        // Nothing kept: it still asks.
        var unweighed = await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = meal, serveTime = serve }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unweighed.StatusCode);
        Assert.Contains("weight_grams", await unweighed.Content.ReadAsStringAsync(Ct));

        await ReadAsync(await SetAsync(parent, meal, 2900, "DONENESS_MEDIUM"));
        var url = $"/v1/recipes/{recipe}/cook-plan?mealEntryId={meal}&serveTime={serve}";
        var kept = await ReadAsync(await parent.GetAsync(url, Ct));
        Assert.Equal((2900, "DONENESS_MEDIUM"), (Grams(kept), Doneness(kept)));
        // One given wins, and so does a doneness given alone.
        Assert.Equal(2000, Grams(await ReadAsync(await parent.GetAsync($"{url}&weightGrams=2000", Ct))));
        var rare = await ReadAsync(await parent.GetAsync($"{url}&doneness=DONENESS_RARE", Ct));
        Assert.Equal((2900, "DONENESS_RARE"), (Grams(rare), Doneness(rare)));

        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new { mealEntryId = meal, serveTime = serve }, Ct));
        Assert.Equal((2900, "DONENESS_MEDIUM"), (Grams(session["plan"]!), Doneness(session["plan"]!)));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{Text(session, "id")}:finish", new { }, Ct));
    }
}
