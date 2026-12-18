using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>
/// A household nobody is in yet: a fresh install, or one just upgraded whose sign-ins haven't been claimed. It gets a
/// database of its own, since every other test fills the shared one with people.
/// </summary>
[CollectionDefinition(Name)]
public sealed class EmptyHouseholdCollection : ICollectionFixture<MiseFixture>
{
    public const string Name = "empty-household";
}

/// <summary>With nobody in the household, a planned freezer meal takes up to 4 of what's left.</summary>
[Collection(EmptyHouseholdCollection.Name)]
public class EmptyHouseholdApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode node, string name) => node[name]?.GetValue<int>() ?? 0;

    private static async Task<string> BatchAsync(HttpClient parent, int portions) =>
        Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Soup{Tag()}", portions }, Ct)), "id");

    private static async Task<int> LeftAsync(HttpClient client, string batchId)
    {
        var list = await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct));
        return Int(list["batches"]!.AsArray().Single(b => Text(b!, "id") == batchId)!, "portions");
    }

    private async Task<HttpClient> EmptyHouseholdParentAsync()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var people = await ReadAsync(await parent.GetAsync("/v1/people", Ct));
        Assert.Empty(people["people"]?.AsArray() ?? []);
        return parent;
    }

    [Fact]
    public async Task Planning_a_freezer_meal_takes_up_to_four()
    {
        var parent = await EmptyHouseholdParentAsync();
        var batch = await BatchAsync(parent, 6);

        var dinner = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(new DateOnly(2041, 3, 2)), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch }, Ct));

        Assert.Equal(4, Int(dinner, "servings"));
        Assert.Equal(2, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task Planning_a_freezer_meal_takes_no_more_than_is_left()
    {
        var parent = await EmptyHouseholdParentAsync();
        var batch = await BatchAsync(parent, 3);

        var dinner = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(new DateOnly(2041, 3, 3)), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch }, Ct));

        Assert.Equal(3, Int(dinner, "servings"));
        Assert.Equal(0, await LeftAsync(parent, batch));
    }

    [Fact]
    public async Task Choosing_a_freezer_option_takes_up_to_four()
    {
        var parent = await EmptyHouseholdParentAsync();
        var batch = await BatchAsync(parent, 6);
        var option = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(new DateOnly(2041, 3, 4)), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, status = "MEAL_ENTRY_STATUS_CANDIDATE" }, Ct));
        Assert.Equal(6, await LeftAsync(parent, batch));

        var chosen = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{Text(option, "id")}:choose", new { }, Ct));

        Assert.Equal(4, Int(chosen, "servings"));
        Assert.Equal(2, await LeftAsync(parent, batch));
    }
}
