using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class MealPlanMoveApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own pair of far-future weeks, clear of the other plan tests' weeks.
    private static DateOnly FreshSaturday() => new DateOnly(2038, 1, 2).AddDays(14 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> RecipeAsync(HttpClient parent, string title, params object[] ingredients) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title, servings = 4, ingredients }, Ct)), "id");

    private static async Task<string> PlanAsync(HttpClient parent, DateOnly date, string recipeId, string status = "MEAL_ENTRY_STATUS_PLANNED") =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = D(date), slot = "MEAL_SLOT_DINNER", recipeId, status }, Ct)), "id");

    private static async Task<string> LeftoversAsync(HttpClient parent, DateOnly date, string sourceId) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = D(date), slot = "MEAL_SLOT_DINNER", leftoversOfEntryId = sourceId }, Ct)), "id");

    private static Task<HttpResponseMessage> MoveAsync(HttpClient client, string id, DateOnly date, bool swap = false, string reason = "") =>
        client.PostAsJsonAsync($"/v1/meal-entries/{id}:move", new { date = D(date), slot = "MEAL_SLOT_DINNER", swap, reason }, Ct);

    private static async Task VoteAsync(HttpClient client, string id) =>
        await ReadAsync(await client.PostAsJsonAsync($"/v1/meal-entries/{id}:vote", new { }, Ct));

    private static async Task<JsonArray> EntriesAsync(HttpClient client, DateOnly week) =>
        (await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}", Ct)))["entries"]?.AsArray() ?? [];

    private static async Task<JsonNode> EntryAsync(HttpClient client, DateOnly week, string id) =>
        (await EntriesAsync(client, week)).Single(e => Text(e!, "id") == id)!;

    private static async Task<IEnumerable<string>> ListKeysAsync(HttpClient client, DateOnly week) =>
        ((await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct)))["items"]?.AsArray() ?? [])
        .Select(i => Text(i!, "key"));

    private static IEnumerable<string> Voters(JsonNode entry) =>
        (entry["voterNames"]?.AsArray() ?? []).Select(v => v!.GetValue<string>());

    [Fact]
    public async Task A_moved_meal_keeps_its_votes_and_records_where_it_was()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var option = await PlanAsync(parent, saturday.AddDays(3), await RecipeAsync(parent, $"Tacos {Tag()}"), "MEAL_ENTRY_STATUS_CANDIDATE");
        await VoteAsync(parent, option);
        await VoteAsync(child, option);

        var moved = await ReadAsync(await MoveAsync(parent, option, saturday.AddDays(5)));

        Assert.Equal(D(saturday.AddDays(5)), Text(moved, "date"));
        Assert.Equal(D(saturday.AddDays(3)), Text(moved, "movedFrom"));
        Assert.Equal("MEAL_ENTRY_STATUS_CANDIDATE", Text(moved, "status"));
        Assert.Equal(2, Voters(await EntryAsync(parent, saturday, option)).Count());
    }

    [Fact]
    public async Task Moving_an_option_keeps_one_vote_per_person_per_slot()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var tuesday = saturday.AddDays(3);
        var wednesday = saturday.AddDays(4);
        var a = await PlanAsync(parent, tuesday, await RecipeAsync(parent, $"Curry {Tag()}"), "MEAL_ENTRY_STATUS_CANDIDATE");
        var b = await PlanAsync(parent, wednesday, await RecipeAsync(parent, $"Pasta {Tag()}"), "MEAL_ENTRY_STATUS_CANDIDATE");
        await VoteAsync(parent, a);
        await VoteAsync(child, a);
        await VoteAsync(parent, b);

        await ReadAsync(await MoveAsync(parent, a, wednesday));

        var entries = await EntriesAsync(parent, saturday);
        var onWednesday = entries.Where(e => Text(e!, "date") == D(wednesday)).ToList();
        Assert.Equal(1, onWednesday.Count(e => e!["votedByMe"]?.GetValue<bool>() == true));
        Assert.True(onWednesday.Single(e => Text(e!, "id") == b)!["votedByMe"]?.GetValue<bool>());
        // The child had no vote on Wednesday, so theirs comes along.
        Assert.Single(Voters(onWednesday.Single(e => Text(e!, "id") == a)!));
    }

    [Fact]
    public async Task A_meal_moved_to_another_week_moves_to_that_weeks_list()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var next = saturday.AddDays(7);
        var tag = Tag();
        var entry = await PlanAsync(parent, saturday.AddDays(4), await RecipeAsync(parent, $"Laksa {tag}", new { name = $"noodles{tag}", quantity = 200.0, unit = "g" }));

        var moved = await ReadAsync(await MoveAsync(parent, entry, next.AddDays(4)));

        Assert.Equal(D(next), Text(moved, "shoppingWeek"));
        Assert.DoesNotContain($"noodles{tag}", await ListKeysAsync(parent, saturday));
        Assert.Contains($"noodles{tag}", await ListKeysAsync(parent, next));
    }

    [Fact]
    public async Task A_meal_moved_after_shopping_stays_on_the_bought_list()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var next = saturday.AddDays(7);
        var tag = Tag();
        var entry = await PlanAsync(parent, saturday.AddDays(4), await RecipeAsync(parent, $"Laksa {tag}", new { name = $"noodles{tag}", quantity = 200.0, unit = "g" }));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:shopped", new { shopped = true }, Ct));

        var moved = await ReadAsync(await MoveAsync(parent, entry, next.AddDays(4), reason: "Didn't happen"));

        Assert.Equal(D(saturday), Text(moved, "shoppingWeek"));
        Assert.Contains($"noodles{tag}", await ListKeysAsync(parent, saturday));
        Assert.DoesNotContain($"noodles{tag}", await ListKeysAsync(parent, next));
    }

    [Fact]
    public async Task An_option_moved_out_of_a_shopped_week_is_bought_in_its_new_week_once_chosen()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var next = saturday.AddDays(7);
        var tag = Tag();
        var option = await PlanAsync(parent, saturday.AddDays(4),
            await RecipeAsync(parent, $"Laksa {tag}", new { name = $"noodles{tag}", quantity = 200.0, unit = "g" }), "MEAL_ENTRY_STATUS_CANDIDATE");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:shopped", new { shopped = true }, Ct));

        // An option was never bought, so it follows its new date rather than staying on the shopped list.
        var moved = await ReadAsync(await MoveAsync(parent, option, next.AddDays(4)));
        Assert.Equal(D(next), Text(moved, "shoppingWeek"));

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{option}:choose", new { }, Ct));
        Assert.DoesNotContain($"noodles{tag}", await ListKeysAsync(parent, saturday));
        Assert.Contains($"noodles{tag}", await ListKeysAsync(parent, next));
    }

    [Fact]
    public async Task Swap_moves_the_whole_slot()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var tuesday = saturday.AddDays(3);
        var thursday = saturday.AddDays(5);
        var a = await PlanAsync(parent, tuesday, await RecipeAsync(parent, $"Stir fry {Tag()}"));
        var b = await PlanAsync(parent, tuesday, await RecipeAsync(parent, $"Nuggets {Tag()}"));
        var c = await PlanAsync(parent, thursday, await RecipeAsync(parent, $"Risotto {Tag()}"));

        var moved = await ReadAsync(await MoveAsync(parent, c, tuesday, swap: true));

        Assert.Equal(D(tuesday), Text(moved, "date"));
        Assert.Equal(D(thursday), Text(await EntryAsync(parent, saturday, a), "date"));
        Assert.Equal(D(thursday), Text(await EntryAsync(parent, saturday, b), "date"));
    }

    [Fact]
    public async Task Leftovers_move_with_their_meal()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var roast = await PlanAsync(parent, saturday.AddDays(1), await RecipeAsync(parent, $"Roast {Tag()}"));
        var rolls = await LeftoversAsync(parent, saturday.AddDays(2), roast);

        await ReadAsync(await MoveAsync(parent, roast, saturday.AddDays(4)));

        Assert.Equal(D(saturday.AddDays(5)), Text(await EntryAsync(parent, saturday, rolls), "date"));
        Assert.Equal(D(saturday.AddDays(4)), Text(await EntryAsync(parent, saturday, rolls), "leftoversSourceDate"));
    }

    [Fact]
    public async Task A_planned_meal_moved_onto_a_vote_closes_it()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var thursday = saturday.AddDays(5);
        var option = await PlanAsync(parent, thursday, await RecipeAsync(parent, $"Fritters {Tag()}"), "MEAL_ENTRY_STATUS_CANDIDATE");
        var planned = await PlanAsync(parent, saturday.AddDays(3), await RecipeAsync(parent, $"Bolognese {Tag()}"));

        await ReadAsync(await MoveAsync(parent, planned, thursday));

        var entries = await EntriesAsync(parent, saturday);
        Assert.DoesNotContain(entries, e => Text(e!, "id") == option);
        Assert.Contains(entries, e => Text(e!, "id") == planned && Text(e!, "date") == D(thursday));
    }

    [Fact]
    public async Task A_refused_move_changes_nothing()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var roast = await PlanAsync(parent, saturday.AddDays(1), await RecipeAsync(parent, $"Roast {Tag()}"));
        var rolls = await LeftoversAsync(parent, saturday.AddDays(2), roast);
        var before = (await EntriesAsync(parent, saturday)).ToJsonString();

        var response = await MoveAsync(parent, rolls, saturday.AddDays(6));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("1 to 3 days after", await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(before, (await EntriesAsync(parent, saturday)).ToJsonString());
    }

    [Fact]
    public async Task Children_cannot_move_meals()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var entry = await PlanAsync(parent, saturday.AddDays(2), await RecipeAsync(parent, $"Pasta {Tag()}"));

        Assert.Equal(HttpStatusCode.Forbidden, (await MoveAsync(child, entry, saturday.AddDays(3))).StatusCode);
        Assert.Equal(D(saturday.AddDays(2)), Text(await EntryAsync(parent, saturday, entry), "date"));
    }

    [Fact]
    public async Task The_reason_is_recorded()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var entry = await PlanAsync(parent, saturday.AddDays(2), await RecipeAsync(parent, $"Pasta {Tag()}"));

        var moved = await ReadAsync(await MoveAsync(parent, entry, saturday.AddDays(3), reason: "  Didn't happen "));

        Assert.Equal("Didn't happen", Text(moved, "reason"));
        Assert.Equal("Didn't happen", Text(await EntryAsync(parent, saturday, entry), "reason"));
    }

    [Fact]
    public async Task Bad_moves_are_refused_with_the_field()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var entry = await PlanAsync(parent, saturday.AddDays(2), await RecipeAsync(parent, $"Pasta {Tag()}"));

        var badDate = await parent.PostAsJsonAsync($"/v1/meal-entries/{entry}:move", new { date = "soon", slot = "MEAL_SLOT_DINNER" }, Ct);
        var badSlot = await parent.PostAsJsonAsync($"/v1/meal-entries/{entry}:move", new { date = D(saturday) }, Ct);
        var longReason = await MoveAsync(parent, entry, saturday.AddDays(3), reason: new string('x', 201));
        var unknown = await MoveAsync(parent, Guid.NewGuid().ToString(), saturday.AddDays(3));

        Assert.Equal(HttpStatusCode.BadRequest, badDate.StatusCode);
        Assert.Contains("date", await badDate.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, badSlot.StatusCode);
        Assert.Contains("slot", await badSlot.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.BadRequest, longReason.StatusCode);
        Assert.Contains("reason", await longReason.Content.ReadAsStringAsync(Ct));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
