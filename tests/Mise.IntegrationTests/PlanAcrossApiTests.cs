using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>PlanMealAcrossDays: one meal on several days, cooked once (then leftovers), each time, or from the freezer.</summary>
[Collection(MiseCollection.Name)]
public class PlanAcrossApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future fortnight, clear of the other plan tests' weeks.
    private static DateOnly FreshSaturday() => new DateOnly(2047, 1, 5).AddDays(14 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> RecipeAsync(HttpClient parent, string title, bool batchable = false) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title, servings = 2, batchable,
            ingredients = new[] { new { name = $"pasta{title[^8..]}", quantity = 200.0, unit = "g" } },
        }, Ct)), "id");

    private static object Dinners(params DateOnly[] days) => days.Select(d => new { date = D(d), slot = "MEAL_SLOT_DINNER" }).ToArray();

    private static Task<HttpResponseMessage> AcrossAsync(HttpClient client, object request) =>
        client.PostAsJsonAsync("/v1/meal-entries:planAcross", request, Ct);

    private static async Task<JsonArray> EntriesAsync(HttpClient client, DateOnly week) =>
        (await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}", Ct)))["entries"]?.AsArray() ?? [];

    private static async Task<double?> GramsAsync(HttpClient client, DateOnly week, string key)
    {
        var list = await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct));
        var item = list["items"]?.AsArray().FirstOrDefault(i => Text(i!, "key") == key);
        if (item is null) return null;
        var amount = Assert.Single(item["amounts"]!.AsArray())!;
        var quantity = amount["quantity"]!.GetValue<double>();
        return Text(amount, "unit") == "kg" ? quantity * 1000 : quantity;
    }

    private static List<string> Kinds(JsonNode response) =>
        response["entries"]!.AsArray().Select(e => Text(e!, "kind")).ToList();

    [Fact]
    public async Task Cook_once_plans_the_first_night_and_leftovers_after_it_bought_for_once()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Bake {tag}");

        var planned = await ReadAsync(await AcrossAsync(parent, new
        {
            recipeId = recipe, cooking = "BATCH_COOKING_COOK_ONCE", servings = 2,
            days = Dinners(saturday.AddDays(3), saturday.AddDays(1), saturday.AddDays(2)),
        }));

        Assert.Equal(["MEAL_KIND_RECIPE", "MEAL_KIND_LEFTOVERS", "MEAL_KIND_LEFTOVERS"], Kinds(planned));
        Assert.Equal("BATCH_COOKING_COOK_ONCE", Text(planned, "cooking"));
        Assert.Equal(6, planned["cookServings"]!.GetValue<int>());
        var entries = planned["entries"]!.AsArray();
        Assert.Equal(D(saturday.AddDays(1)), Text(entries[0]!, "date"));
        Assert.All(entries.Skip(1), e => Assert.Equal(Text(entries[0]!, "id"), Text(e!, "leftoversOfEntryId")));
        // One shopping line, scaled to all three nights: 200 g for 2, cooked once for 6.
        Assert.Equal(600, await GramsAsync(parent, saturday, $"pasta{tag}"));
        Assert.Equal(3, (await EntriesAsync(parent, saturday)).Count(e => Text(e!, "recipeTitle").EndsWith(tag, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Cook_each_time_plans_a_recipe_meal_on_every_day()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Salad {tag}", batchable: true);

        var planned = await ReadAsync(await AcrossAsync(parent, new
        {
            recipeId = recipe, cooking = "BATCH_COOKING_EACH_TIME", servings = 2,
            days = Dinners(saturday.AddDays(1), saturday.AddDays(2)),
        }));

        Assert.Equal(["MEAL_KIND_RECIPE", "MEAL_KIND_RECIPE"], Kinds(planned));
        Assert.Equal(0, planned["cookServings"]?.GetValue<int>() ?? 0);
        Assert.Equal(400, await GramsAsync(parent, saturday, $"pasta{tag}"));
    }

    [Fact]
    public async Task Unspecified_cooking_follows_the_recipe_batchable_flag()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var batch = await RecipeAsync(parent, $"Chilli {Tag()}", batchable: true);
        var fresh = await RecipeAsync(parent, $"Stir fry {Tag()}");

        var once = await ReadAsync(await AcrossAsync(parent, new { recipeId = batch, days = Dinners(saturday.AddDays(1), saturday.AddDays(2)) }));
        var each = await ReadAsync(await AcrossAsync(parent, new
        {
            recipeId = fresh, days = new[] { new { date = D(saturday.AddDays(1)), slot = "MEAL_SLOT_LUNCH" }, new { date = D(saturday.AddDays(2)), slot = "MEAL_SLOT_LUNCH" } },
        }));

        Assert.Equal(["MEAL_KIND_RECIPE", "MEAL_KIND_LEFTOVERS"], Kinds(once));
        Assert.Equal(["MEAL_KIND_RECIPE", "MEAL_KIND_RECIPE"], Kinds(each));
        Assert.Equal("BATCH_COOKING_EACH_TIME", Text(each, "cooking"));
    }

    [Fact]
    public async Task Cook_once_past_three_days_is_flagged_and_its_source_cannot_be_removed()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RecipeAsync(parent, $"Pasta bake {Tag()}");
        var monday = saturday.AddDays(2);
        var lunches = Enumerable.Range(0, 5).Select(i => new { date = D(monday.AddDays(i)), slot = "MEAL_SLOT_LUNCH" }).ToArray();

        var planned = await ReadAsync(await AcrossAsync(parent, new { recipeId = recipe, cooking = "BATCH_COOKING_COOK_ONCE", servings = 1, days = lunches }));

        var entries = planned["entries"]!.AsArray();
        Assert.Equal([false, false, false, false, true], entries.Select(e => e!["leftoversPastFridge"]?.GetValue<bool>() ?? false));
        var delete = await parent.DeleteAsync($"/v1/meal-entries/{Text(entries[0]!, "id")}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Contains("leftovers come from this meal", await delete.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_refused_batch_plans_nothing()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RecipeAsync(parent, $"Curry {Tag()}");

        // Seven days on is past the leftovers limit: nothing of it is planned.
        var tooFar = await AcrossAsync(parent, new { recipeId = recipe, cooking = "BATCH_COOKING_COOK_ONCE", days = Dinners(saturday, saturday.AddDays(1), saturday.AddDays(7)) });
        var sameDay = await AcrossAsync(parent, new
        {
            recipeId = recipe, cooking = "BATCH_COOKING_COOK_ONCE",
            days = new[] { new { date = D(saturday), slot = "MEAL_SLOT_LUNCH" }, new { date = D(saturday), slot = "MEAL_SLOT_DINNER" } },
        });
        var none = await AcrossAsync(parent, new { recipeId = recipe, days = Array.Empty<object>() });
        var both = await AcrossAsync(parent, new { recipeId = recipe, freezerBatchId = Guid.NewGuid().ToString(), days = Dinners(saturday) });

        Assert.Equal(HttpStatusCode.BadRequest, tooFar.StatusCode);
        Assert.Contains("up to 6 days", await tooFar.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, sameDay.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, both.StatusCode);
        Assert.Empty(await EntriesAsync(parent, saturday));
        Assert.Empty(await EntriesAsync(parent, saturday.AddDays(7)));
    }

    [Fact]
    public async Task A_freezer_batch_comes_out_each_day_and_is_refused_whole_when_it_runs_out()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var name = $"Lasagne {Tag()}";
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name, portions = 4, frozenOn = "2026-10-03" }, Ct)), "id");

        var short3 = await AcrossAsync(parent, new { freezerBatchId = batch, servings = 2, days = Dinners(saturday, saturday.AddDays(1), saturday.AddDays(2)) });

        Assert.Equal(HttpStatusCode.BadRequest, short3.StatusCode);
        Assert.Contains($"Only 4 portions of {name} left — enough for 2 nights.", await short3.Content.ReadAsStringAsync(Ct));
        Assert.Empty(await EntriesAsync(parent, saturday));
        Assert.Equal(4, await PortionsAsync(parent, batch));

        var planned = await ReadAsync(await AcrossAsync(parent, new { freezerBatchId = batch, servings = 2, days = Dinners(saturday, saturday.AddDays(1)) }));

        Assert.Equal(["MEAL_KIND_FREEZER", "MEAL_KIND_FREEZER"], Kinds(planned));
        Assert.All(planned["entries"]!.AsArray(), e => Assert.Equal(2, e!["servings"]!.GetValue<int>()));
        Assert.Equal(0, await PortionsAsync(parent, batch));
    }

    private static async Task<int> PortionsAsync(HttpClient client, string batchId)
    {
        var batches = (await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct)))["batches"]!.AsArray();
        return batches.Single(b => Text(b!, "id") == batchId)!["portions"]?.GetValue<int>() ?? 0;
    }

    [Fact]
    public async Task Children_cannot_plan_across_days()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var recipe = await RecipeAsync(parent, $"Tacos {Tag()}");

        var response = await AcrossAsync(child, new { recipeId = recipe, days = Dinners(saturday, saturday.AddDays(1)) });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await EntriesAsync(parent, saturday));
    }

    [Fact]
    public async Task Picks_are_copied_to_every_day_cooked_each_time_and_a_freezer_meal_has_none()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var tag = Tag();
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Tray bake {tag}", servings = 2,
            ingredients = new object[]
            {
                new { name = $"chicken{tag}", quantity = 500.0, unit = "g" },
                new { name = $"pumpkin{tag}", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = $"carrots{tag}", quantity = 2.0, unit = "", pickGroup = "Vegetables", pickedByDefault = false },
            },
        }, Ct)), "id");

        var planned = await ReadAsync(await AcrossAsync(parent, new
        {
            recipeId = recipe, cooking = "BATCH_COOKING_EACH_TIME", servings = 2,
            days = Dinners(saturday.AddDays(1), saturday.AddDays(2)),
            picks = new { names = new[] { $"Carrots{tag}" } },
        }));
        Assert.All(planned["entries"]!.AsArray(), e => Assert.Equal([$"Carrots{tag}"], e!["picks"]!["names"]!.AsArray().Select(n => n!.GetValue<string>())));
        // Bought as picked: carrots twice, no pumpkin.
        Assert.Null(await GramsAsync(parent, saturday, $"pumpkin{tag}"));

        // Left out: the recipe's defaults (no picks stored).
        var defaults = await ReadAsync(await AcrossAsync(parent, new { recipeId = recipe, cooking = "BATCH_COOKING_EACH_TIME", days = Dinners(saturday.AddDays(3), saturday.AddDays(4)) }));
        Assert.All(defaults["entries"]!.AsArray(), e => Assert.Null(e!["picks"]));

        // Checked before the batch is looked up, so no batch is needed (nor left in the freezer for other tests).
        var refused = await AcrossAsync(parent, new { freezerBatchId = Guid.NewGuid().ToString(), days = Dinners(saturday.AddDays(5)), picks = new { names = new[] { "x" } } });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("picks", await refused.Content.ReadAsStringAsync(Ct));
    }
}
