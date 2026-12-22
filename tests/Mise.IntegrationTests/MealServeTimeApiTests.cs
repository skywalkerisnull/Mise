using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>When a planned meal is served (<c>:serveTime</c>, <c>serve_time</c> on create), over REST.</summary>
[Collection(MiseCollection.Name)]
public class MealServeTimeApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week so tests never see each other's entries.
    private static string FreshSaturday() => new DateOnly(2076, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> RecipeAsync(HttpClient parent, string title = "Slow-cooked beef")
    {
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = title + " " + Guid.NewGuid().ToString("N")[..8],
            servings = 4,
            ingredients = new object[] { new { name = "beef chuck", quantity = 1.0, unit = "kg" } },
            steps = new[] { "Cook it low and slow." },
        }, Ct));
        return created["id"]!.GetValue<string>();
    }

    private static async Task<JsonNode> PlanAsync(HttpClient parent, string date, string recipeId, string? serveTime = null) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date, slot = "MEAL_SLOT_DINNER", recipeId, servings = 4, serveTime }, Ct));

    // Empty (or left out) is "not set".
    private static string? ServeTime(JsonNode entry) => entry["serveTime"]?.GetValue<string>() is { Length: > 0 } t ? t : null;

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, string id, string serveTime) =>
        client.PostAsJsonAsync($"/v1/meal-entries/{id}:serveTime", new { serveTime }, Ct);

    private static async Task<JsonNode> EntryAsync(HttpClient client, string week, string id) =>
        (await ReadAsync(await client.GetAsync($"/v1/weeks/{week}", Ct)))["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!;

    [Fact]
    public async Task A_serve_time_is_set_kept_on_the_week_and_cleared()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var meal = await PlanAsync(parent, saturday, await RecipeAsync(parent));
        var id = meal["id"]!.GetValue<string>();
        Assert.Null(ServeTime(meal));

        var set = await ReadAsync(await SetAsync(parent, id, "18:00"));
        Assert.Equal("18:00", ServeTime(set));
        Assert.Equal("18:00", ServeTime(await EntryAsync(parent, saturday, id)));

        var cleared = await ReadAsync(await SetAsync(parent, id, ""));
        Assert.Null(ServeTime(cleared));
        Assert.Null(ServeTime(await EntryAsync(parent, saturday, id)));
    }

    [Fact]
    public async Task A_meal_can_be_planned_with_its_serve_time_and_keeps_it_when_moved()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var meal = await PlanAsync(parent, saturday, await RecipeAsync(parent), "17:45");
        var id = meal["id"]!.GetValue<string>();
        Assert.Equal("17:45", ServeTime(meal));

        var sunday = DateOnly.Parse(saturday).AddDays(1).ToString("yyyy-MM-dd");
        var moved = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:move", new { date = sunday, slot = "MEAL_SLOT_DINNER" }, Ct));
        Assert.Equal("17:45", ServeTime(moved));
    }

    [Theory]
    [InlineData("6pm")]
    [InlineData("24:00")]
    [InlineData("18:60")]
    [InlineData("6:00")]
    public async Task A_time_not_HH_mm_is_refused_with_a_field_violation(string serveTime)
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RecipeAsync(parent);
        var id = (await PlanAsync(parent, saturday, recipe))["id"]!.GetValue<string>();

        var refused = await SetAsync(parent, id, serveTime);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        var body = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Contains("serve_time", body);
        Assert.Contains("Give the time as HH:mm, e.g. 18:00.", body);

        var onCreate = await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = recipe, serveTime }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, onCreate.StatusCode);
        Assert.Contains("serve_time", await onCreate.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Setting_it_on_a_dish_sets_its_meal_and_the_dish_reports_the_meals_time()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var main = (await PlanAsync(parent, saturday, await RecipeAsync(parent, "Roast beef")))["id"]!.GetValue<string>();
        var dish = (await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { recipeId = await RecipeAsync(parent, "Gravy"), withEntryId = main }, Ct)))["id"]!.GetValue<string>();

        var set = await ReadAsync(await SetAsync(parent, dish, "18:30"));
        Assert.Equal(main, set["id"]!.GetValue<string>());
        Assert.Equal("18:30", ServeTime(set));
        Assert.Equal("18:30", ServeTime(await EntryAsync(parent, saturday, main)));
        Assert.Equal("18:30", ServeTime(await EntryAsync(parent, saturday, dish)));

        // A dish is served with its meal: it isn't given a time of its own on create.
        var own = await parent.PostAsJsonAsync("/v1/meal-entries", new { recipeId = await RecipeAsync(parent, "Peas"), withEntryId = main, serveTime = "19:00" }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
        Assert.Contains("serve_time", await own.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_child_may_set_it_and_nobody_signed_in_may_not()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var id = (await PlanAsync(parent, saturday, await RecipeAsync(parent)))["id"]!.GetValue<string>();

        Assert.Equal("19:15", ServeTime(await ReadAsync(await SetAsync(child, id, "19:15"))));

        var nobody = await fixture.ApiClientAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SetAsync(nobody, id, "18:00")).StatusCode);
    }

    [Fact]
    public async Task It_is_refused_once_the_meal_is_cooked_or_skipped()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RecipeAsync(parent);
        var cooked = (await PlanAsync(parent, saturday, recipe))["id"]!.GetValue<string>();
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{cooked}:cook", new { }, Ct));
        var skipped = (await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = recipe }, Ct)))["id"]!.GetValue<string>();
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{skipped}:skip", new { reason = "Out" }, Ct));

        foreach (var id in new[] { cooked, skipped })
        {
            var refused = await SetAsync(parent, id, "18:00");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode); // FAILED_PRECONDITION
            Assert.Contains(id == cooked ? "already cooked" : "skipped", await refused.Content.ReadAsStringAsync(Ct));
        }
    }
}
