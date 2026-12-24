using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mise.IntegrationTests;

[Collection(MiseCollection.Name)]
public class ProductLinksApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static DateOnly FreshSaturday() => new DateOnly(2051, 1, 7).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string Text(JsonNode node, string name) => node[name]?.GetValue<string>() ?? "";

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static Task<HttpResponseMessage> LinkAsync(HttpClient client, string ingredient, string url, string? recipeId = null) =>
        client.PostAsJsonAsync("/v1/product-links", new { ingredient, url, recipeId = recipeId ?? "" }, Ct);

    private static async Task<List<JsonNode>> LinksAsync(HttpClient client, string ingredient) =>
        [.. (await ReadAsync(await client.GetAsync("/v1/product-links", Ct)))["links"]!.AsArray().Where(l => Text(l!, "ingredient") == ingredient).Select(l => l!)];

    private static string Woolworths(string slug, int code = 123456) => $"https://www.woolworths.com.au/shop/productdetails/{code}/{slug}";

    private static string Coles(string slug, int code = 7654321) => $"https://www.coles.com.au/product/{slug}-{code}";

    [Fact]
    public async Task Ingredients_without_a_product_are_listed_with_ones_they_may_be_the_same_as()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Cake {tag}", servings = 4, ingredients = new[] { new { name = $"{tag} sugar" }, new { name = $"melted {tag} butter" } } }, Ct));
        var white = Text(await ReadAsync(await LinkAsync(parent, $"white {tag} sugar", Coles($"white-{tag}-1kg"))), "id");
        var butter = Text(await ReadAsync(await LinkAsync(parent, $"{tag} butter", Coles($"butter-{tag}-500g", 7654322))), "id");

        var coverage = await ReadAsync(await (await fixture.ApiClientAsync("child")).GetAsync("/v1/product-links:coverage", Ct));
        var sugar = Assert.Single(coverage["unlinked"]!.AsArray(), u => Text(u!, "ingredient").Contains(tag, StringComparison.Ordinal))!;
        Assert.Equal(($"{tag} sugar", 1), (Text(sugar, "ingredient"), sugar["recipeCount"]!.GetValue<int>()));
        Assert.Equal(white, Assert.Single(sugar["similarLinkIds"]!.AsArray())!.GetValue<string>());
        // Turned down, it's not suggested again until that's taken back; however the ingredient is written.
        Assert.Equal(HttpStatusCode.Forbidden, (await NotSameAsync(await fixture.ApiClientAsync("child"), true)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.PostAsJsonAsync("/v1/product-links:notSame", new { ingredient = "sugar", linkId = Guid.NewGuid() }, Ct)).StatusCode);
        await ReadAsync(await NotSameAsync(parent, true));
        await ReadAsync(await NotSameAsync(parent, true));
        Assert.Equal(0, await SuggestedAsync());
        await ReadAsync(await NotSameAsync(parent, false));
        Assert.Equal(1, await SuggestedAsync());

        Task<HttpResponseMessage> NotSameAsync(HttpClient client, bool notSame) =>
            client.PostAsJsonAsync("/v1/product-links:notSame", new { ingredient = $"100g {tag} Sugar", linkId = white, notSame }, Ct);

        async Task<int> SuggestedAsync() => Assert.Single((await ReadAsync(await parent.GetAsync("/v1/product-links:coverage", Ct)))["unlinked"]!.AsArray(),
            u => Text(u!, "ingredient") == $"{tag} sugar")!["similarLinkIds"]?.AsArray().Count ?? 0;

        var covers = Assert.Single(coverage["linked"]!.AsArray(), l => Text(l!, "linkId") == butter)!;
        Assert.Equal($"melted {tag} butter", Assert.Single(covers["names"]!.AsArray())!.GetValue<string>());
    }

    [Fact]
    public async Task A_pasted_address_is_enough_and_the_shopping_list_says_how_many_packs()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Pie {tag}", servings = 4, ingredients = new[] { new { name = $"mince {tag}", quantity = 900, unit = "g" } } }, Ct)), "id");
        var saturday = FreshSaturday().ToString("yyyy-MM-dd");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe, servings = 4 }, Ct));

        var link = await ReadAsync(await LinkAsync(parent, $"mince {tag}", Woolworths("beef-mince-500g")));
        Assert.Equal(("STORE_WOOLWORTHS", "123456", "Beef mince 500g", "g"), (Text(link, "store"), Text(link, "stockcode"), Text(link, "name"), Text(link, "packUnit")));
        Assert.True(link["usual"]!.GetValue<bool>());

        var product = await ProductAsync();
        Assert.Equal("Beef mince 500g", Text(product, "name"));
        Assert.Equal(2, product["packs"]!.GetValue<int>());

        // The recipe's own choice wins.
        await ReadAsync(await LinkAsync(parent, $"mince {tag}", Woolworths("lean-mince-1kg", 99), recipe));
        product = await ProductAsync();
        Assert.Equal(("99", 1), (Text(product, "stockcode"), product["packs"]!.GetValue<int>()));

        async Task<JsonNode> ProductAsync() =>
            Assert.Single((await ReadAsync(await parent.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct)))["items"]!.AsArray())!["product"]!;
    }

    [Fact]
    public async Task The_list_is_ready_for_the_coles_trolley_for_a_parent_with_the_integration_on()
    {
        var parent = await fixture.ColesEnabledApiClientAsync("parent");
        var tag = Tag();
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = $"Pie {tag}", servings = 4,
            ingredients = new[] { new { name = $"mince {tag}", quantity = 900, unit = "g" }, new { name = $"leek {tag}", quantity = 2, unit = "" } },
        }, Ct)), "id");
        var saturday = FreshSaturday().ToString("yyyy-MM-dd");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_DINNER", recipeId = recipe, servings = 4 }, Ct));
        await ReadAsync(await LinkAsync(parent, $"mince {tag}", Coles("beef-mince-500g")));

        static (string, int) Line(JsonNode line) => (Text(line, "stockcode"), line["quantity"]!.GetValue<int>());
        async Task<JsonNode?> TrolleyAsync(HttpClient client) => (await ReadAsync(await client.GetAsync($"/v1/weeks/{saturday}/shopping-list", Ct)))["colesTrolley"];
        var trolley = (await TrolleyAsync(parent))!;
        Assert.Equal(("7654321", 2), Line(Assert.Single(trolley["lines"]!.AsArray())!));
        Assert.Equal($"leek {tag}", Assert.Single(trolley["leftOut"]!.AsArray())!.GetValue<string>());

        // Two parents pressing at once: one sends it, the other is told it's gone.
        Task<HttpResponseMessage> SendAsync(HttpClient client, bool again = false) =>
            client.PostAsJsonAsync($"/v1/weeks/{saturday}/shopping-list:sendToColes", new { again }, Ct);
        const string all = "https://coles.com.au/ext-cart?cid=partner:referral:recipes&product_ids=7654321_2";
        var both = await Task.WhenAll(SendAsync(parent), SendAsync(parent));
        Assert.Equal(all, Text(await ReadAsync(Assert.Single(both, r => r.IsSuccessStatusCode)), "url"));
        Assert.Contains("all been sent", await Assert.Single(both, r => !r.IsSuccessStatusCode).Content.ReadAsStringAsync(Ct));
        trolley = (await TrolleyAsync(parent))!;
        Assert.Empty(trolley["lines"]!.AsArray());
        Assert.Equal(("7654321", 2), Line(Assert.Single(trolley["sent"]!.AsArray())!));

        // Needing more sends only the difference; asked to, it sends the lot.
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = saturday, slot = "MEAL_SLOT_LUNCH", recipeId = recipe, servings = 4 }, Ct));
        Assert.EndsWith("=7654321_2", Text(await ReadAsync(await SendAsync(parent)), "url"));
        Assert.EndsWith("=7654321_4", Text(await ReadAsync(await SendAsync(parent, again: true)), "url"));

        // Children only look, and the flag off means nothing about it.
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(await fixture.ColesEnabledApiClientAsync("child"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(await fixture.ApiClientAsync("parent"))).StatusCode);
        Assert.Null(await TrolleyAsync(await fixture.ColesEnabledApiClientAsync("child")));
        Assert.Null(await TrolleyAsync(await fixture.ApiClientAsync("parent")));
    }

    [Fact]
    public async Task Linking_again_at_a_store_replaces_and_another_store_is_kept_beside_it()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var rice = $"rice {Tag()}";
        await ReadAsync(await LinkAsync(parent, rice, Woolworths("rice-1kg", 1)));
        await ReadAsync(await LinkAsync(parent, rice, Woolworths("rice-2kg", 2)));
        var aldi = await ReadAsync(await LinkAsync(parent, rice, "https://www.aldi.com.au/product/rice-5kg-00001"));

        var links = await LinksAsync(parent, rice);
        Assert.Equal(["2", ""], links.Select(l => Text(l, "stockcode")));
        Assert.Equal([true, false], links.Select(l => l["usual"]!.GetValue<bool>()));

        // Making Aldi the usual takes it off the other.
        await ReadAsync(await parent.PutAsJsonAsync($"/v1/product-links/{Text(aldi, "id")}",
            new { url = Text(aldi, "url"), name = "Big rice", packQuantity = 5, packUnit = "kg", usual = true }, Ct));
        links = await LinksAsync(parent, rice);
        Assert.Equal(["Big rice", "Rice 2kg"], links.Select(l => Text(l, "name")));

        await ReadAsync(await parent.DeleteAsync($"/v1/product-links/{Text(aldi, "id")}", Ct));
        Assert.Single(await LinksAsync(parent, rice));
    }

    [Fact]
    public async Task Coles_links_work_with_the_integration_off()
    {
        // A link is only an address; the flag is for the trolley (ADR-0001 D6).
        var parent = await fixture.ApiClientAsync("parent");
        var beef = $"beef {Tag()}";
        var link = await ReadAsync(await LinkAsync(parent, beef, Coles("beef-500g")));
        Assert.Equal(("STORE_COLES", "7654321"), (Text(link, "store"), Text(link, "stockcode")));
        Assert.Single(await LinksAsync(parent, beef));
        Assert.Equal(HttpStatusCode.OK, (await parent.DeleteAsync($"/v1/product-links/{Text(link, "id")}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Bad_links_are_refused_and_children_only_look()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");

        Assert.Equal(HttpStatusCode.BadRequest, (await LinkAsync(parent, "oil", "olive oil")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LinkAsync(parent, "oil", "https://www.woolworths.com.au/")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LinkAsync(parent, " ", Woolworths("oil-1l"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LinkAsync(parent, "oil", Woolworths("oil-1l"), Guid.NewGuid().ToString())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LinkAsync(child, "oil", Woolworths("oil-1l"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await child.GetAsync("/v1/product-links", Ct)).StatusCode);
    }

    [Fact]
    public async Task Products_are_searched_for_by_parents_when_a_search_is_set_up()
    {
        using var parent = await fixture.ColesEnabledApiClientAsync("parent");
        var found = await ReadAsync(await parent.GetAsync("/v1/products:search?query=dutch%20cocoa%20powder", Ct));
        Assert.Equal("cocoa powder", Text(found, "query")); // nothing for all three words
        var first = found["products"]![0]!;
        Assert.Equal(("Coles Cocoa Powder 250g", "1838060", 500), (Text(first, "name"), Text(first, "stockcode"), (int)first["priceCents"]!));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await parent.GetAsync("/v1/products:search?query=down", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.GetAsync("/v1/products:search", Ct)).StatusCode);

        using var child = await fixture.ColesEnabledApiClientAsync("child");
        Assert.Equal(HttpStatusCode.Forbidden, (await child.GetAsync("/v1/products:search?query=cocoa", Ct)).StatusCode);
        var off = await fixture.ApiClientAsync("parent");
        Assert.Equal(HttpStatusCode.BadRequest, (await off.GetAsync("/v1/products:search?query=cocoa", Ct)).StatusCode);
    }
}
