using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class TakeawayApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week, clear of the other plan tests' weeks.
    private static string FreshSaturday() =>
        new DateOnly(2035, 1, 6).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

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

    private static async Task<JsonNode> CreateAsync(HttpClient parent, string name, string menuUrl = "", string note = "") =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/takeaway-places", new { name, menuUrl, note }, Ct));

    private static async Task<JsonArray> ListAsync(HttpClient client) =>
        (await ReadAsync(await client.GetAsync("/v1/takeaway-places", Ct)))["places"]!.AsArray();

    private static async Task<JsonNode> PlanAsync(HttpClient parent, string date, string placeId, string status = "MEAL_ENTRY_STATUS_PLANNED") =>
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date, slot = "MEAL_SLOT_DINNER", kind = "MEAL_KIND_TAKEAWAY", takeawayPlaceId = placeId, status }, Ct));

    [Fact]
    public async Task A_parent_manages_places_and_everyone_can_read_them()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var name = $"Thai Orchid {Tag()}";

        var created = await CreateAsync(parent, $"  {name} ", "https://thai.example/menu", "Pad see ew");
        var id = Text(created, "id");
        Assert.Equal(name, Text(created, "name"));
        Assert.Equal(0, created["orderCount"]?.GetValue<int>() ?? 0);

        var updated = await ReadAsync(await parent.PutAsJsonAsync($"/v1/takeaway-places/{id}",
            new { name = $"{name} Express", menuUrl = "", note = "Green curry" }, Ct));
        Assert.Equal($"{name} Express", Text(updated, "name"));
        Assert.Equal("", Text(updated, "menuUrl"));
        Assert.Equal("Green curry", Text(updated, "note"));

        var seen = (await ListAsync(child)).Single(p => Text(p!, "id") == id)!;
        Assert.Equal($"{name} Express", Text(seen, "name"));

        Assert.Equal(HttpStatusCode.Forbidden, (await child.PostAsJsonAsync("/v1/takeaway-places", new { name = $"Kid's pick {Tag()}" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.PutAsJsonAsync($"/v1/takeaway-places/{id}", new { name = "Renamed" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await child.DeleteAsync($"/v1/takeaway-places/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await (await fixture.ApiClientAsync(null)).GetAsync("/v1/takeaway-places", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await parent.DeleteAsync($"/v1/takeaway-places/{id}", Ct)).StatusCode);
        Assert.DoesNotContain(await ListAsync(parent), p => Text(p!, "id") == id);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.DeleteAsync($"/v1/takeaway-places/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.PutAsJsonAsync($"/v1/takeaway-places/{Guid.NewGuid()}", new { name = $"Ghost {Tag()}" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Place_names_are_unique_ignoring_case()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var first = await CreateAsync(parent, $"Thai Orchid {tag}");
        var other = await CreateAsync(parent, $"Pho House {tag}");

        Assert.Contains("name", await FieldViolationsAsync(await parent.PostAsJsonAsync("/v1/takeaway-places", new { name = $"thai   ORCHID {tag}" }, Ct)));
        Assert.Contains("name", await FieldViolationsAsync(await parent.PutAsJsonAsync($"/v1/takeaway-places/{Text(other, "id")}", new { name = $"THAI orchid {tag}" }, Ct)));

        // Renaming a place to a different case of its own name is fine.
        var renamed = await ReadAsync(await parent.PutAsJsonAsync($"/v1/takeaway-places/{Text(first, "id")}", new { name = $"THAI ORCHID {tag}" }, Ct));
        Assert.Equal($"THAI ORCHID {tag}", Text(renamed, "name"));
    }

    [Fact]
    public async Task Order_count_counts_planned_takeaway_nights_up_to_today()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        // Named so it would sort after the unordered place by name: the count must put it first.
        var ordered = Text(await CreateAsync(parent, $"Zorba's {tag}"), "id");
        var never = Text(await CreateAsync(parent, $"Abbey Road Fish {tag}"), "id");

        await PlanAsync(parent, "2020-03-07", ordered);
        await PlanAsync(parent, "2020-03-14", ordered);
        await PlanAsync(parent, "2020-03-21", ordered, "MEAL_ENTRY_STATUS_CANDIDATE"); // an option, not an order
        await PlanAsync(parent, FreshSaturday(), ordered); // not yet

        var places = await ListAsync(parent);
        var place = places.Single(p => Text(p!, "id") == ordered)!;
        Assert.Equal(2, place["orderCount"]!.GetValue<int>());
        Assert.Equal("2020-03-14", Text(place, "lastOrdered"));
        Assert.Equal("", Text(places.Single(p => Text(p!, "id") == never)!, "lastOrdered"));

        var ids = places.Select(p => Text(p!, "id")).ToList();
        Assert.True(ids.IndexOf(ordered) < ids.IndexOf(never), "the most-ordered place comes first");
    }

    [Fact]
    public async Task Deleting_a_place_leaves_its_nights_on_the_plan()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var name = $"Rosso's Pizza {Tag()}";
        var place = Text(await CreateAsync(parent, name, "https://rossos.example"), "id");
        var saturday = FreshSaturday();
        var entry = Text(await PlanAsync(parent, saturday, place), "id");

        Assert.Equal(HttpStatusCode.OK, (await parent.DeleteAsync($"/v1/takeaway-places/{place}", Ct)).StatusCode);

        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}", Ct));
        var night = week["entries"]!.AsArray().Single(e => Text(e!, "id") == entry)!;
        Assert.Equal("MEAL_KIND_TAKEAWAY", Text(night, "kind"));
        Assert.Equal(name, Text(night, "recipeTitle"));
        Assert.Equal("", Text(night, "takeawayPlaceId"));
        Assert.Equal("", Text(night, "menuUrl"));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    [InlineData("//evil.example")]
    public async Task A_javascript_menu_link_is_rejected(string menuUrl)
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/takeaway-places", new { name = $"Sketchy {Tag()}", menuUrl }, Ct);

        Assert.Contains("menu_url", await FieldViolationsAsync(response));
    }
}
