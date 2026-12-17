using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class MealPlanApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week so tests never see each other's entries.
    private static (string Saturday, string Sunday) FreshWeek()
    {
        var saturday = new DateOnly(2030, 1, 5).AddDays(7 * Interlocked.Increment(ref weekOffset));
        return (saturday.ToString("yyyy-MM-dd"), saturday.AddDays(1).ToString("yyyy-MM-dd"));
    }

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> CreateRecipeAsync(HttpClient parent, string title, int servings, params object[] ingredients)
    {
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title, servings, ingredients }, Ct));
        return created["id"]!.GetValue<string>();
    }

    private static async Task<JsonNode> AddAsync(HttpClient client, string date, string slot, string recipeId, int servings = 0, string status = "MEAL_ENTRY_STATUS_PLANNED") =>
        await ReadAsync(await client.PostAsJsonAsync("/v1/meal-entries", new { date, slot, recipeId, servings, status }, Ct));

    [Fact]
    public async Task Planned_meals_appear_in_their_week_whatever_day_is_asked_for()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (saturday, sunday) = FreshWeek();
        var recipe = await CreateRecipeAsync(parent, "Goulash", 4);

        var entry = await AddAsync(parent, sunday, "MEAL_SLOT_DINNER", recipe);
        Assert.Equal(4, entry["servings"]!.GetValue<int>()); // defaults to the recipe's servings
        Assert.Equal("Goulash", entry["recipeTitle"]!.GetValue<string>());

        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{sunday}", Ct));
        Assert.Equal(saturday, week["weekStart"]!.GetValue<string>());
        var only = Assert.Single(week["entries"]!.AsArray());
        Assert.Equal("MEAL_SLOT_DINNER", only!["slot"]!.GetValue<string>());
        Assert.Equal("MEAL_ENTRY_STATUS_PLANNED", only["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_child_can_see_and_vote_but_not_change_the_plan()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var (saturday, _) = FreshWeek();
        var recipe = await CreateRecipeAsync(parent, "Tacos", 4);
        var option = await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", recipe, status: "MEAL_ENTRY_STATUS_CANDIDATE");
        var id = option["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.OK, (await child.GetAsync($"/v1/weeks/{saturday}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PostAsJsonAsync($"/v1/meal-entries/{id}:choose", new { }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.DeleteAsync($"/v1/meal-entries/{id}", Ct)).StatusCode);

        var voted = await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{id}:vote", new { }, Ct));
        Assert.Equal(["Test Child"], voted["voterNames"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.True(voted["votedByMe"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Each_person_has_one_vote_per_slot_and_voting_again_withdraws_it()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var (saturday, sunday) = FreshWeek();
        var a = (await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", await CreateRecipeAsync(parent, "Pizza", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE"))["id"]!.GetValue<string>();
        var b = (await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", await CreateRecipeAsync(parent, "Curry", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE"))["id"]!.GetValue<string>();
        var otherDay = (await AddAsync(parent, sunday, "MEAL_SLOT_DINNER", await CreateRecipeAsync(parent, "Roast", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE"))["id"]!.GetValue<string>();

        await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{a}:vote", new { }, Ct));
        await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{otherDay}:vote", new { }, Ct));
        await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{b}:vote", new { }, Ct)); // moves the vote from a
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{b}:vote", new { }, Ct));

        var week = await ReadAsync(await child.GetAsync($"/v1/weeks/{saturday}", Ct));
        int Votes(string id) => week["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!["voterNames"]?.AsArray().Count ?? 0;
        Assert.Equal(0, Votes(a));
        Assert.Equal(2, Votes(b));
        Assert.Equal(1, Votes(otherDay)); // a different day keeps its own vote

        var withdrawn = await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{b}:vote", new { }, Ct));
        Assert.Equal(["Test Parent"], withdrawn["voterNames"]!.AsArray().Select(v => v!.GetValue<string>()));
    }

    [Fact]
    public async Task Choosing_an_option_plans_it_and_clears_the_other_options()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (saturday, _) = FreshWeek();
        var keep = await CreateRecipeAsync(parent, "Fish", 4);
        var a = (await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", keep, status: "MEAL_ENTRY_STATUS_CANDIDATE"))["id"]!.GetValue<string>();
        await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", await CreateRecipeAsync(parent, "Chips", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE");
        await AddAsync(parent, saturday, "MEAL_SLOT_LUNCH", await CreateRecipeAsync(parent, "Sandwich", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE");

        var chosen = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{a}:choose", new { }, Ct));
        Assert.Equal("MEAL_ENTRY_STATUS_PLANNED", chosen["status"]!.GetValue<string>());

        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct));
        var entries = week["entries"]!.AsArray();
        Assert.Equal(2, entries.Count); // the chosen dinner, and lunch's untouched option
        Assert.Contains(entries, e => e!["id"]!.GetValue<string>() == a);
        Assert.Contains(entries, e => e!["slot"]!.GetValue<string>() == "MEAL_SLOT_LUNCH");

        var again = await parent.PostAsJsonAsync($"/v1/meal-entries/{a}:choose", new { }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode); // FAILED_PRECONDITION
    }

    [Fact]
    public async Task The_shopping_list_combines_planned_meals_and_remembers_the_pantry()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var (saturday, sunday) = FreshWeek();
        var pie = await CreateRecipeAsync(parent, "Pie", 4, new { name = "butter", quantity = 200.0, unit = "g" }, new { name = "salt" });
        var cake = await CreateRecipeAsync(parent, "Cake", 4, new { name = "Butter", quantity = 100.0, unit = "g" });
        var skipped = await CreateRecipeAsync(parent, "Trifle", 4, new { name = "custard", quantity = 1.0, unit = "l" });
        await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", pie, servings: 8);
        await AddAsync(parent, sunday, "MEAL_SLOT_DINNER", cake);
        await AddAsync(parent, sunday, "MEAL_SLOT_LUNCH", skipped, status: "MEAL_ENTRY_STATUS_CANDIDATE"); // options don't count

        var list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{sunday}/shopping-list", Ct));
        var items = list["items"]!.AsArray();
        Assert.Equal(["butter", "salt"], items.Select(i => i!["key"]!.GetValue<string>()));
        var butter = items[0]!;
        Assert.Equal(500, butter["amounts"]![0]!["quantity"]!.GetValue<double>());
        Assert.True(items[1]!["hasUnquantified"]!.GetValue<bool>());

        // Anyone in the household can tick off what's in the pantry; it's remembered per week.
        Assert.Equal(HttpStatusCode.OK, (await child.PostAsJsonAsync($"/v1/weeks/{saturday}/shopping-list:check", new { key = "salt", @checked = true }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await child.PostAsJsonAsync($"/v1/weeks/{saturday}/shopping-list:check", new { key = "salt", @checked = true }, Ct)).StatusCode);
        var after = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct));
        Assert.True(after["items"]!.AsArray().Single(i => i!["key"]!.GetValue<string>() == "salt")!["checked"]!.GetValue<bool>());

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{saturday}/shopping-list:check", new { key = "salt", @checked = false }, Ct));
        var unticked = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct));
        Assert.False(unticked["items"]!.AsArray().Single(i => i!["key"]!.GetValue<string>() == "salt")!["checked"]?.GetValue<bool>() ?? false);
    }

    [Fact]
    public async Task Deleting_a_recipe_takes_it_off_the_plan()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (saturday, _) = FreshWeek();
        var recipe = await CreateRecipeAsync(parent, "Short-lived", 4);
        await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", recipe);

        await ReadAsync(await parent.DeleteAsync($"/v1/recipes/{recipe}", Ct));

        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct));
        Assert.Empty(week["entries"]?.AsArray() ?? []);
    }

    [Theory]
    [InlineData("2030-02-30", "MEAL_SLOT_DINNER", "date")]
    [InlineData("2030-02-02", "MEAL_SLOT_UNSPECIFIED", "slot")]
    public async Task Bad_entries_are_rejected_per_field(string date, string slot, string field)
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = await CreateRecipeAsync(parent, "Valid", 4);

        var response = await parent.PostAsJsonAsync("/v1/meal-entries", new { date, slot, recipeId = recipe }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"field\":\"{field}\"", (await response.Content.ReadAsStringAsync(Ct)).Replace(" ", ""));
    }

    [Fact]
    public async Task Unknown_recipes_and_weeks_are_rejected()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var unknownRecipe = await parent.PostAsJsonAsync("/v1/meal-entries", new { date = "2030-02-02", slot = "MEAL_SLOT_DINNER", recipeId = Guid.NewGuid() }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, unknownRecipe.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.GetAsync("/v1/weeks/not-a-date", Ct)).StatusCode);
    }
}
