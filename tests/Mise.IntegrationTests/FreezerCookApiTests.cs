using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>Cooking just for the freezer (a bulk cook nobody eats), and extra to freeze set on a planned meal.</summary>
[Collection(MiseCollection.Name)]
public class FreezerCookApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test plans in its own far-future week, clear of the other plan tests' weeks.
    private static DateOnly FreshSaturday() => new DateOnly(2043, 1, 3).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode? node, string name) => node?[name]?.GetValue<int>() ?? 0;

    private static bool Bool(JsonNode? node, string name) => node?[name]?.GetValue<bool>() ?? false;

    private static List<string> Ids(JsonNode node, string name) => (node[name]?.AsArray() ?? []).Select(i => i!.GetValue<string>()).ToList();

    private static async Task<(string Recipe, string Mince)> RecipeAsync(HttpClient parent)
    {
        var mince = $"mince{Tag()}";
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Lasagne {Tag()}", servings = 4, ingredients = new[] { new { name = mince, quantity = 400.0, unit = "g" } } }, Ct)), "id");
        return (recipe, mince);
    }

    private static async Task<JsonNode> ListAsync(HttpClient client, DateOnly week) =>
        await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct));

    private static double Grams(JsonNode list, string key) =>
        list["items"]!.AsArray().Single(i => Text(i, "key") == key)!["amounts"]![0]!["quantity"]!.GetValue<double>();

    [Fact]
    public async Task A_freezer_cook_feeds_nobody_buys_for_its_portions_and_leaves_the_slots_dinner_to_everyone()
    {
        var parent = await fixture.ApiClientAsync("parent");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/people", new { name = "Fen" + Tag(), role = "HOUSEHOLD_ROLE_CHILD", portion = 1 }, Ct));
        var saturday = FreshSaturday();
        var (lasagne, mince) = await RecipeAsync(parent);
        var (dinnerRecipe, _) = await RecipeAsync(parent);

        var bulk = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(2)), slot = "MEAL_SLOT_DINNER", recipeId = lasagne, freezerCook = true, extraToFreeze = 8 }, Ct));
        var dinner = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(2)), slot = "MEAL_SLOT_DINNER", recipeId = dinnerRecipe }, Ct));

        Assert.True(Bool(bulk, "freezerCook"));
        Assert.Equal(0, Int(bulk, "servings"));
        Assert.Empty(Ids(bulk, "eatingIds"));
        Assert.NotEmpty(Ids(dinner, "eatingIds")); // the bulk cook, though first, doesn't take everyone

        var list = await ListAsync(parent, saturday);
        var meal = list["meals"]!.AsArray().Single(m => Text(m!["entry"], "id") == Text(bulk, "id"))!;
        Assert.Equal(8, Int(meal, "servingsToBuy"));
        Assert.Equal(800, Grams(list, mince)); // 400 g serves 4; 8 portions

        var cooked = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{Text(bulk, "id")}:cook", new { }, Ct));
        Assert.True(Bool(cooked, "cooked"));
        var batches = await ReadAsync(await parent.GetAsync("/v1/freezer-batches", Ct));
        Assert.Contains(batches["batches"]!.AsArray(), b => Text(b, "recipeId") == lasagne && Int(b, "portions") == 8);
    }

    [Theory]
    [InlineData(0, "extra_to_freeze")] // a freezer cook needs portions
    [InlineData(4, "eater_ids")] // nobody eats it
    public async Task A_freezer_cook_is_refused_without_portions_or_with_eaters(int extraToFreeze, string field)
    {
        var parent = await fixture.ApiClientAsync("parent");
        var person = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people", new { name = "Gus" + Tag(), role = "HOUSEHOLD_ROLE_CHILD", portion = 1 }, Ct)), "id");
        var (lasagne, _) = await RecipeAsync(parent);
        var eaterIds = field == "eater_ids" ? new[] { person } : [];

        var response = await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(FreshSaturday()), slot = "MEAL_SLOT_DINNER", recipeId = lasagne, freezerCook = true, extraToFreeze, eaterIds }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(field, await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Extra_to_freeze_is_set_on_a_planned_meal_and_the_list_buys_for_it()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var (recipe, mince) = await RecipeAsync(parent);
        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(3)), slot = "MEAL_SLOT_DINNER", recipeId = recipe, servings = 4 }, Ct));
        var id = Text(entry, "id");

        var updated = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:extraToFreeze", new { extraToFreeze = 4 }, Ct));

        Assert.Equal(4, Int(updated, "extraToFreeze"));
        Assert.Equal(4, Int(updated, "servings"));
        Assert.Equal(800, Grams(await ListAsync(parent, saturday), mince));

        var child = await fixture.ApiClientAsync("child");
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PostAsJsonAsync($"/v1/meal-entries/{id}:extraToFreeze", new { extraToFreeze = 1 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:extraToFreeze", new { extraToFreeze = 101 }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Extra_to_freeze_is_refused_on_a_meal_that_isnt_a_recipe()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Soup {Tag()}", portions = 6 }, Ct)), "id");
        var soup = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(FreshSaturday().AddDays(1)), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, servings = 2 }, Ct)), "id");

        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync($"/v1/meal-entries/{soup}:extraToFreeze", new { extraToFreeze = 2 }, Ct)).StatusCode);
    }
}
