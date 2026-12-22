using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>
/// <c>extra_dishes</c>: recipes cooked with another though no planned meal serves them together (the start sheet's "Cook with…").
/// GetCookPlan merges them; StartCookSession stores them as the session's dishes, re-planned on every read; finishing still works.
/// </summary>
[Collection(MiseCollection.Name)]
public class CookWithApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode node, string name) => node[name]!.GetValue<string>();

    private static async Task<string> RoastAsync(HttpClient parent, string title)
    {
        var profiles = (await ReadAsync(await parent.GetAsync("/v1/roast-profiles", Ct)))["profiles"]!.AsArray();
        var ribEye = Text(profiles.First(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye"))!, "id");
        return Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"{title} {Tag()}", servings = 6, roastProfileId = ribEye,
            ingredients = new object[] { new { name = "rolled rib eye", quantity = 2.0, unit = "kg" } },
            method = new object[]
            {
                new { text = "Out of the fridge", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_BENCH" } },
                new { text = "Into the oven", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_OVEN" } },
                new { text = "Carve and serve" },
            },
        }, Ct)), "id");
    }

    private static async Task<string> VegetablesAsync(HttpClient parent) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Roast vegetables {Tag()}", servings = 6,
            ingredients = new object[]
            {
                new { quantity = 2, unit = "tbsp", name = "olive oil" },
                new { quantity = 800, unit = "g", name = "pumpkin", pickGroup = "Vegetables", pickedByDefault = true },
                new { quantity = 3, unit = "", name = "carrots", pickGroup = "Vegetables", pickedByDefault = true },
            },
            method = new object[] { new { text = "Roast the vegetables.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 45 } } },
        }, Ct)), "id");

    private static async Task<string> GravyAsync(HttpClient parent) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Gravy {Tag()}", servings = 4,
            ingredients = new object[] { new { name = "stock", quantity = 500.0, unit = "ml" } },
            method = new object[] { new { text = "Simmer the gravy.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 10 } } },
        }, Ct)), "id");

    private static string[] Steps(JsonNode plan) => [.. plan["steps"]!.AsArray().Select(s => s!["text"]!.GetValue<string>())];
    private static string[] Ingredients(JsonNode plan) => [.. plan["ingredients"]!.AsArray().Select(i => i!["name"]!.GetValue<string>())];
    private static string[] Dishes(JsonNode plan) => [.. plan["dishes"]!.AsArray().Select(d => d!["recipeId"]!.GetValue<string>())];

    private static string Serve() => DateTimeOffset.UtcNow.AddDays(2).ToString("yyyy-MM-dd'T'08:30:00'Z'");

    [Fact]
    public async Task The_cook_plan_merges_the_dishes_asked_for_with_their_picks_and_a_roasts_own_weight()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (beef, veg, gravy, lamb) = (await RoastAsync(parent, "Rib eye"), await VegetablesAsync(parent), await GravyAsync(parent), await RoastAsync(parent, "Second roast"));

        var plan = await ReadAsync(await parent.PostAsJsonAsync($"/v1/recipes/{beef}/cook-plan", new
        {
            servings = 6, weightGrams = 2000, serveTime = Serve(),
            extraDishes = new object[]
            {
                new { recipeId = veg, picks = new { names = new[] { "carrots" } } },
                new { recipeId = gravy },
                new { recipeId = lamb, weightGrams = 1500, doneness = "DONENESS_MEDIUM" },
            },
        }, Ct));

        Assert.Equal([beef, veg, gravy, lamb], Dishes(plan));
        Assert.Contains("Roast the vegetables.", Steps(plan));
        Assert.Contains("Simmer the gravy.", Steps(plan));
        Assert.Equal(2, Steps(plan).Count(s => s == "Into the oven")); // both roasts
        Assert.DoesNotContain("pumpkin", Ingredients(plan)); // unticked
        Assert.Contains("carrots", Ingredients(plan));
        // All ready together: the last step of every dish ends by the serve time, one list in clock order.
        var starts = plan["steps"]!.AsArray().Select(s => DateTimeOffset.Parse(s!["startTime"]!.GetValue<string>())).ToList();
        Assert.Equal(starts.Order(), starts);
    }

    [Fact]
    public async Task Extra_dishes_are_checked()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (beef, veg, lamb) = (await GravyAsync(parent), await VegetablesAsync(parent), await RoastAsync(parent, "Lamb"));

        async Task<string> RefusedAsync(object[] extra)
        {
            var response = await parent.PostAsJsonAsync($"/v1/recipes/{beef}/cook-plan", new { servings = 4, extraDishes = extra }, Ct);
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, text);
            return text;
        }

        Assert.Contains("can't find", await RefusedAsync([new { recipeId = Guid.NewGuid().ToString() }]));
        Assert.Contains("being cooked", await RefusedAsync([new { recipeId = beef }]));
        Assert.Contains("in twice", await RefusedAsync([new { recipeId = veg }, new { recipeId = veg }]));
        Assert.Contains("between 0.1 and 15 kg", await RefusedAsync([new { recipeId = lamb }]));
        Assert.Contains("at most 10", await RefusedAsync([.. Enumerable.Range(0, 11).Select(_ => new { recipeId = veg })]));
        Assert.Contains("extra_dishes", await RefusedAsync([new { recipeId = "nonsense" }]));

        // The same rules starting a cook.
        var start = await parent.PostAsJsonAsync("/v1/cook-sessions", new { recipeId = beef, servings = 4, extraDishes = new[] { new { recipeId = lamb } } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, start.StatusCode);
    }

    [Fact]
    public async Task A_cook_stores_its_extra_dishes_re_plans_them_on_every_read_and_finishes_with_no_meal()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (beef, veg, gravy) = (await RoastAsync(parent, "Rib eye"), await VegetablesAsync(parent), await GravyAsync(parent));

        var session = await ReadAsync(await parent.PostAsJsonAsync("/v1/cook-sessions", new
        {
            recipeId = beef, servings = 6, weightGrams = 2000, serveTime = Serve(),
            extraDishes = new object[] { new { recipeId = veg, picks = new { names = new[] { "pumpkin" } } }, new { recipeId = gravy } },
        }, Ct));
        var id = Text(session, "id");
        Assert.Equal("", session["mealEntryId"]?.GetValue<string>() ?? "");
        Assert.Equal([beef, veg, gravy], Dishes(session["plan"]!));
        Assert.DoesNotContain("carrots", Ingredients(session["plan"]!));

        // A change to a dish's recipe shows on the next read: the session keeps inputs, not a plan.
        var gravyRecipe = await ReadAsync(await parent.GetAsync($"/v1/recipes/{gravy}", Ct));
        gravyRecipe["method"] = new JsonArray(new JsonObject { ["text"] = "Whisk the gravy.", ["timing"] = new JsonObject { ["kind"] = "STEP_TIMING_KIND_FIXED", ["minutes"] = 5 } });
        gravyRecipe.AsObject().Remove("steps");
        await ReadAsync(await parent.PutAsJsonAsync($"/v1/recipes/{gravy}", gravyRecipe, Ct));
        var again = await ReadAsync(await parent.GetAsync($"/v1/cook-sessions/{id}", Ct));
        Assert.Equal([beef, veg, gravy], Dishes(again["plan"]!));
        Assert.Contains("Whisk the gravy.", Steps(again["plan"]!));
        Assert.Contains("Roast the vegetables.", Steps(again["plan"]!));
        Assert.DoesNotContain("carrots", Ingredients(again["plan"]!));

        // No meal to mark cooked: finishing just finishes.
        var finished = await ReadAsync(await parent.PostAsJsonAsync($"/v1/cook-sessions/{id}:finish", new { markCooked = true }, Ct));
        Assert.Equal("COOK_SESSION_STATE_FINISHED", Text(finished, "state"));
        Assert.False(finished["markedCooked"]?.GetValue<bool>() ?? false);
    }
}
