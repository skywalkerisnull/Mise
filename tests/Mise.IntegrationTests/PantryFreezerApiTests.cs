using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>Single frozen ingredients (peas, puff pastry) kept on the pantry list in the freezer location.</summary>
[Collection(MiseCollection.Name)]
public class PantryFreezerApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text.Length == 0 ? "{}" : text)!;
    }

    [Fact]
    public async Task Frozen_peas_save_list_count_for_what_we_can_make_and_come_off_the_shopping_list()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Guid.NewGuid().ToString("N")[..8];
        var peas = $"{tag} peas";

        var saved = await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = peas, location = "PANTRY_LOCATION_FREEZER", inSeason = true }, Ct));
        Assert.Equal("PANTRY_LOCATION_FREEZER", saved["location"]!.GetValue<string>());
        Assert.False(saved["inSeason"]?.GetValue<bool>() ?? false); // only garden items are in season

        var listed = (await ReadAsync(await parent.GetAsync("/v1/pantry-items", Ct)))["items"]!.AsArray()
            .Single(i => i!["id"]!.GetValue<string>() == saved["id"]!.GetValue<string>())!;
        Assert.Equal("PANTRY_LOCATION_FREEZER", listed["location"]!.GetValue<string>());

        // What can we make: the frozen peas count as on hand.
        var recipe = (await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Pea risotto {tag}", servings = 4,
            ingredients = new object[] { new { name = $"rice{tag}", quantity = 300.0, unit = "g" }, new { name = peas, quantity = 1.0, unit = "cup" } },
        }, Ct)))["id"]!.GetValue<string>();
        var match = (await ReadAsync(await parent.GetAsync($"/v1/recipes:match?ingredients=rice{tag}", Ct)))["matches"]!.AsArray()
            .Single(m => m!["recipeId"]!.GetValue<string>() == recipe)!;
        Assert.Empty(match["missing"]?.AsArray() ?? []);

        // The shopping list ticks them off, saying they're in the freezer.
        var saturday = new DateOnly(2032, 1, 3).AddDays(7 * Random.Shared.Next(1, 500)).ToString("yyyy-MM-dd");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct));
        var item = (await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct)))["items"]!.AsArray()
            .Single(i => i!["key"]!.GetValue<string>() == $"{tag} pea")!;
        Assert.True(item["checked"]!.GetValue<bool>());
        Assert.Equal("Freezer", item["onHand"]!.GetValue<string>());
    }
}
