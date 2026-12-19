using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class WhoIsEatingApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test plans in its own far-future week (Saturday to Friday) with its own people.
    private static DateOnly FreshWeek() => new DateOnly(2039, 1, 1).AddDays(7 * Interlocked.Increment(ref weekOffset));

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
        return body["details"]!.AsArray()
            .SelectMany(d => d!["fieldViolations"]?.AsArray() ?? [])
            .Select(v => v!["field"]!.GetValue<string>())
            .ToList();
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode node, string name) => node[name]?.GetValue<int>() ?? 0;

    private static bool Bool(JsonNode node, string name) => node[name]?.GetValue<bool>() ?? false;

    private static List<string> Ids(JsonNode node, string name) => (node[name]?.AsArray() ?? []).Select(i => i!.GetValue<string>()).ToList();

    /// <summary>A, B and C: portions 1, ¾ and ½.</summary>
    private static async Task<(string A, string B, string C)> PeopleAsync(HttpClient parent)
    {
        var tag = Tag();
        async Task<string> Person(string name, double portion) =>
            Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people", new { name = name + tag, role = "HOUSEHOLD_ROLE_CHILD", portion }, Ct)), "id");
        return (await Person("Ava", 1), await Person("Bea", 0.75), await Person("Cal", 0.5));
    }

    private static async Task<string> RecipeAsync(HttpClient parent, string title, int servings, params object[] ingredients) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title, servings, ingredients }, Ct)), "id");

    private static async Task<JsonNode> DinnerAsync(HttpClient parent, DateOnly date, string recipeId, string[] eaterIds, int servings = 0) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(date), slot = "MEAL_SLOT_DINNER", recipeId, eaterIds, servings }, Ct));

    private static async Task<JsonNode> EntryAsync(HttpClient client, DateOnly date, string id)
    {
        var week = await ReadAsync(await client.GetAsync($"/v1/weeks/{D(date)}", Ct));
        return week["entries"]!.AsArray().Single(e => Text(e!, "id") == id)!;
    }

    private static Task<HttpResponseMessage> OutAsync(HttpClient parent, string personId, DateOnly date) =>
        parent.PostAsJsonAsync("/v1/absences", new { personId, date = D(date), slot = "MEAL_SLOT_DINNER" }, Ct);

    private static Task<HttpResponseMessage> HomeAsync(HttpClient parent, string personId, DateOnly date) =>
        parent.PostAsJsonAsync("/v1/absences:clear", new { personId, date = D(date), slot = "MEAL_SLOT_DINNER" }, Ct);

    private static async Task<double?> GramsAsync(HttpClient client, DateOnly week, string key)
    {
        var list = await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct));
        var item = (list["items"]?.AsArray() ?? []).FirstOrDefault(i => Text(i!, "key") == key);
        return item is null ? null : Assert.Single(item["amounts"]!.AsArray())!["quantity"]!.GetValue<double>();
    }

    [Fact]
    public async Task Servings_follow_the_eaters_portions()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, c) = await PeopleAsync(parent);
        var week = FreshWeek();
        var recipe = await RecipeAsync(parent, $"Stew {Tag()}", 6);

        var dinner = await DinnerAsync(parent, week, recipe, [c, a, b]);

        Assert.Equal(3, Int(dinner, "servings"));
        Assert.Equal(3, Int(dinner, "servingsNeeded"));
        Assert.False(Bool(dinner, "servingsFixed"));
        Assert.Equal([a, b, c], Ids(dinner, "eatingIds")); // the household's order
        Assert.Equal(new[] { c, a, b }.Order(), Ids(dinner, "eaterIds").Order());
        var read = await EntryAsync(parent, week, Text(dinner, "id"));
        Assert.Equal(3, Int(read, "servings"));
        Assert.Equal([a, b, c], Ids(read, "eatingIds"));
    }

    [Fact]
    public async Task An_absent_eater_is_left_out_and_servings_drop()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, c) = await PeopleAsync(parent);
        var friday = FreshWeek().AddDays(6);
        var dinner = Text(await DinnerAsync(parent, friday, await RecipeAsync(parent, $"Soup {Tag()}", 4), [a, b, c]), "id");

        await ReadAsync(await OutAsync(parent, c, friday));
        var out1 = await EntryAsync(parent, friday, dinner);
        Assert.Equal(2, Int(out1, "servings"));
        Assert.Equal([a, b], Ids(out1, "eatingIds"));
        Assert.Equal(3, Ids(out1, "eaterIds").Count); // still chosen; just not home

        await ReadAsync(await HomeAsync(parent, c, friday));
        Assert.Equal(3, Int(await EntryAsync(parent, friday, dinner), "servings"));
    }

    [Fact]
    public async Task Typed_servings_win_over_who_is_eating()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, c) = await PeopleAsync(parent);
        var week = FreshWeek();

        var dinner = await DinnerAsync(parent, week, await RecipeAsync(parent, $"Pie {Tag()}", 4), [a, b, c], servings: 6);

        Assert.Equal(6, Int(dinner, "servings"));
        Assert.True(Bool(dinner, "servingsFixed"));
        Assert.Equal(3, Int(dinner, "servingsNeeded"));
    }

    [Fact]
    public async Task Empty_eaters_means_everyone_home_not_on_another_meal()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, _) = await PeopleAsync(parent);
        var week = FreshWeek();
        var tuesday = week.AddDays(3);
        await ReadAsync(await OutAsync(parent, b, tuesday));
        var everyone = ((await ReadAsync(await parent.GetAsync("/v1/people", Ct)))["people"]!.AsArray()).Select(p => Text(p!, "id")).ToList();
        var absences = (await ReadAsync(await parent.GetAsync($"/v1/absences?startDate={D(tuesday)}&endDate={D(tuesday)}", Ct)))["absences"]?.AsArray() ?? [];
        var outIds = absences.Where(x => Text(x!, "slot") == "MEAL_SLOT_DINNER").Select(x => Text(x!, "personId")).ToHashSet();
        var recipe = await RecipeAsync(parent, $"Tacos {Tag()}", 4);

        var first = Text(await DinnerAsync(parent, tuesday, recipe, []), "id");
        var second = Text(await DinnerAsync(parent, tuesday, recipe, [a]), "id");

        var expected = everyone.Where(p => p != a && !outIds.Contains(p)).ToList();
        Assert.Contains(b, outIds);
        Assert.Equal(expected, Ids(await EntryAsync(parent, tuesday, first), "eatingIds"));
        Assert.Equal([a], Ids(await EntryAsync(parent, tuesday, second), "eatingIds"));
    }

    [Fact]
    public async Task A_second_meal_with_nobody_named_gets_nobody_and_is_not_bought_twice()
    {
        var parent = await fixture.ApiClientAsync("parent");
        await PeopleAsync(parent);
        var week = FreshWeek();
        var wednesday = week.AddDays(4);
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Pilaf {tag}", 4, new { name = $"rice{tag}", quantity = 400.0, unit = "g" });

        var first = await DinnerAsync(parent, wednesday, recipe, []);
        var alone = await GramsAsync(parent, week, $"rice{tag}");
        var second = Text(await DinnerAsync(parent, wednesday, recipe, []), "id");

        var read = await EntryAsync(parent, wednesday, second);
        Assert.Empty(Ids(read, "eatingIds"));
        Assert.Equal(0, Int(read, "servings"));
        Assert.Equal(Ids(first, "eatingIds"), Ids(await EntryAsync(parent, wednesday, Text(first, "id")), "eatingIds"));
        Assert.Equal(alone, await GramsAsync(parent, week, $"rice{tag}")); // only the first meal is bought for

        // Typed servings still buy.
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{second}:eaters", new { eaterIds = Array.Empty<string>(), servings = 4 }, Ct));
        Assert.True(await GramsAsync(parent, week, $"rice{tag}") > alone);
    }

    [Fact]
    public async Task A_meal_moved_into_a_planned_slot_joins_the_end_and_gets_nobody()
    {
        var parent = await fixture.ApiClientAsync("parent");
        await PeopleAsync(parent);
        var week = FreshWeek();
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Ragu {tag}", 4, new { name = $"mince{tag}", quantity = 400.0, unit = "g" });
        var older = Text(await DinnerAsync(parent, week.AddDays(1), recipe, []), "id");
        var there = await DinnerAsync(parent, week.AddDays(2), recipe, []);
        var everyone = Ids(there, "eatingIds");
        var both = await GramsAsync(parent, week, $"mince{tag}");

        // As the board does when a card is dropped on an occupied cell: no swap, the meal joins the cell.
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{older}:move", new { date = D(week.AddDays(2)), slot = "MEAL_SLOT_DINNER" }, Ct));

        Assert.Equal(everyone, Ids(await EntryAsync(parent, week, Text(there, "id")), "eatingIds"));
        Assert.Empty(Ids(await EntryAsync(parent, week, older), "eatingIds"));
        Assert.Equal(both / 2, await GramsAsync(parent, week, $"mince{tag}")); // bought once
        var slot = (await ReadAsync(await parent.GetAsync($"/v1/weeks/{D(week)}", Ct)))["entries"]!.AsArray()
            .Where(e => Text(e!, "date") == D(week.AddDays(2))).Select(e => Text(e!, "id")).ToList();
        Assert.Equal([Text(there, "id"), older], slot); // listed in the slot's order
    }

    [Fact]
    public async Task A_second_freezer_meal_with_nobody_named_takes_nothing_until_it_is_first()
    {
        var parent = await fixture.ApiClientAsync("parent");
        await PeopleAsync(parent);
        var week = FreshWeek();
        var thursday = week.AddDays(5);
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Soup {Tag()}", portions = 10 }, Ct)), "id");
        async Task<int> LeftAsync() => Int((await ReadAsync(await parent.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct)))["batches"]!.AsArray()
            .Single(b => Text(b!, "id") == batch)!, "portions");

        var first = Text(await DinnerAsync(parent, thursday, await RecipeAsync(parent, $"Stew {Tag()}", 4), []), "id");
        var soup = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(thursday), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch }, Ct));

        Assert.Equal(0, Int(soup, "servings"));
        Assert.Empty(Ids(soup, "eatingIds"));
        Assert.Equal(10, await LeftAsync());

        // With the first meal gone, everyone defaults onto the soup and it takes their portions.
        Assert.True((await parent.DeleteAsync($"/v1/meal-entries/{first}", Ct)).IsSuccessStatusCode);
        var now = await EntryAsync(parent, thursday, Text(soup, "id"));
        Assert.NotEmpty(Ids(now, "eatingIds"));
        Assert.True(Int(now, "servings") > 0);
        Assert.Equal(10 - Int(now, "servings"), await LeftAsync());
    }

    [Fact]
    public async Task The_shopping_list_buys_for_who_is_eating()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, _) = await PeopleAsync(parent);
        var week = FreshWeek();
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Bread {tag}", 4, new { name = $"flour{tag}", quantity = 400.0, unit = "g" });

        await DinnerAsync(parent, week.AddDays(1), recipe, [a, b]); // 1¾ → 2

        Assert.Equal(200, await GramsAsync(parent, week, $"flour{tag}"));
        await ReadAsync(await OutAsync(parent, b, week.AddDays(1)));
        Assert.Equal(100, await GramsAsync(parent, week, $"flour{tag}"));
    }

    [Fact]
    public async Task A_meal_nobody_is_home_for_is_left_off_the_shopping_list()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, _, _) = await PeopleAsync(parent);
        var week = FreshWeek();
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Damper {tag}", 4, new { name = $"flour{tag}", quantity = 400.0, unit = "g" });
        var dinner = Text(await DinnerAsync(parent, week.AddDays(2), recipe, [a]), "id");

        await ReadAsync(await OutAsync(parent, a, week.AddDays(2)));

        var read = await EntryAsync(parent, week, dinner);
        Assert.Equal(0, Int(read, "servings"));
        Assert.Empty(Ids(read, "eatingIds"));
        Assert.Null(await GramsAsync(parent, week, $"flour{tag}"));
    }

    [Fact]
    public async Task Leftovers_add_their_eaters_servings_to_the_source()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, c) = await PeopleAsync(parent);
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var tag = Tag();
        var recipe = await RecipeAsync(parent, $"Roast {tag}", 4, new { name = $"flour{tag}", quantity = 400.0, unit = "g" });
        var roast = Text(await DinnerAsync(parent, sunday, recipe, [a, b, c]), "id"); // 2¼ → 3

        var leftovers = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(sunday.AddDays(1)), slot = "MEAL_SLOT_DINNER", leftoversOfEntryId = roast, eaterIds = new[] { a } }, Ct));

        Assert.Equal(1, Int(leftovers, "servings"));
        Assert.Equal(400, await GramsAsync(parent, week, $"flour{tag}")); // 3 + 1 servings of a recipe for 4
        var use = Assert.Single((await EntryAsync(parent, week, roast))["leftovers"]!.AsArray())!;
        Assert.Equal(1, Int(use, "servings"));
    }

    [Fact]
    public async Task Setting_eaters_changes_servings()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var (a, b, c) = await PeopleAsync(parent);
        var week = FreshWeek();
        var dinner = Text(await DinnerAsync(parent, week, await RecipeAsync(parent, $"Laksa {Tag()}", 4), [a, b, c]), "id");

        var one = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{dinner}:eaters", new { eaterIds = new[] { a } }, Ct));
        Assert.Equal(1, Int(one, "servings"));
        Assert.Equal([a], Ids(one, "eaterIds"));

        var typed = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{dinner}:eaters", new { eaterIds = Array.Empty<string>(), servings = 5 }, Ct));
        Assert.Equal(5, Int(typed, "servings"));
        Assert.True(Bool(typed, "servingsFixed"));
        Assert.Empty(Ids(typed, "eaterIds"));
        Assert.Contains(a, Ids(typed, "eatingIds")); // everyone home

        Assert.Contains("eater_ids", await FieldViolationsAsync(
            await parent.PostAsJsonAsync($"/v1/meal-entries/{dinner}:eaters", new { eaterIds = new[] { Guid.NewGuid().ToString() } }, Ct)));
        Assert.Contains("eater_ids", await FieldViolationsAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(week), slot = "MEAL_SLOT_LUNCH", recipeId = await RecipeAsync(parent, $"Dal {Tag()}", 4), eaterIds = new[] { "nobody" } }, Ct)));
        Assert.Equal(HttpStatusCode.Forbidden,
            (await child.PostAsJsonAsync($"/v1/meal-entries/{dinner}:eaters", new { eaterIds = new[] { b } }, Ct)).StatusCode);
        Assert.Equal(5, Int(await EntryAsync(parent, week, dinner), "servings"));
    }

    [Fact]
    public async Task A_skipped_meal_keeps_its_eaters()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, _, _) = await PeopleAsync(parent);
        var week = FreshWeek();
        var dinner = Text(await DinnerAsync(parent, week, await RecipeAsync(parent, $"Curry {Tag()}", 4), [a]), "id");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{dinner}:skip", new { reason = "Ate out" }, Ct));

        var refused = await parent.PostAsJsonAsync($"/v1/meal-entries/{dinner}:eaters", new { eaterIds = Array.Empty<string>() }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode); // FAILED_PRECONDITION
        Assert.Contains("That meal was skipped.", await refused.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Merging_people_merges_their_meals()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var (a, b, c) = await PeopleAsync(parent);
        var week = FreshWeek();
        var recipe = await RecipeAsync(parent, $"Pasta {Tag()}", 4);
        var both = Text(await DinnerAsync(parent, week, recipe, [a, b]), "id");
        var onlyB = Text(await DinnerAsync(parent, week.AddDays(1), recipe, [b, c]), "id");

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/people/{a}:merge", new { otherId = b }, Ct));

        Assert.Equal([a], Ids(await EntryAsync(parent, week, both), "eaterIds"));
        Assert.Equal(new[] { a, c }.Order(), Ids(await EntryAsync(parent, week, onlyB), "eaterIds").Order());
    }
}
