using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>"Pick from these" groups on a recipe's lines, over REST.</summary>
[Collection(MiseCollection.Name)]
public class RecipePickGroupApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonNode.Parse(text)!;
    }

    private static List<(string Name, string Group, bool Picked)> Lines(JsonNode recipe) =>
        [.. recipe["ingredients"]!.AsArray().Select(i => (i!["name"]!.GetValue<string>(), i["pickGroup"]?.GetValue<string>() ?? "", i["pickedByDefault"]?.GetValue<bool>() ?? false))];

    [Fact]
    public async Task A_pick_one_group_is_parsed_and_kept()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var parsed = await ReadAsync(await parent.PostAsJsonAsync("/v1/ingredients:parse", new { lines = new[] { "Pick one from Chicken:", "750 g chicken thighs", "? 750 g chicken breast", "", "salt" } }, Ct));
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = "Curry " + Guid.NewGuid().ToString("N")[..8], servings = 4, ingredients = parsed["ingredients"]!.DeepClone(), steps = new[] { "Cook." },
        }, Ct));

        var fetched = await ReadAsync(await parent.GetAsync($"/v1/recipes/{created["id"]!.GetValue<string>()}", Ct));
        Assert.Equal([("chicken thighs", "Chicken", true), ("chicken breast", "Chicken", false), ("salt", "", false)], Lines(fetched));
        Assert.Equal([true, true, false], fetched["ingredients"]!.AsArray().Select(i => i!["pickOne"]?.GetValue<bool>() ?? false));
    }

    [Fact]
    public async Task A_recipes_pick_groups_round_trip_through_create_get_and_update()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var title = "Roast lamb " + Guid.NewGuid().ToString("N")[..8];

        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new object[]
            {
                new { name = "lamb leg" },
                new { name = "pumpkin", pickGroup = " Vegetables ", pickedByDefault = true },
                new { name = "carrot", pickGroup = "Vegetables", pickedByDefault = false },
                new { name = "salt", pickedByDefault = true },
            },
            steps = new[] { "Roast." },
        }, Ct));
        var id = created["id"]!.GetValue<string>();
        List<(string, string, bool)> expected = [("lamb leg", "", false), ("pumpkin", "Vegetables", true), ("carrot", "Vegetables", false), ("salt", "", false)];
        Assert.Equal(expected, Lines(created));

        var fetched = await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct));
        Assert.Equal(expected, Lines(fetched));

        var updated = await ReadAsync(await parent.PutAsJsonAsync($"/v1/recipes/{id}", new
        {
            id,
            title,
            servings = 4,
            ingredients = new object[]
            {
                new { name = "lamb leg" },
                new { name = "pumpkin", pickGroup = "Vegetables", pickedByDefault = false },
                new { name = "parsnip", pickGroup = "Vegetables", pickedByDefault = true },
            },
            steps = new[] { "Roast." },
        }, Ct));
        List<(string, string, bool)> after = [("lamb leg", "", false), ("pumpkin", "Vegetables", false), ("parsnip", "Vegetables", true)];
        Assert.Equal(after, Lines(updated));
        Assert.Equal(after, Lines(await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct))));

        await parent.DeleteAsync($"/v1/recipes/{id}", Ct);
    }

    [Fact]
    public async Task A_pick_group_name_over_50_characters_is_a_field_violation()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = "Too long",
            servings = 4,
            ingredients = new[] { new { name = "pumpkin", pickGroup = new string('v', 51), pickedByDefault = true } },
        }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Contains("ingredients", body["details"]!.AsArray().SelectMany(d => d!["fieldViolations"]?.AsArray() ?? []).Select(v => v!["field"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Parsing_lines_reads_pick_from_headings_and_question_marks()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var body = await ReadAsync(await parent.PostAsJsonAsync("/v1/ingredients:parse", new
        {
            lines = new[] { "1 kg lamb leg", "Pick from Vegetables:", "500g pumpkin", "? 2 carrots, chopped", "", "salt" },
        }, Ct));

        var parsed = body["ingredients"]!.AsArray();
        Assert.Equal([("lamb leg", "", false), ("pumpkin", "Vegetables", true), ("carrots", "Vegetables", false), ("salt", "", false)], Lines(body));
        Assert.Equal("2 carrots, chopped", parsed[2]!["originalText"]!.GetValue<string>());
        Assert.Equal("g", parsed[1]!["unit"]!.GetValue<string>());
    }
}
