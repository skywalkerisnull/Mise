using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>"Pick from these" on a planned meal (<c>:picks</c>), and the shopping list buying only what's picked, over REST.</summary>
[Collection(MiseCollection.Name)]
public class MealPicksApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week so tests never see each other's entries.
    private static string FreshSaturday() => new DateOnly(2075, 1, 5).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<string> RoastAsync(HttpClient parent)
    {
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = "Roast lamb " + Guid.NewGuid().ToString("N")[..8],
            servings = 4,
            ingredients = new object[]
            {
                new { name = "lamb leg", quantity = 1.5, unit = "kg" },
                new { name = "pumpkin", quantity = 500.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = "sweet potato", quantity = 400.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = "parsnip", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = "carrot", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = false },
                new { name = "beetroot", quantity = 200.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = false },
            },
            steps = new[] { "Roast." },
        }, Ct));
        return created["id"]!.GetValue<string>();
    }

    private static async Task<JsonNode> PlanAsync(HttpClient parent, string date, string recipeId, object? picks = null) =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date, slot = "MEAL_SLOT_DINNER", recipeId, servings = 4, picks }, Ct));

    private static List<string>? Picks(JsonNode entry) => entry["picks"] is { } p ? [.. (p["names"]?.AsArray() ?? []).Select(n => n!.GetValue<string>())] : null;

    private static async Task<List<string>> ToBuyAsync(HttpClient client, string week)
    {
        var list = await ReadAsync(await client.GetAsync($"/v1/weeks/{week}/shopping-list", Ct));
        return [.. list["items"]!.AsArray().Select(i => i!["key"]!.GetValue<string>())];
    }

    [Fact]
    public async Task Picks_are_set_reset_to_the_defaults_and_the_shopping_list_buys_only_them()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var meal = await PlanAsync(parent, saturday, await RoastAsync(parent));
        var id = meal["id"]!.GetValue<string>();
        Assert.Null(Picks(meal));
        Assert.Equal(["lamb leg", "parsnip", "pumpkin", "sweet potato"], await ToBuyAsync(parent, saturday));

        var set = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:picks", new { picks = new { names = new[] { " pumpkin ", "carrot", "turnip" } } }, Ct));
        Assert.Equal(["pumpkin", "carrot", "turnip"], Picks(set));
        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct));
        Assert.Equal(["pumpkin", "carrot", "turnip"], Picks(week["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!));
        // A name not in the recipe buys nothing; lines outside the group are always bought.
        Assert.Equal(["carrot", "lamb leg", "pumpkin"], await ToBuyAsync(parent, saturday));

        var none = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:picks", new { picks = new { names = Array.Empty<string>() } }, Ct));
        Assert.Equal([], Picks(none));
        Assert.Equal(["lamb leg"], await ToBuyAsync(parent, saturday));

        var reset = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:picks", new { }, Ct));
        Assert.Null(Picks(reset));
        Assert.Equal(["lamb leg", "parsnip", "pumpkin", "sweet potato"], await ToBuyAsync(parent, saturday));
    }

    [Fact]
    public async Task A_meal_can_be_planned_with_its_picks()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var meal = await PlanAsync(parent, saturday, await RoastAsync(parent), new { names = new[] { "beetroot" } });
        Assert.Equal(["beetroot"], Picks(meal));
        Assert.Equal(["beetroot", "lamb leg"], await ToBuyAsync(parent, saturday));
    }

    [Fact]
    public async Task A_child_may_change_the_picks()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var id = (await PlanAsync(parent, saturday, await RoastAsync(parent)))["id"]!.GetValue<string>();

        var set = await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{id}:picks", new { picks = new { names = new[] { "parsnip" } } }, Ct));
        Assert.Equal(["parsnip"], Picks(set));
        Assert.Equal(["lamb leg", "parsnip"], await ToBuyAsync(child, saturday));

        var nobody = await fixture.ApiClientAsync(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await nobody.PostAsJsonAsync($"/v1/meal-entries/{id}:picks", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Picks_are_refused_once_the_meal_is_cooked_or_skipped()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var recipe = await RoastAsync(parent);
        var cooked = (await PlanAsync(parent, saturday, recipe))["id"]!.GetValue<string>();
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{cooked}:cook", new { }, Ct));
        var skipped = (await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = recipe }, Ct)))["id"]!.GetValue<string>();
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{skipped}:skip", new { reason = "Out" }, Ct));

        foreach (var id in new[] { cooked, skipped })
        {
            var refused = await parent.PostAsJsonAsync($"/v1/meal-entries/{id}:picks", new { picks = new { names = new[] { "carrot" } } }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode); // FAILED_PRECONDITION
            Assert.Contains(id == cooked ? "already cooked" : "skipped", await refused.Content.ReadAsStringAsync(Ct));
        }
    }

    [Fact]
    public async Task Only_a_recipe_meal_has_picks()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var note = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = saturday, slot = "MEAL_SLOT_DINNER", kind = "MEAL_KIND_NOTE", note = "Toasties" }, Ct));

        var refused = await parent.PostAsJsonAsync($"/v1/meal-entries/{note["id"]!.GetValue<string>()}:picks", new { picks = new { names = new[] { "cheese" } } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("picks", await refused.Content.ReadAsStringAsync(Ct));

        var tooMany = await parent.PostAsJsonAsync("/v1/meal-entries", new
        {
            date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = await RoastAsync(parent), picks = new { names = Enumerable.Range(0, 101).Select(i => $"x{i}").ToArray() },
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("picks", await tooMany.Content.ReadAsStringAsync(Ct));
    }
}
