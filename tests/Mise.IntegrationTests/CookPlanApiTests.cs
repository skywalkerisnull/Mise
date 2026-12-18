using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary><c>GET /v1/recipes/{id}/cook-plan</c>: scaled ingredients and step times, for any member.</summary>
[Collection(MiseCollection.Name)]
public class CookPlanApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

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

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static object Fixed(string text, int minutes) => new { text, timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes } };

    private static object Untimed(string text) => new { text };

    private static async Task<string> BologneseAsync(HttpClient parent)
    {
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Bolognese {Tag()}",
            servings = 4,
            prepMinutes = 20,
            cookMinutes = 60,
            ingredients = new object[]
            {
                new { quantity = 500.0, unit = "g", name = "beef mince", originalText = "500 g beef mince" },
                new { quantity = 400.0, unit = "g", name = "spaghetti", originalText = "400 g spaghetti" },
                new { name = "parmesan", note = "to serve", originalText = "parmesan, to serve" },
            },
            method = new[]
            {
                Untimed("Dice the onion, carrot and celery."), Untimed("Heat the oil."), Fixed("Soften the vegetables.", 8),
                Fixed("Brown the mince.", 8), Untimed("Add the tomatoes and stock."), Fixed("Simmer.", 45),
                Fixed("Cook the spaghetti.", 10), Untimed("Drain and toss."), Untimed("Serve with parmesan."),
            },
        }, Ct));
        return Text(created, "id");
    }

    [Fact]
    public async Task A_child_gets_a_cook_plan()
    {
        var id = await BologneseAsync(await fixture.ApiClientAsync("parent"));
        var child = await fixture.ApiClientAsync("child");

        var plan = await ReadAsync(await child.GetAsync($"/v1/recipes/{id}/cook-plan?servings=5&serveTime=2026-12-20T08:30:00Z", Ct));

        Assert.Equal(1.25, plan["scale"]!.GetValue<double>());
        Assert.Equal(625, plan["ingredients"]![0]!["quantity"]!.GetValue<double>());
        Assert.Equal("2026-12-20T08:20:00Z", Text(plan["steps"]![6], "startTime"));
        Assert.Equal("2026-12-20T07:10:00Z", Text(plan, "startTime"));
        Assert.Equal(80, plan["totalMinutes"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_roast_recipe_needs_a_weight()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var profiles = (await ReadAsync(await parent.GetAsync("/v1/roast-profiles", Ct)))["profiles"]!.AsArray();
        var ribEye = Text(profiles.First(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye")), "id");
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Rib eye {Tag()}",
            servings = 6,
            roastProfileId = ribEye,
            method = new object[]
            {
                new { text = "Into the oven", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_OVEN" } },
                Untimed("Carve and serve"),
            },
        }, Ct));
        var id = Text(created, "id");

        Assert.Contains("weight_grams", await FieldViolationsAsync(await parent.GetAsync($"/v1/recipes/{id}/cook-plan", Ct)));

        var plan = await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}/cook-plan?weightGrams=3000&doneness=DONENESS_RARE", Ct));
        Assert.Equal(90, plan["roast"]!["ovenMinutes"]!.GetValue<int>());
        Assert.Equal(90, plan["steps"]![0]!["minutes"]!.GetValue<int>());
        Assert.Equal("DONENESS_RARE", Text(plan, "doneness"));
    }

    [Fact]
    public async Task Start_now_starts_about_now()
    {
        var id = await BologneseAsync(await fixture.ApiClientAsync("parent"));
        var before = DateTimeOffset.UtcNow;

        var plan = await ReadAsync(await (await fixture.ApiClientAsync("child")).GetAsync($"/v1/recipes/{id}/cook-plan", Ct));

        var start = DateTimeOffset.Parse(Text(plan, "startTime"), CultureInfo.InvariantCulture);
        Assert.InRange(start, before.AddMinutes(-2), before.AddMinutes(2));
        Assert.Equal(start.AddMinutes(80), DateTimeOffset.Parse(Text(plan, "serveTime"), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Serve_and_start_time_together_are_400()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var id = await BologneseAsync(parent);

        var response = await parent.GetAsync($"/v1/recipes/{id}/cook-plan?serveTime=2026-12-20T08:30:00Z&startTime=2026-12-20T07:00:00Z", Ct);

        Assert.Contains("serve_time", await FieldViolationsAsync(response));
    }

    [Fact]
    public async Task Cook_plans_list_each_steps_ingredients()
    {
        var id = await BologneseAsync(await fixture.ApiClientAsync("parent"));

        var plan = await ReadAsync(await (await fixture.ApiClientAsync("child")).GetAsync($"/v1/recipes/{id}/cook-plan", Ct));

        var steps = plan["steps"]!.AsArray();
        int[] Indexes(int step) => steps[step]!["ingredientIndexes"]?.AsArray().Select(n => n!.GetValue<int>()).ToArray() ?? [];
        Assert.Empty(Indexes(0));
        Assert.Equal([0], Indexes(3)); // "Brown the mince." takes the beef mince
        Assert.Equal([1], Indexes(6)); // "Cook the spaghetti."
        Assert.Equal([2], Indexes(8)); // "Serve with parmesan."
        Assert.All(steps, s => Assert.Equal("", Text(s, "claimedByPersonId")));
    }

    [Fact]
    public async Task An_unknown_recipe_is_404()
    {
        var client = await fixture.ApiClientAsync("child");

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/v1/recipes/{Guid.NewGuid()}/cook-plan", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/v1/recipes/not-a-guid/cook-plan", Ct)).StatusCode);
    }

    [Fact]
    public async Task Signed_out_is_401()
    {
        var anonymous = await fixture.ApiClientAsync(null);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/v1/recipes/{Guid.NewGuid()}/cook-plan", Ct)).StatusCode);
    }
}
