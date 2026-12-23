using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class PantryAndCookingApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text.Length == 0 ? "{}" : text)!;
    }

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    [Fact]
    public async Task Anyone_in_the_household_keeps_the_pantry_and_names_are_merged()
    {
        var child = await fixture.ApiClientAsync("child");
        var tag = Tag();
        var first = await ReadAsync(await child.PostAsJsonAsync("/v1/pantry-items", new { name = $"Zucchinis {tag}", location = "PANTRY_LOCATION_GARDEN", inSeason = true }, Ct));
        Assert.Equal($"zucchinis {tag}", first["key"]!.GetValue<string>()); // lower-cased; only the last word is singularised
        var again = await ReadAsync(await child.PostAsJsonAsync("/v1/pantry-items", new { name = $"zucchinis {tag}", location = "PANTRY_LOCATION_GARDEN", note = "heaps" }, Ct));
        Assert.Equal(first["id"]!.GetValue<string>(), again["id"]!.GetValue<string>());
        Assert.Equal("heaps", again["note"]!.GetValue<string>());

        // "Ready to pick" sent for the pantry (the add form's box, ticked): only garden items are in season.
        var milk = await ReadAsync(await child.PostAsJsonAsync("/v1/pantry-items", new { name = $"milk {tag}", note = "", inSeason = true }, Ct));
        Assert.Equal("PANTRY_LOCATION_PANTRY", milk["location"]!.GetValue<string>());
        Assert.False(milk["inSeason"]?.GetValue<bool>() ?? false); // only garden items are in season
        await ReadAsync(await child.DeleteAsync($"/v1/pantry-items/{milk["id"]}", Ct));

        var list = await ReadAsync(await child.GetAsync("/v1/pantry-items", Ct));
        Assert.DoesNotContain(list["items"]!.AsArray(), i => i!["name"]!.GetValue<string>() == $"milk {tag}");
        Assert.Equal(HttpStatusCode.BadRequest, (await child.PostAsJsonAsync("/v1/pantry-items", new { name = "  " }, Ct)).StatusCode);
    }

    [Fact]
    public async Task What_can_we_make_ranks_by_ingredients_used_then_by_what_is_missing()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var veg = $"zuke{tag}";
        async Task<string> Recipe(string title, params string[] names) =>
            (await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title = $"{title} {tag}", servings = 4, ingredients = names.Select(n => new { name = n }).ToArray() }, Ct)))["id"]!.GetValue<string>();
        var both = await Recipe("Fritters", $"large {veg}s", $"feta{tag}", $"dill{tag}");
        var one = await Recipe("Slice", $"{veg}", $"flour{tag}", $"eggs{tag}", $"cheese{tag}");
        var onePantry = await Recipe("Soup", $"{veg}", $"stock{tag}");
        await Recipe("Unrelated", $"beef{tag}");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = $"stock{tag}", location = "PANTRY_LOCATION_FRIDGE" }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = $"cheese{tag}", location = "PANTRY_LOCATION_GARDEN", inSeason = false }, Ct)); // growing: not on hand

        var result = await ReadAsync(await parent.GetAsync($"/v1/recipes:match?ingredients={veg}&ingredients=feta{tag}", Ct));
        var ids = result["matches"]!.AsArray().Select(m => m!["recipeId"]!.GetValue<string>()).ToList();
        Assert.Equal([both, onePantry, one], ids);
        var soup = result["matches"]!.AsArray()[1]!;
        Assert.Empty(soup["missing"]?.AsArray() ?? []); // stock is in the fridge
        var slice = result["matches"]!.AsArray()[2]!;
        Assert.Equal(3, slice["missing"]!.AsArray().Count); // flour, eggs, and cheese that's still growing

        Assert.Equal(HttpStatusCode.BadRequest, (await parent.GetAsync("/v1/recipes:match", Ct)).StatusCode);
    }

    [Fact]
    public async Task What_we_have_starts_ticked_on_the_shopping_list_and_can_be_unticked()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var saturday = new DateOnly(2130, 1, 7).AddDays(7 * Random.Shared.Next(1, 500)).ToString("yyyy-MM-dd");
        var recipe = (await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Stir fry {tag}", servings = 4,
            ingredients = new object[] { new { name = $"{tag} zucchinis", quantity = 2.0 }, new { name = $"{tag} soy", quantity = 2.0, unit = "tbsp" } },
        }, Ct)))["id"]!.GetValue<string>();
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = $"{tag} zucchini", location = "PANTRY_LOCATION_GARDEN", inSeason = true }, Ct));

        JsonNode Item(JsonNode list, string key) => list["items"]!.AsArray().Single(i => i!["key"]!.GetValue<string>() == key)!;
        var list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct));
        Assert.True(Item(list, $"{tag} zucchini")["checked"]!.GetValue<bool>());
        Assert.Equal("Garden", Item(list, $"{tag} zucchini")["onHand"]!.GetValue<string>());
        Assert.False(Item(list, $"{tag} soy")["checked"]?.GetValue<bool>() ?? false);

        // Running low: untick it, and it stays on the list to buy.
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{saturday}/shopping-list:check", new { key = $"{tag} zucchini", @checked = false }, Ct));
        list = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct));
        Assert.False(Item(list, $"{tag} zucchini")["checked"]?.GetValue<bool>() ?? false);
    }

    [Fact]
    public async Task The_built_in_guides_time_a_3kg_rib_eye_and_parents_can_tune_them()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var profiles = (await ReadAsync(await child.GetAsync("/v1/roast-profiles", Ct)))["profiles"]!.AsArray();
        Assert.True(profiles.Count >= 14);
        var ribEye = profiles.Single(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye"))!;
        var id = ribEye["id"]!.GetValue<string>();

        var three = (await ReadAsync(await child.GetAsync($"/v1/roast-profiles/{id}:plan?weightGrams=3000&doneness=DONENESS_RARE&serveTime=2030-06-01T08:30:00Z", Ct)))!;
        var two = (await ReadAsync(await child.GetAsync($"/v1/roast-profiles/{id}:plan?weightGrams=2000&doneness=DONENESS_RARE", Ct)))!;
        Assert.Equal(90, three["ovenMinutes"]!.GetValue<int>());
        Assert.Equal(60, two["ovenMinutes"]!.GetValue<int>());
        var steps = three["steps"]!.AsArray();
        Assert.Equal("ROAST_STEP_KIND_BENCH", steps[0]!["kind"]!.GetValue<string>());
        Assert.Equal("2030-06-01T08:30:00Z", steps[^1]!["startTime"]!.GetValue<string>());

        Assert.Equal(HttpStatusCode.BadRequest, (await child.GetAsync($"/v1/roast-profiles/{id}:plan?weightGrams=3000&doneness=DONENESS_MEDIUM_WELL", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PutAsJsonAsync($"/v1/roast-profiles/{id}", ribEye, Ct)).StatusCode);

        var mine = await ReadAsync(await parent.PostAsJsonAsync("/v1/roast-profiles", new
        {
            name = $"Our oven rib eye {Tag()}", ovenC = 190, benchMinutes = 30, restMinutes = 15,
            timings = new[] { new { doneness = "DONENESS_MEDIUM_RARE", minutesPerKg = 35.0, targetCoreC = 57 } },
        }, Ct));
        var tooLong = mine.DeepClone();
        tooLong["benchMinutes"] = 180;
        var refused = await parent.PutAsJsonAsync($"/v1/roast-profiles/{mine["id"]}", tooLong, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("2 hours", await refused.Content.ReadAsStringAsync(Ct));

        var recipe = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title = $"Roast {Tag()}", servings = 6, roastProfileId = mine["id"]!.GetValue<string>() }, Ct));
        Assert.Equal(mine["id"]!.GetValue<string>(), recipe["roastProfileId"]!.GetValue<string>());
        await ReadAsync(await parent.DeleteAsync($"/v1/roast-profiles/{mine["id"]}", Ct));
        var after = await ReadAsync(await parent.GetAsync($"/v1/recipes/{recipe["id"]}", Ct));
        Assert.Equal("", after["roastProfileId"]?.GetValue<string>() ?? ""); // the recipe stays; its timer goes
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync("/v1/recipes", new { title = "x", servings = 1, roastProfileId = Guid.NewGuid() }, Ct)).StatusCode);
    }
}
