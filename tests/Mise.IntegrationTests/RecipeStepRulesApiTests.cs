using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

/// <summary>Step timing rules on <c>Recipe.method</c>: storage, the <c>steps</c> mirror and carry-over for steps-only clients.</summary>
[Collection(MiseCollection.Name)]
public class RecipeStepRulesApiTests(MiseFixture fixture)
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

    // Proto3 JSON leaves zero values out, so a missing field reads as zero.
    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";
    private static int Int(JsonNode? node, string name) => node?[name]?.GetValue<int>() ?? 0;
    private static double Double(JsonNode? node, string name) => node?[name]?.GetValue<double>() ?? 0;
    private static string Appliance(JsonNode? step) => Text(step, "appliance") is { Length: > 0 } a ? a : "APPLIANCE_UNSPECIFIED";
    private static JsonNode Timing(JsonNode recipe, int i) => recipe["method"]![i]!["timing"]!;

    private async Task<string> RibEyeAsync(HttpClient client)
    {
        var profiles = (await ReadAsync(await client.GetAsync("/v1/roast-profiles", Ct)))["profiles"]!.AsArray();
        return Text(profiles.First(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye")), "id");
    }

    private static object[] RuledMethod() =>
    [
        new { text = "Soften", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 8 } },
        new { text = "Roast", timing = new { kind = "STEP_TIMING_KIND_PER_KG", minutesPerKg = 22.0, plusMinutes = 20 } },
        new { text = "Rest", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_REST" } },
    ];

    [Fact]
    public async Task Rules_round_trip_and_mirror_into_steps()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var roast = await RibEyeAsync(parent);
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Rib eye {Tag()}", servings = 6, roastProfileId = roast, method = RuledMethod() }, Ct));

        var got = await ReadAsync(await parent.GetAsync($"/v1/recipes/{Text(created, "id")}", Ct));

        Assert.Equal("STEP_TIMING_KIND_FIXED", Text(Timing(got, 0), "kind"));
        Assert.Equal(8, Int(Timing(got, 0), "minutes"));
        Assert.Equal("STEP_TIMING_KIND_PER_KG", Text(Timing(got, 1), "kind"));
        Assert.Equal(22, Double(Timing(got, 1), "minutesPerKg"));
        Assert.Equal(20, Int(Timing(got, 1), "plusMinutes"));
        Assert.Equal(0, Int(Timing(got, 1), "minutes"));
        Assert.Equal("STEP_TIMING_KIND_ROAST_GUIDE", Text(Timing(got, 2), "kind"));
        Assert.Equal("ROAST_STAGE_REST", Text(Timing(got, 2), "roastStage"));
        Assert.Equal(["Soften", "Roast", "Rest"], got["steps"]!.AsArray().Select(s => s!.GetValue<string>()));
        Assert.Equal(["Soften", "Roast", "Rest"], got["method"]!.AsArray().Select(s => Text(s, "text")));
    }

    [Fact]
    public async Task Unspecified_means_none_and_oven()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var roast = await RibEyeAsync(parent);
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Roast {Tag()}",
            servings = 4,
            roastProfileId = roast,
            method = new object[]
            {
                new { text = "Season" },
                new { text = "Roast", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE" } },
            },
        }, Ct));

        Assert.Equal("STEP_TIMING_KIND_NONE", Text(Timing(created, 0), "kind"));
        Assert.Equal("ROAST_STAGE_OVEN", Text(Timing(created, 1), "roastStage"));

        var stepsOnly = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Toast {Tag()}", servings = 1, steps = new[] { "Toast the bread.", " ", "Butter it." } }, Ct));
        Assert.Equal(["Toast the bread.", "Butter it."], stepsOnly["method"]!.AsArray().Select(s => Text(s, "text")));
        Assert.All(stepsOnly["method"]!.AsArray(), s => Assert.Equal("STEP_TIMING_KIND_NONE", Text(s!["timing"], "kind")));
    }

    [Fact]
    public async Task A_steps_only_update_keeps_unchanged_steps_timers()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var roast = await RibEyeAsync(parent);
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Rib eye {Tag()}", servings = 6, roastProfileId = roast, method = RuledMethod() }, Ct));
        var id = Text(created, "id");

        var updated = await ReadAsync(await parent.PutAsJsonAsync($"/v1/recipes/{id}", new
        {
            id,
            title = Text(created, "title"),
            servings = 6,
            roastProfileId = roast,
            steps = new[] { "Soften", "Roast changed", "Rest" },
        }, Ct));

        Assert.Equal("STEP_TIMING_KIND_FIXED", Text(Timing(updated, 0), "kind"));
        Assert.Equal(8, Int(Timing(updated, 0), "minutes"));
        Assert.Equal("STEP_TIMING_KIND_NONE", Text(Timing(updated, 1), "kind"));
        Assert.Equal("Roast changed", Text(updated["method"]![1], "text"));
        Assert.Equal("STEP_TIMING_KIND_ROAST_GUIDE", Text(Timing(updated, 2), "kind"));
        Assert.Equal("ROAST_STAGE_REST", Text(Timing(updated, 2), "roastStage"));
    }

    [Fact]
    public async Task Bad_rules_are_400_on_method()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Stew {Tag()}",
            servings = 4,
            method = new[] { new { text = "Simmer", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 0 } } },
        }, Ct);

        Assert.Contains("method", await FieldViolationsAsync(response));
    }

    [Fact]
    public async Task Children_cannot_change_rules()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Stew {Tag()}", servings = 4, method = new[] { new { text = "Simmer" } } }, Ct));
        var id = Text(created, "id");

        var response = await child.PutAsJsonAsync($"/v1/recipes/{id}", new
        {
            id,
            title = Text(created, "title"),
            servings = 4,
            method = new[] { new { text = "Simmer", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 45 } } },
        }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var after = await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct));
        Assert.Equal("STEP_TIMING_KIND_NONE", Text(Timing(after, 0), "kind"));
    }

    [Fact]
    public async Task Deleting_the_roast_guide_leaves_its_steps_untimed()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var profile = await ReadAsync(await parent.PostAsJsonAsync("/v1/roast-profiles", new
        {
            name = $"Our oven lamb {Tag()}", ovenC = 180, benchMinutes = 30, restMinutes = 15,
            timings = new[] { new { doneness = "DONENESS_MEDIUM_RARE", minutesPerKg = 40.0, targetCoreC = 57 } },
        }, Ct));
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Lamb {Tag()}",
            servings = 6,
            roastProfileId = Text(profile, "id"),
            method = new[] { new { text = "Roast", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_OVEN" } } },
        }, Ct));

        await ReadAsync(await parent.DeleteAsync($"/v1/roast-profiles/{Text(profile, "id")}", Ct));

        var after = await ReadAsync(await parent.GetAsync($"/v1/recipes/{Text(created, "id")}", Ct));
        Assert.Equal("", Text(after, "roastProfileId"));
        Assert.Equal("STEP_TIMING_KIND_ROAST_GUIDE", Text(Timing(after, 0), "kind"));
    }

    [Fact]
    public async Task A_steps_appliance_and_temperature_round_trip_through_create_get_and_update()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Wedges {Tag()}",
            servings = 4,
            method = new object[]
            {
                new { text = "Toss in oil" },
                new { text = "Bake", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 30 }, appliance = "APPLIANCE_OVEN", celsius = 200 },
                new { text = "Crisp", appliance = "APPLIANCE_AIR_FRYER" },
            },
        }, Ct));
        var id = Text(created, "id");

        var got = await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct));
        var method = got["method"]!.AsArray();
        Assert.Equal("APPLIANCE_UNSPECIFIED", Appliance(method[0]));
        Assert.Equal(0, Int(method[0], "celsius"));
        Assert.Equal("APPLIANCE_OVEN", Appliance(method[1]));
        Assert.Equal(200, Int(method[1], "celsius"));
        Assert.Equal(30, Int(Timing(got, 1), "minutes"));
        Assert.Equal("APPLIANCE_AIR_FRYER", Appliance(method[2]));
        Assert.Equal(0, Int(method[2], "celsius"));

        await ReadAsync(await parent.PutAsJsonAsync($"/v1/recipes/{id}", new
        {
            id,
            title = Text(created, "title"),
            servings = 4,
            method = new object[]
            {
                new { text = "Toss in oil" },
                new { text = "Bake", appliance = "APPLIANCE_OVEN", celsius = 220 },
                new { text = "Crisp", appliance = "APPLIANCE_AIR_FRYER", celsius = 180 },
            },
        }, Ct));

        var after = (await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct)))["method"]!.AsArray();
        Assert.Equal([("APPLIANCE_UNSPECIFIED", 0), ("APPLIANCE_OVEN", 220), ("APPLIANCE_AIR_FRYER", 180)], after.Select(s => (Appliance(s), Int(s, "celsius"))));

        // A steps-only client keeps what an unchanged step cooks in.
        var stepsOnly = (await ReadAsync(await parent.PutAsJsonAsync($"/v1/recipes/{id}", new
        {
            id, title = Text(created, "title"), servings = 4, steps = new[] { "Toss in oil", "Bake", "Crisp changed" },
        }, Ct)))["method"]!.AsArray();
        Assert.Equal([("APPLIANCE_UNSPECIFIED", 0), ("APPLIANCE_OVEN", 220), ("APPLIANCE_UNSPECIFIED", 0)], stepsOnly.Select(s => (Appliance(s), Int(s, "celsius"))));
    }

    [Theory]
    [InlineData("APPLIANCE_OVEN", 301)]
    [InlineData("APPLIANCE_OVEN", 10)]
    [InlineData("APPLIANCE_UNSPECIFIED", 200)]
    public async Task Bad_temperatures_are_400_on_method(string appliance, int celsius)
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Bake {Tag()}",
            servings = 4,
            method = new[] { new { text = "Bake", appliance, celsius } },
        }, Ct);

        Assert.Contains("method", await FieldViolationsAsync(response));
    }
}
