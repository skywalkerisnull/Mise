using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class MealKindsApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week, clear of MealPlanApiTests' weeks.
    private static string FreshSaturday() =>
        new DateOnly(2034, 1, 7).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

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

    [Fact]
    public async Task Each_kind_can_be_planned_and_reads_back_with_its_kind()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var tag = Tag();
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title = $"Laksa {tag}", servings = 4 }, Ct)), "id");
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Chilli {tag}", portions = 6 }, Ct)), "id");
        var place = await ReadAsync(await parent.PostAsJsonAsync("/v1/takeaway-places",
            new { name = $"Rosso's Pizza {tag}", menuUrl = "https://rossos.example/menu", note = "Two large" }, Ct));

        var cooked = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct));
        var frozen = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_LUNCH", freezerBatchId = batch }, Ct));
        var takeaway = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new
        {
            date = saturday, slot = "MEAL_SLOT_DINNER", kind = "MEAL_KIND_TAKEAWAY", takeawayPlaceId = Text(place, "id"), note = "Two large, one garlic bread",
        }, Ct));

        Assert.Equal("MEAL_KIND_RECIPE", Text(cooked, "kind"));
        Assert.Equal("MEAL_KIND_FREEZER", Text(frozen, "kind"));
        Assert.Equal("MEAL_KIND_TAKEAWAY", Text(takeaway, "kind"));
        // Worked out from who's eating, not typed.
        Assert.Equal(takeaway["servingsNeeded"]?.GetValue<int>() ?? 0, takeaway["servings"]?.GetValue<int>() ?? 0);
        Assert.False(takeaway["servingsFixed"]?.GetValue<bool>() ?? false);

        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct));
        var read = week["entries"]!.AsArray().Single(e => Text(e!, "id") == Text(takeaway, "id"))!;
        Assert.Equal("MEAL_KIND_TAKEAWAY", Text(read, "kind"));
        Assert.Equal($"Rosso's Pizza {tag}", Text(read, "recipeTitle"));
        Assert.Equal("Two large, one garlic bread", Text(read, "note"));
        Assert.Equal("https://rossos.example/menu", Text(read, "menuUrl"));
        Assert.Equal(Text(place, "id"), Text(read, "takeawayPlaceId"));
        Assert.Equal("", Text(read, "recipeId"));
    }

    [Fact]
    public async Task A_mismatched_kind_and_id_is_rejected()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title = "Dal", servings = 4 }, Ct)), "id");

        var response = await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = FreshSaturday(), slot = "MEAL_SLOT_DINNER", kind = "MEAL_KIND_TAKEAWAY", recipeId = recipe }, Ct);

        Assert.Contains("kind", await FieldViolationsAsync(response));
    }

    [Fact]
    public async Task Takeaway_from_a_place_that_does_not_exist_is_rejected()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = FreshSaturday(), slot = "MEAL_SLOT_DINNER", takeawayPlaceId = Guid.NewGuid() }, Ct);

        Assert.Contains("takeaway_place_id", await FieldViolationsAsync(response));
    }

    [Fact]
    public async Task Only_recipes_take_extra_to_freeze()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var place = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/takeaway-places", new { name = $"Noodle Bar {Tag()}" }, Ct)), "id");

        var response = await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = FreshSaturday(), slot = "MEAL_SLOT_DINNER", takeawayPlaceId = place, extraToFreeze = 2 }, Ct);

        Assert.Contains("extra_to_freeze", await FieldViolationsAsync(response));
    }

    [Fact]
    public async Task Existing_style_requests_without_kind_still_work()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title = "Shepherd's pie", servings = 6 }, Ct)), "id");

        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = FreshSaturday(), slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct));

        Assert.Equal("MEAL_KIND_RECIPE", Text(entry, "kind"));
        Assert.Equal(entry["servingsNeeded"]?.GetValue<int>() ?? 0, entry["servings"]?.GetValue<int>() ?? 0);
    }
}
