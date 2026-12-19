using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>A batch records how it's packed and which part of the meal it is, and the planned meal says the part.</summary>
[Collection(MiseCollection.Name)]
public class FreezerContainersApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode node, string name) => node[name]?.GetValue<int>() ?? 0;

    private static async Task<JsonNode> BatchAsync(HttpClient client, string id) =>
        (await ReadAsync(await client.GetAsync("/v1/freezer-batches?includeEmpty=true", Ct)))["batches"]!.AsArray().Single(b => Text(b!, "id") == id)!;

    [Fact]
    public async Task A_batch_keeps_its_containers_and_part_as_it_is_eaten()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var name = $"Bolognese {Guid.NewGuid():N}"[..16];
        var id = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches",
            new { name, portions = 6, portionsPerContainer = 2, part = "  Just the ragu, no pasta " }, Ct)), "id");

        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = "2043-01-06", slot = "MEAL_SLOT_DINNER", freezerBatchId = id, servings = 2 }, Ct));

        Assert.Equal("Just the ragu, no pasta", Text(entry, "frozenPart"));
        var batch = await BatchAsync(parent, id);
        Assert.Equal((4, 2, "Just the ragu, no pasta"), (Int(batch, "portions"), Int(batch, "portionsPerContainer"), Text(batch, "part")));

        // An edit replaces both; leaving them out clears them.
        await ReadAsync(await parent.PutAsJsonAsync($"/v1/freezer-batches/{id}", new { id, name, portions = 4 }, Ct));
        batch = await BatchAsync(parent, id);
        Assert.Equal((0, ""), (Int(batch, "portionsPerContainer"), Text(batch, "part")));
    }

    [Theory]
    [InlineData(101, 0, "portions_per_container")]
    [InlineData(-1, 0, "portions_per_container")]
    [InlineData(2, 101, "part")]
    public async Task Containers_and_part_are_checked(int each, int partLength, string field)
    {
        var parent = await fixture.ApiClientAsync("parent");
        var response = await parent.PostAsJsonAsync("/v1/freezer-batches",
            new { name = "Soup", portions = 4, portionsPerContainer = each, part = new string('a', partLength) }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await response.Content.ReadAsStringAsync(Ct));
    }
}
