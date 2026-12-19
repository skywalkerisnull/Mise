using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class RecipeApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static object NewRecipe(string title, params string[] ingredients) => new
    {
        title,
        description = "A family favourite",
        servings = 4,
        prepMinutes = 10,
        cookMinutes = 20,
        ingredients = ingredients.Select(i => new { name = i, originalText = i }).ToArray(),
        steps = new[] { "Mix.", "Cook." },
        tags = new[] { "Dinner", "dinner", " quick " },
    };

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;

    [Fact]
    public async Task The_api_without_a_token_is_401_not_a_login_redirect()
    {
        var client = await fixture.ApiClientAsync(null);

        var response = await client.GetAsync("/v1/recipes", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_page_without_a_session_redirects_to_the_provider_with_pkce()
    {
        var client = await fixture.ApiClientAsync(null);

        var response = await client.GetAsync("/recipes", Ct);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith(fixture.Issuer + "/authorize", location);
        Assert.Contains("code_challenge=", location);
        Assert.Contains("code_challenge_method=S256", location);
    }

    [Fact]
    public async Task A_signed_in_user_with_no_household_role_is_forbidden()
    {
        var client = await fixture.ApiClientAsync("nobody");

        var response = await client.GetAsync("/v1/recipes", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_child_can_read_but_not_change_recipes()
    {
        var child = await fixture.ApiClientAsync("child");

        Assert.Equal(HttpStatusCode.OK, (await child.GetAsync("/v1/recipes", Ct)).StatusCode);
        var create = await child.PostAsJsonAsync("/v1/recipes", NewRecipe("Sneaky Cake"), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        var parse = await child.PostAsJsonAsync("/v1/ingredients:parse", new { lines = new[] { "1 egg" } }, Ct);
        Assert.Equal(HttpStatusCode.OK, parse.StatusCode);
    }

    [Fact]
    public async Task A_parent_can_create_read_search_update_and_delete_a_recipe()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var unique = "Shepherds pie " + Guid.NewGuid().ToString("N")[..8];

        var created = await parent.PostAsJsonAsync("/v1/recipes", NewRecipe(unique, "lamb mince", "potatoes"), Ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var recipe = await ReadAsync(created);
        var id = recipe["id"]!.GetValue<string>();
        Assert.True(Guid.TryParse(id, out _));
        Assert.Equal(["dinner", "quick"], recipe["tags"]!.AsArray().Select(t => t!.GetValue<string>()));
        Assert.NotNull(recipe["createTime"]);

        var fetched = await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct));
        Assert.Equal(unique, fetched["title"]!.GetValue<string>());
        Assert.Equal(["lamb mince", "potatoes"], fetched["ingredients"]!.AsArray().Select(i => i!["name"]!.GetValue<string>()));

        var search = await parent.GetAsync("/v1/recipes?query=LAMB%20MINCE", Ct);
        Assert.True(search.IsSuccessStatusCode, await search.Content.ReadAsStringAsync(Ct));
        var byIngredient = await ReadAsync(search);
        Assert.Contains(byIngredient["recipes"]!.AsArray(), r => r!["id"]!.GetValue<string>() == id);

        var update = await parent.PutAsJsonAsync($"/v1/recipes/{id}", new
        {
            id,
            title = unique + " (v2)",
            servings = 6,
            ingredients = new[] { new { name = "beef mince", quantity = 500.0, unit = "g" } },
            steps = new[] { "Brown the beef." },
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var updated = await ReadAsync(update);
        Assert.Equal(6, updated["servings"]!.GetValue<int>());
        var onlyIngredient = Assert.Single(updated["ingredients"]!.AsArray());
        Assert.Equal("beef mince", onlyIngredient!["name"]!.GetValue<string>());
        Assert.Equal(500, onlyIngredient["quantity"]!.GetValue<double>());
        Assert.Equal(["Brown the beef."], updated["steps"]!.AsArray().Select(s => s!.GetValue<string>()));

        Assert.Equal(HttpStatusCode.OK, (await parent.DeleteAsync($"/v1/recipes/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/v1/recipes/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.DeleteAsync($"/v1/recipes/{id}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Invalid_recipes_are_rejected_with_field_violations()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/recipes", new { title = "", servings = 0 }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await ReadAsync(response);
        var fields = body["details"]!.AsArray()
            .SelectMany(d => d!["fieldViolations"]?.AsArray() ?? [])
            .Select(v => v!["field"]!.GetValue<string>())
            .ToList();
        Assert.Contains("title", fields);
        Assert.Contains("servings", fields);
    }

    [Fact]
    public async Task Unknown_ids_are_404()
    {
        var parent = await fixture.ApiClientAsync("parent");

        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/v1/recipes/{Guid.NewGuid()}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync("/v1/recipes/not-a-guid", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/")]
    [InlineData("http://192.168.21.217:5432/")]
    [InlineData("http://localhost/")]
    [InlineData("file:///etc/passwd")]
    public async Task Import_refuses_to_reach_the_home_network(string url)
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/recipes:import", new { url }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ingredient_parsing_is_exposed_over_rest()
    {
        var parent = await fixture.ApiClientAsync("parent");

        var response = await parent.PostAsJsonAsync("/v1/ingredients:parse", new { lines = new[] { "2 cups flour, sifted", "", "salt" } }, Ct);

        var body = await ReadAsync(response);
        var parsed = body["ingredients"]!.AsArray();
        Assert.Equal(2, parsed.Count);
        Assert.Equal("cup", parsed[0]!["unit"]!.GetValue<string>());
        Assert.Equal("sifted", parsed[0]!["note"]!.GetValue<string>());
    }

    [Fact]
    public async Task Health_is_public_and_reports_status_only()
    {
        var client = await fixture.ApiClientAsync(null);

        var ready = await client.GetAsync("/health/ready", Ct);

        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_recipe_can_be_marked_good_for_batch_cooking()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var title = $"Lasagne {Guid.NewGuid():N}"[..20];

        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new { title, servings = 6, batchable = true }, Ct));
        var id = created["id"]!.GetValue<string>();
        Assert.True(created["batchable"]?.GetValue<bool>());

        var fetched = await ReadAsync(await parent.GetAsync($"/v1/recipes/{id}", Ct));
        Assert.True(fetched["batchable"]?.GetValue<bool>());
        var listed = (await ReadAsync(await parent.GetAsync($"/v1/recipes?query={Uri.EscapeDataString(title)}", Ct)))["recipes"]!.AsArray();
        Assert.True(listed.Single(r => r!["id"]!.GetValue<string>() == id)!["batchable"]?.GetValue<bool>());

        var updated = await ReadAsync(await parent.PutAsJsonAsync($"/v1/recipes/{id}", new { id, title, servings = 6, batchable = false }, Ct));
        Assert.False(updated["batchable"]?.GetValue<bool>() ?? false);
    }
}
