using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;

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
        // Worked out from who's eating (the household is shared by every test, so compare with what it needs).
        Assert.Equal(entry["servingsNeeded"]?.GetValue<int>() ?? 0, entry["servings"]?.GetValue<int>() ?? 0);
        Assert.False(entry["servingsFixed"]?.GetValue<bool>() ?? false);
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
        var childName = (await ReadAsync(await child.PostAsJsonAsync("/v1/people:claim", new { }, Ct)))["name"]!.GetValue<string>();
        Assert.Equal([childName], voted["voterNames"]!.AsArray().Select(v => v!.GetValue<string>()));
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
        var parentName = (await ReadAsync(await parent.PostAsJsonAsync("/v1/people:claim", new { }, Ct)))["name"]!.GetValue<string>();
        Assert.Equal([parentName], withdrawn["voterNames"]!.AsArray().Select(v => v!.GetValue<string>()));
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
        await AddAsync(parent, sunday, "MEAL_SLOT_DINNER", cake, servings: 4);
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

    private static async Task<JsonNode> FreezeAsync(HttpClient parent, string name, int portions, string? recipeId = null, string? frozenOn = null) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name, portions, recipeId = recipeId ?? "", frozenOn = frozenOn ?? "" }, Ct));

    private static async Task<int> PortionsLeftAsync(HttpClient client, string batchId)
    {
        var list = await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct));
        var batch = list["batches"]!.AsArray().Single(b => b!["id"]!.GetValue<string>() == batchId)!;
        return batch["portions"]?.GetValue<int>() ?? 0;
    }

    [Fact]
    public async Task Planning_a_freezer_meal_takes_its_portions_and_removing_it_puts_them_back()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (saturday, sunday) = FreshWeek();
        var batch = (await FreezeAsync(parent, $"Lasagne {Guid.NewGuid():N}", 6))["id"]!.GetValue<string>();

        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, servings = 4 }, Ct));
        Assert.Equal(batch, entry["freezerBatchId"]!.GetValue<string>());
        Assert.StartsWith("Lasagne", entry["recipeTitle"]!.GetValue<string>());
        Assert.Equal(2, await PortionsLeftAsync(parent, batch));

        // Not enough left for another four: refused, nothing taken.
        var tooMany = await parent.PostAsJsonAsync("/v1/meal-entries", new { date = sunday, slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, servings = 4 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("Only 2 portions", await tooMany.Content.ReadAsStringAsync(Ct));
        Assert.Equal(2, await PortionsLeftAsync(parent, batch));

        // Freezer meals never reach the shopping list.
        var list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct));
        Assert.Empty(list["items"]?.AsArray() ?? []);

        await ReadAsync(await parent.DeleteAsync($"/v1/meal-entries/{entry["id"]!.GetValue<string>()}", Ct));
        Assert.Equal(6, await PortionsLeftAsync(parent, batch));
    }

    [Fact]
    public async Task A_freezer_option_takes_nothing_until_it_is_chosen()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var (saturday, _) = FreshWeek();
        var batch = (await FreezeAsync(parent, "Soup", 4))["id"]!.GetValue<string>();
        var option = (await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_LUNCH", freezerBatchId = batch, servings = 3, status = "MEAL_ENTRY_STATUS_CANDIDATE" }, Ct)))["id"]!.GetValue<string>();
        Assert.Equal(4, await PortionsLeftAsync(parent, batch));

        await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{option}:vote", new { }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{option}:choose", new { }, Ct));
        Assert.Equal(1, await PortionsLeftAsync(parent, batch));
    }

    [Fact]
    public async Task Cooking_extra_buys_for_it_and_puts_it_in_the_freezer()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (saturday, _) = FreshWeek();
        var title = $"Goulash {Guid.NewGuid():N}";
        var recipe = await CreateRecipeAsync(parent, title, 4, new { name = $"beef-{title}", quantity = 500.0, unit = "g" });
        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe, servings = 4, extraToFreeze = 4 }, Ct));
        var id = entry["id"]!.GetValue<string>();

        var list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct));
        var beef = list["items"]!.AsArray().Single(i => i!["key"]!.GetValue<string>() == $"beef-{title}".ToLowerInvariant())!;
        Assert.Equal(1, beef["amounts"]![0]!["quantity"]!.GetValue<double>()); // 500 g × (4 + 4) / 4 = 1 kg
        Assert.Equal("kg", beef["amounts"]![0]!["unit"]!.GetValue<string>());

        var cooked = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:cook", new { }, Ct));
        Assert.True(cooked["cooked"]!.GetValue<bool>());
        var freezer = await ReadAsync(await parent.GetAsync("/v1/freezer-batches", Ct));
        var batch = freezer["batches"]!.AsArray().Single(b => b!["name"]!.GetValue<string>() == title)!;
        Assert.Equal(4, batch["portions"]!.GetValue<int>());
        Assert.Equal(recipe, batch["recipeId"]!.GetValue<string>());
        Assert.Equal(saturday, batch["frozenOn"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:cook", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Children_can_see_the_freezer_but_not_change_it()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var batch = (await FreezeAsync(parent, "Chilli", 2))["id"]!.GetValue<string>();

        Assert.Equal(HttpStatusCode.OK, (await child.GetAsync("/v1/freezer-batches", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PostAsJsonAsync("/v1/freezer-batches", new { name = "x", portions = 1 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PutAsJsonAsync($"/v1/freezer-batches/{batch}", new { name = "x", portions = 9 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.DeleteAsync($"/v1/freezer-batches/{batch}", Ct)).StatusCode);
    }

    [Fact]
    public async Task The_freezer_lists_oldest_first_flags_old_stock_and_hides_empty_batches()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Guid.NewGuid().ToString("N")[..6];
        var old = await FreezeAsync(parent, $"Old {tag}", 2, frozenOn: "2020-01-01");
        var empty = await FreezeAsync(parent, $"Empty {tag}", 1);
        var emptied = empty.DeepClone();
        emptied["portions"] = 0;
        await ReadAsync(await parent.PutAsJsonAsync($"/v1/freezer-batches/{empty["id"]}", emptied, Ct));

        var list = (await ReadAsync(await parent.GetAsync("/v1/freezer-batches", Ct)))["batches"]!.AsArray();
        Assert.Equal(old["id"]!.GetValue<string>(), list[0]!["id"]!.GetValue<string>());
        Assert.True(list[0]!["stale"]!.GetValue<bool>());
        Assert.DoesNotContain(list, b => b!["name"]!.GetValue<string>() == $"Empty {tag}");

        var named = await FreezeAsync(parent, "", 2, recipeId: await CreateRecipeAsync(parent, $"Named {tag}", 4));
        Assert.Equal($"Named {tag}", named["name"]!.GetValue<string>()); // defaults to the recipe's title

        var bad = await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = "", portions = 0 }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var body = (await bad.Content.ReadAsStringAsync(Ct)).Replace(" ", "");
        Assert.Contains("\"field\":\"name\"", body);
        Assert.Contains("\"field\":\"portions\"", body);
    }

    private static List<string> Strings(JsonNode node, string name) =>
        node[name]?.AsArray().Select(v => v!.GetValue<string>()).ToList() ?? [];

    [Fact]
    public async Task A_vote_records_who_voted_as_a_person()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child", $"Kid{Guid.NewGuid():N}"[..11]);
        var (saturday, _) = FreshWeek();
        var id = (await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", await CreateRecipeAsync(parent, "Laksa", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE"))["id"]!.GetValue<string>();

        var voted = await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{id}:vote", new { }, Ct));
        var me = await ReadAsync(await child.PostAsJsonAsync("/v1/people:claim", new { }, Ct));
        var personId = me["id"]!.GetValue<string>();
        Assert.Equal([personId], Strings(voted, "voterIds"));
        Assert.Equal([me["name"]!.GetValue<string>()], Strings(voted, "voterNames"));

        var renamed = $"Ren{Guid.NewGuid():N}"[..11];
        await ReadAsync(await parent.PutAsJsonAsync($"/v1/people/{personId}", new { name = renamed, role = "HOUSEHOLD_ROLE_CHILD", portion = 0.75 }, Ct));
        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct));
        var entry = week["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!;
        Assert.Equal([renamed], Strings(entry, "voterNames"));
        Assert.Equal([personId], Strings(entry, "voterIds"));
    }

    [Fact]
    public async Task Earlier_votes_link_when_their_sign_in_is_claimed()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (saturday, _) = FreshWeek();
        var id = (await AddAsync(parent, saturday, "MEAL_SLOT_DINNER", await CreateRecipeAsync(parent, "Dal", 4), status: "MEAL_ENTRY_STATUS_CANDIDATE"))["id"]!.GetValue<string>();
        var subject = $"Old{Guid.NewGuid():N}"[..11];
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Mise.Server.Data.MiseDbContext>();
            db.MealVotes.Add(new Mise.Server.Data.MealVoteEntity { EntryId = Guid.Parse(id), VoterSubject = subject, VoterName = subject, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        }

        var before = (await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct)))["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!;
        Assert.Equal([""], Strings(before, "voterIds"));

        var claimed = await ReadAsync(await (await fixture.ApiClientAsync("parent", subject)).PostAsJsonAsync("/v1/people:claim", new { }, Ct));
        var after = (await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct)))["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!;
        Assert.Equal([claimed["id"]!.GetValue<string>()], Strings(after, "voterIds"));
    }
}
