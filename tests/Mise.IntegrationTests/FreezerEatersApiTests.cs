using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>A planned freezer meal gives portions back, or takes more, as who's eating changes.</summary>
[Collection(MiseCollection.Name)]
public class FreezerEatersApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    // Each test plans in its own far-future week (today or later, so its freezer meals follow who's eating).
    // Weeks of its own: ShoppingServingsTests plans from 2041.
    private static DateOnly FreshWeek() => new DateOnly(2049, 1, 2).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode node, string name) => node[name]?.GetValue<int>() ?? 0;

    /// <summary>People who each eat a whole portion.</summary>
    private static async Task<string[]> PeopleAsync(HttpClient parent, int count)
    {
        var tag = Tag();
        var ids = new string[count];
        for (var i = 0; i < count; i++)
        {
            ids[i] = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/people",
                new { name = $"{(char)('A' + i)}ve{tag}", role = "HOUSEHOLD_ROLE_PARENT", portion = 1.0 }, Ct)), "id");
        }

        return ids;
    }

    private static async Task<(string Id, string Name)> BatchAsync(HttpClient parent, int portions)
    {
        var name = $"Soup{Tag()}";
        var id = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name, portions }, Ct)), "id");
        return (id, name);
    }

    private static async Task<int> LeftAsync(HttpClient client, string batchId)
    {
        var list = await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct));
        return Int(list["batches"]!.AsArray().Single(b => Text(b!, "id") == batchId)!, "portions");
    }

    private static async Task<JsonNode> FreezerDinnerAsync(HttpClient parent, DateOnly date, string batchId, string[] eaterIds, int servings = 0) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(date), slot = "MEAL_SLOT_DINNER", freezerBatchId = batchId, eaterIds, servings }, Ct));

    private static async Task<JsonNode> EntryAsync(HttpClient client, DateOnly date, string id)
    {
        var week = await ReadAsync(await client.GetAsync($"/v1/weeks/{D(date)}", Ct));
        return week["entries"]!.AsArray().Single(e => Text(e!, "id") == id)!;
    }

    private static async Task OutAsync(HttpClient parent, string personId, DateOnly date) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/absences", new { personId, date = D(date), slot = "MEAL_SLOT_DINNER" }, Ct));

    private static async Task HomeAsync(HttpClient parent, string personId, DateOnly date) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/absences:clear", new { personId, date = D(date), slot = "MEAL_SLOT_DINNER" }, Ct));

    [Fact]
    public async Task Going_out_puts_portions_back()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await PeopleAsync(parent, 2);
        var (a, b) = (people[0], people[1]);
        var (batch, _) = await BatchAsync(parent, 5);
        var day = FreshWeek().AddDays(1);

        var dinner = await FreezerDinnerAsync(parent, day, batch, [a, b]);
        var id = Text(dinner, "id");
        Assert.Equal(2, Int(dinner, "servings"));
        Assert.Equal(3, await LeftAsync(parent, batch));

        await OutAsync(parent, b, day);
        Assert.Equal(1, Int(await EntryAsync(parent, day, id), "servings"));
        Assert.Equal(4, await LeftAsync(parent, batch));

        await HomeAsync(parent, b, day);
        Assert.Equal(2, Int(await EntryAsync(parent, day, id), "servings"));
        Assert.Equal(3, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task Coming_home_takes_only_what_is_left()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await PeopleAsync(parent, 2);
        var (a, b) = (people[0], people[1]);
        var (batch, name) = await BatchAsync(parent, 3);
        var day = FreshWeek().AddDays(1);
        await OutAsync(parent, b, day);

        var dinner = await FreezerDinnerAsync(parent, day, batch, [a, b]);
        var id = Text(dinner, "id");
        Assert.Equal(1, Int(dinner, "servings"));
        Assert.Equal(2, await LeftAsync(parent, batch));

        // The other two are taken out by hand.
        await ReadAsync(await parent.PutAsJsonAsync($"/v1/freezer-batches/{batch}", new { id = batch, name, portions = 0 }, Ct));
        await HomeAsync(parent, b, day);

        var read = await EntryAsync(parent, day, id);
        Assert.Equal(1, Int(read, "servings"));
        Assert.Equal(2, Int(read, "servingsNeeded"));
        Assert.Equal(0, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task Explicit_eaters_are_refused_when_the_freezer_is_short()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await PeopleAsync(parent, 3);
        var (batch, name) = await BatchAsync(parent, 2);
        var day = FreshWeek().AddDays(2);
        var id = Text(await FreezerDinnerAsync(parent, day, batch, [people[0]]), "id");
        Assert.Equal(1, await LeftAsync(parent, batch));

        var response = await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:eaters", new { eaterIds = people }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal($"Only 1 portion of {name} left in the freezer.", Text(JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!, "message"));
        Assert.Equal(1, Int(await EntryAsync(parent, day, id), "servings"));
        Assert.Equal(1, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task Typed_cooked_and_past_meals_are_left_alone()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await PeopleAsync(parent, 2);
        var (a, b) = (people[0], people[1]);
        var (batch, _) = await BatchAsync(parent, 10);
        var week = FreshWeek();
        var typedDay = week.AddDays(1);
        var cookedDay = week.AddDays(2);
        // Long past: dinners already had keep what they took.
        var pastDay = new DateOnly(2020, 2, 1).AddDays(7 * Interlocked.Increment(ref weekOffset));

        var typed = Text(await FreezerDinnerAsync(parent, typedDay, batch, [a, b], servings: 3), "id");
        var cooked = Text(await FreezerDinnerAsync(parent, cookedDay, batch, [a, b]), "id");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{cooked}:cook", new { }, Ct));
        var past = Text(await FreezerDinnerAsync(parent, pastDay, batch, [a, b]), "id");
        Assert.Equal(3, await LeftAsync(parent, batch));

        foreach (var day in new[] { typedDay, cookedDay, pastDay }) await OutAsync(parent, b, day);

        Assert.Equal(3, await LeftAsync(parent, batch));
        Assert.Equal(3, Int(await EntryAsync(parent, typedDay, typed), "servings"));
        Assert.Equal(2, Int(await EntryAsync(parent, cookedDay, cooked), "servings"));
        Assert.Equal(2, Int(await EntryAsync(parent, pastDay, past), "servings"));
    }

    [Fact]
    public async Task A_second_meal_in_the_slot_shrinks_the_first()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var a = (await PeopleAsync(parent, 1))[0];
        var (batch, _) = await BatchAsync(parent, 100);
        var day = FreshWeek().AddDays(3);

        // Everyone home eats from the freezer.
        var dinner = await FreezerDinnerAsync(parent, day, batch, []);
        var id = Text(dinner, "id");
        var before = Int(dinner, "servings");
        var left = await LeftAsync(parent, batch);
        Assert.Equal(100 - before, left);

        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title = $"Steak {Tag()}", servings = 2 }, Ct)), "id");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(day), slot = "MEAL_SLOT_DINNER", recipeId = recipe, eaterIds = new[] { a } }, Ct));

        Assert.Equal(before - 1, Int(await EntryAsync(parent, day, id), "servings"));
        Assert.Equal(left + 1, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task Removing_someone_puts_their_portion_back()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await PeopleAsync(parent, 2);
        var (a, b) = (people[0], people[1]);
        var (batch, _) = await BatchAsync(parent, 5);
        var day = FreshWeek().AddDays(4);
        var id = Text(await FreezerDinnerAsync(parent, day, batch, [a, b]), "id");
        Assert.Equal(3, await LeftAsync(parent, batch));

        await ReadAsync(await parent.DeleteAsync($"/v1/people/{b}", Ct));

        Assert.Equal(1, Int(await EntryAsync(parent, day, id), "servings"));
        Assert.Equal(4, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task A_smaller_portion_puts_some_back()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await PeopleAsync(parent, 2);
        var (a, b) = (people[0], people[1]);
        var (batch, _) = await BatchAsync(parent, 5);
        var day = FreshWeek().AddDays(5);
        var id = Text(await FreezerDinnerAsync(parent, day, batch, [a, b]), "id");
        Assert.Equal(3, await LeftAsync(parent, batch));

        // Both down to half a portion: one portion between them.
        foreach (var person in people)
        {
            var current = await ReadAsync(await parent.GetAsync($"/v1/people/{person}", Ct));
            current["portion"] = 0.5;
            await ReadAsync(await parent.PutAsJsonAsync($"/v1/people/{person}", current, Ct));
        }

        Assert.Equal(1, Int(await EntryAsync(parent, day, id), "servings"));
        Assert.Equal(4, await LeftAsync(parent, batch));
    }
}
