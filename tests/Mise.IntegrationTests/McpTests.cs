using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Mise.IntegrationTests;

/// <summary>The MCP server (ADR-0008), driven by the SDK's own client with real tokens.</summary>
[Collection(MiseCollection.Name)]
public class McpTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private async Task<McpClient> ConnectAsync(string role) => await McpClient.CreateAsync(
        new HttpClientTransport(new HttpClientTransportOptions { Endpoint = new Uri("http://localhost/mcp"), TransportMode = HttpTransportMode.StreamableHttp },
            await fixture.ApiClientAsync(role), ownsHttpClient: true), cancellationToken: Ct);

    private static async Task<(bool Failed, string Text)> CallAsync(McpClient client, string tool, object? arguments = null)
    {
        var values = arguments?.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(arguments));
        var result = await client.CallToolAsync(tool, values, cancellationToken: Ct);
        return (result.IsError == true, string.Join("\n", result.Content.OfType<TextContentBlock>().Select(c => c.Text)));
    }

    private static async Task<JsonNode> ReadAsync(McpClient client, string tool, object? arguments = null)
    {
        var (failed, text) = await CallAsync(client, tool, arguments);
        Assert.False(failed, $"{tool}: {text}");
        return JsonNode.Parse(text)!;
    }

    [Fact]
    public async Task Without_a_token_it_says_where_to_sign_in_and_nothing_else()
    {
        var client = fixture.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var refused = await client.PostAsync("/mcp", new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        var challenge = refused.Headers.WwwAuthenticate.ToString();
        Assert.Contains("resource_metadata=\"http://localhost/.well-known/oauth-protected-resource/mcp\"", challenge);

        var metadata = JsonNode.Parse(await client.GetStringAsync("/.well-known/oauth-protected-resource/mcp", Ct))!;
        Assert.Equal(fixture.Issuer, (string)metadata["authorization_servers"]![0]!);
        Assert.Equal("http://localhost/mcp", (string)metadata["resource"]!);
    }

    [Fact]
    public async Task A_signed_in_browser_or_someone_outside_the_household_gets_nowhere()
    {
        var browser = await fixture.PageClientAsync("Mcp" + Tag());
        using var body = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}", Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsync("/mcp", body, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await fixture.ApiClientAsync("nobody")).PostAsync("/mcp", body, Ct)).StatusCode);
    }

    [Fact]
    public async Task Every_tool_says_what_it_does_and_whether_it_changes_anything()
    {
        await using var client = await ConnectAsync("parent");
        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        Assert.True(tools.Count >= 35, $"{tools.Count} tools");
        Assert.All(tools, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Description), t.Name);
            Assert.True(t.ProtocolTool.Annotations?.ReadOnlyHint == true || t.ProtocolTool.Annotations?.DestructiveHint is not null, t.Name);
            Assert.Matches("^[a-z_]+$", t.Name);
        });
        Assert.Contains("allergy", client.ServerInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_recipe_is_added_planned_shopped_for_and_had()
    {
        await using var client = await ConnectAsync("parent");
        var (title, mince) = ($"Mcp pie {Tag()}", $"mince{Tag()}");
        var recipe = await ReadAsync(client, "create_recipe", new { title, servings = 4, ingredients = new[] { $"500 g {mince}", "1 onion, diced" }, steps = new object[] { new { text = "Brown it.", minutes = 10 }, new { text = "Bake it." } } });
        var id = (string)recipe["id"]!;
        Assert.Contains((await ReadAsync(client, "search_recipes", new { query = title }))["recipes"]!.AsArray(), r => (string)r!["id"]! == id);

        // Only what's given changes.
        var updated = await ReadAsync(client, "update_recipe", new { recipeId = id, servings = 2 });
        Assert.Equal((2, 2, 10), ((int)updated["servings"]!, updated["ingredients"]!.AsArray().Count, (int)updated["method"]![0]!["timing"]!["minutes"]!));

        const string Date = "2021-03-09";
        var meal = await ReadAsync(client, "plan_meal", new { date = Date, meal = "Dinner", recipeId = id, servings = 4, extraToFreeze = 2 });
        var mealId = (string)meal["id"]!;
        Assert.Equal("MEAL_SLOT_DINNER", (string)meal["slot"]!);
        Assert.Contains((await ReadAsync(client, "get_week", new { date = Date }))["week"]!["entries"]!.AsArray(), e => (string)e!["id"]! == mealId);

        var item = (await ReadAsync(client, "get_shopping_list", new { date = Date }))["items"]!.AsArray().Single(i => ((string)i!["name"]!).Contains(mince))!;
        Assert.Equal(1.5, (double)item["amounts"]![0]!["quantity"]!); // 500 g for 2, 6 portions
        Assert.Equal((false, "Ticked."), await CallAsync(client, "check_shopping_items", new { keys = new[] { (string)item["key"]! }, date = Date }));
        Assert.True((bool)(await ReadAsync(client, "get_shopping_list", new { date = Date }))["items"]!.AsArray().Single(i => ((string)i!["name"]!).Contains(mince))!["checked"]!);

        await ReadAsync(client, "mark_meal_had", new { mealId });
        var batch = (await ReadAsync(client, "list_freezer"))["batches"]!.AsArray().Single(b => (string)b!["name"]! == title)!;
        Assert.Equal(2, (int)batch["portions"]!);
        await ReadAsync(client, "set_freezer_portions", new { batchId = (string)batch["id"]!, portions = 1 });
        Assert.Equal(1, (int)(await ReadAsync(client, "list_freezer"))["batches"]!.AsArray().Single(b => (string)b!["name"]! == title)!["portions"]!);
    }

    [Fact]
    public async Task Refusals_are_said_in_words_the_assistant_can_act_on()
    {
        await using var parent = await ConnectAsync("parent");
        await using var child = await ConnectAsync("child");
        Assert.Equal((true, "Only a parent can do that."), await CallAsync(child, "create_recipe", new { title = "No", servings = 2, ingredients = new[] { "1 egg" }, steps = Array.Empty<object>() }));
        Assert.NotNull((await ReadAsync(child, "get_household"))["today"]);

        var (failed, text) = await CallAsync(parent, "plan_meal", new { date = "soon", meal = "Dinner", recipeId = Guid.NewGuid().ToString() });
        Assert.True(failed);
        Assert.Contains("date", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        Assert.StartsWith("Not found", (await CallAsync(parent, "get_recipe", new { recipeId = Guid.NewGuid().ToString() })).Text);
    }

    [Fact]
    public async Task Every_look_only_tool_answers()
    {
        await using var client = await ConnectAsync("parent");
        foreach (var tool in new[] { "get_household", "get_week", "get_shopping_list", "search_recipes", "list_pantry", "list_freezer", "list_products", "list_roast_guides", "list_kitchen_timers", "list_takeaway_places" })
        {
            await ReadAsync(client, tool);
        }

        var pantry = await ReadAsync(client, "add_pantry_item", new { name = "rice" + Tag(), place = "Fridge" });
        Assert.Equal("PANTRY_LOCATION_FRIDGE", (string)pantry["location"]!);
        Assert.False((await CallAsync(client, "remove_pantry_item", new { itemId = (string)pantry["id"]! })).Failed);
        var timer = await ReadAsync(client, "start_kitchen_timer", new { label = "Pasta", minutes = 2.5 });
        Assert.Equal(150, (int)timer["durationSeconds"]!);
        await ReadAsync(client, "dismiss_kitchen_timer", new { timerId = (string)timer["id"]! });
    }
}
