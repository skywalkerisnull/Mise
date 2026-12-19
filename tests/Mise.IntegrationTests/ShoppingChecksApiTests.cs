using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AngleSharp.Html.Parser;

namespace Mise.IntegrationTests;

/// <summary>
/// "Check you have these": the shopping list says why an item is worth checking at home (on hand, a usual pantry staple,
/// or out-of-season garden produce) and whether someone has answered; "Remember it's in the pantry" adds it to the pantry.
/// </summary>
[Collection(MiseCollection.Name)]
public class ShoppingChecksApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static DateOnly FreshSaturday() => new DateOnly(2044, 1, 2).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static bool Bool(JsonNode? node, string name) => node?[name]?.GetValue<bool>() ?? false;

    private static async Task<JsonNode> ListAsync(HttpClient client, DateOnly week) =>
        await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct));

    private static JsonNode Item(JsonNode list, string name) =>
        list["items"]!.AsArray().Single(i => Text(i, "name") == name)!;

    /// <summary>A recipe using <paramref name="ingredients"/> (a quantity each), planned for the week's Wednesday dinner.</summary>
    private static async Task PlanAsync(HttpClient parent, DateOnly saturday, params string[] ingredients)
    {
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Stew {Tag()}", servings = 4, ingredients = ingredients.Select(n => new { name = n, quantity = 1.0, unit = "" }) }, Ct)), "id");
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(4)), slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct));
    }

    [Fact]
    public async Task Items_say_why_they_are_worth_checking_and_whether_anyone_answered()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        string Name(string what) => $"{tag} {what}";
        await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = Name("passata"), location = "PANTRY_LOCATION_PANTRY" }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = Name("basil"), location = "PANTRY_LOCATION_GARDEN", inSeason = true }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync("/v1/pantry-items", new { name = Name("zucchini"), location = "PANTRY_LOCATION_GARDEN", inSeason = false }, Ct));
        var saturday = FreshSaturday();
        await PlanAsync(parent, saturday, Name("passata"), Name("basil"), Name("zucchini"), Name("olive oil"), Name("mince"));

        var list = await ListAsync(parent, saturday);

        Assert.Equal(("SHOPPING_ITEM_CHECK_ON_HAND", "Pantry", true), (Text(Item(list, Name("passata")), "check"), Text(Item(list, Name("passata")), "onHand"), Bool(Item(list, Name("passata")), "checked")));
        Assert.Equal(("SHOPPING_ITEM_CHECK_ON_HAND", "Garden"), (Text(Item(list, Name("basil")), "check"), Text(Item(list, Name("basil")), "onHand")));
        Assert.Equal(("SHOPPING_ITEM_CHECK_GARDEN_OUT_OF_SEASON", false), (Text(Item(list, Name("zucchini")), "check"), Bool(Item(list, Name("zucchini")), "checked")));
        Assert.Equal(("SHOPPING_ITEM_CHECK_STAPLE", false), (Text(Item(list, Name("olive oil")), "check"), Bool(Item(list, Name("olive oil")), "checked")));
        Assert.Contains(Text(Item(list, Name("mince")), "check"), new[] { "", "SHOPPING_ITEM_CHECK_UNSPECIFIED" });
        Assert.All(list["items"]!.AsArray(), i => Assert.False(Bool(i, "answered")));

        // "Need to buy" on the passata (stored untick) and "Have it" on the olive oil (stored tick): both answered.
        var passataKey = Text(Item(list, Name("passata")), "key");
        var oilKey = Text(Item(list, Name("olive oil")), "key");
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:check", new { key = passataKey, @checked = false }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:check", new { key = oilKey, @checked = true }, Ct));

        list = await ListAsync(parent, saturday);
        Assert.Equal((true, false), (Bool(Item(list, Name("passata")), "answered"), Bool(Item(list, Name("passata")), "checked")));
        Assert.Equal((true, true), (Bool(Item(list, Name("olive oil")), "answered"), Bool(Item(list, Name("olive oil")), "checked")));
        Assert.False(Bool(Item(list, Name("basil")), "answered"));
    }

    [Fact]
    public async Task Several_items_take_one_answer()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var saturday = FreshSaturday();
        await PlanAsync(parent, saturday, $"{tag} salt", $"{tag} olive oil", $"{tag} mince");
        string[] names = [$"{tag} salt", $"{tag} olive oil"];
        var before = await ListAsync(parent, saturday);
        var keys = names.Select(n => Text(Item(before, n), "key")).ToArray();

        foreach (var have in new[] { true, false })
        {
            await ReadAsync(await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:check", new { keys, @checked = have }, Ct));
            var list = await ListAsync(parent, saturday);
            Assert.All(names, n => Assert.Equal((true, have), (Bool(Item(list, n), "answered"), Bool(Item(list, n), "checked"))));
            Assert.False(Bool(Item(list, $"{tag} mince"), "answered"));
        }

        var none = await parent.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:check", new { keys = Array.Empty<string>(), @checked = true }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    // ---- The shopping page ----

    private static async Task<string> TokenAsync(HttpClient page, DateOnly week)
    {
        var response = await page.GetAsync($"/shopping/{D(week)}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync(Ct));
        return html.QuerySelector("input[name=__RequestVerificationToken]")?.GetAttribute("value") ?? "";
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient page, string path, string token, bool htmx, params (string Name, string Value)[] fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new FormUrlEncodedContent([new("__RequestVerificationToken", token), .. fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value))]),
        };
        if (htmx) request.Headers.Add("HX-Request", "true");
        return await page.SendAsync(request, Ct);
    }

    [Fact]
    public async Task A_child_remembers_a_staple_is_in_the_pantry_and_it_stays_ticked()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var tag = Tag();
        var salt = $"{tag} salt";
        var saturday = FreshSaturday();
        await PlanAsync(parent, saturday, salt);
        var key = Text(Item(await ListAsync(parent, saturday), salt), "key");
        var page = await fixture.PageClientAsync($"child-{tag}");
        var token = await TokenAsync(page, saturday);

        var have = await PostAsync(page, $"/shopping/{D(saturday)}/check", token, htmx: false, ("key", key), ("checked", "true"));
        Assert.Equal(HttpStatusCode.Redirect, have.StatusCode);
        var remember = await PostAsync(page, $"/shopping/{D(saturday)}/remember", token, htmx: true, ("key", key));

        Assert.Equal(HttpStatusCode.OK, remember.StatusCode);
        var html = new HtmlParser().ParseDocument(await remember.Content.ReadAsStringAsync(Ct));
        Assert.NotNull(html.QuerySelector("#shopping-list"));
        var pantry = (await ReadAsync(await parent.GetAsync("/v1/pantry-items", Ct)))["items"]!.AsArray();
        Assert.Contains(pantry, p => Text(p, "name") == salt && Text(p, "location") == "PANTRY_LOCATION_PANTRY");
        var item = Item(await ListAsync(parent, saturday), salt);
        Assert.Equal(("SHOPPING_ITEM_CHECK_ON_HAND", "Pantry", true), (Text(item, "check"), Text(item, "onHand"), Bool(item, "checked")));
    }
    [Fact]
    public async Task The_view_is_remembered_from_the_query_or_the_htmx_switch()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        await PlanAsync(parent, saturday, $"beef {Tag()}");
        var page = await fixture.PageClientAsync($"Viewer{Tag()}");

        // Without JS: ?view=meal shows By meal and remembers it.
        var byMeal = await page.GetAsync($"/shopping/{D(saturday)}?view=meal", Ct);
        Assert.Contains(byMeal.Headers.GetValues("Set-Cookie"), c => c.StartsWith("mise-shopping-view=meal", StringComparison.Ordinal));
        var html = new HtmlParser().ParseDocument(await byMeal.Content.ReadAsStringAsync(Ct));
        Assert.NotNull(html.QuerySelector("#shopping-items .shopping-group"));

        // The cookie (kept by the client) is the page's view from then on.
        html = new HtmlParser().ParseDocument(await (await page.GetAsync($"/shopping/{D(saturday)}", Ct)).Content.ReadAsStringAsync(Ct));
        Assert.Equal("true", html.QuerySelector("button[name=view][value=meal]")!.GetAttribute("aria-checked"));

        // htmx: the switch asks for the list in the other view, which it remembers too.
        using var swap = new HttpRequestMessage(HttpMethod.Get, $"/shopping/{D(saturday)}/_items?view=all");
        swap.Headers.Add("HX-Request", "true");
        var swapped = await page.SendAsync(swap, Ct);
        Assert.Equal(HttpStatusCode.OK, swapped.StatusCode);
        Assert.Contains(swapped.Headers.GetValues("Set-Cookie"), c => c.StartsWith("mise-shopping-view=all", StringComparison.Ordinal));
        html = new HtmlParser().ParseDocument(await swapped.Content.ReadAsStringAsync(Ct));
        Assert.Equal("true", html.QuerySelector("#shopping-items button[value=all]")!.GetAttribute("aria-checked"));
        Assert.Null(html.QuerySelector(".shopping-group"));
        html = new HtmlParser().ParseDocument(await (await page.GetAsync($"/shopping/{D(saturday)}", Ct)).Content.ReadAsStringAsync(Ct));
        Assert.Equal("true", html.QuerySelector("button[name=view][value=all]")!.GetAttribute("aria-checked"));
    }
}
