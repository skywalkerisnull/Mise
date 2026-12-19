using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AngleSharp.Html.Parser;

namespace Mise.IntegrationTests;

/// <summary>The shopping list's meals, and changing a meal's servings from the shopping page.</summary>
[Collection(MiseCollection.Name)]
public class ShoppingServingsTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    // Each test plans in its own far-future week, clear of the other plan tests' weeks.
    private static DateOnly FreshSaturday() => new DateOnly(2041, 1, 5).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static int Int(JsonNode? node, string name) => node?[name]?.GetValue<int>() ?? 0;

    private static bool Bool(JsonNode? node, string name) => node?[name]?.GetValue<bool>() ?? false;

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<JsonNode> ListAsync(HttpClient client, DateOnly week) =>
        await ReadAsync(await client.GetAsync($"/v1/weeks/{D(week)}/shopping-list", Ct));

    private static JsonNode Meal(JsonNode list, string id) =>
        list["meals"]!.AsArray().Single(m => Text(m!["entry"], "id") == id)!;

    private static JsonNode Item(JsonNode list, string key) =>
        list["items"]!.AsArray().Single(i => Text(i, "key") == key)!;

    private static double Grams(JsonNode list, string key) => Item(list, key)["amounts"]![0]!["quantity"]!.GetValue<double>();

    /// <summary>A recipe for 4 using 400 g of a tagged mince, planned for Wednesday dinner with typed servings.</summary>
    private async Task<(string Entry, string Mince)> PlanMinceAsync(HttpClient parent, DateOnly saturday, int servings, int extraToFreeze = 0)
    {
        var mince = $"mince{Tag()}";
        var recipe = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes",
            new { title = $"Bolognese {Tag()}", servings = 4, ingredients = new[] { new { name = mince, quantity = 400.0, unit = "g" } } }, Ct)), "id");
        var entry = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(4)), slot = "MEAL_SLOT_DINNER", recipeId = recipe, servings, extraToFreeze }, Ct));
        return (Text(entry, "id"), mince);
    }

    [Fact]
    public async Task The_list_carries_the_weeks_meals_and_what_each_buys_for()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var (bolognese, mince) = await PlanMinceAsync(parent, saturday, servings: 4, extraToFreeze: 2);
        var batch = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name = $"Soup {Tag()}", portions = 6 }, Ct)), "id");
        var soup = Text(await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday.AddDays(1)), slot = "MEAL_SLOT_DINNER", freezerBatchId = batch, servings = 2 }, Ct)), "id");

        var list = await ListAsync(parent, saturday);

        // By day: Sunday's soup, then Wednesday's bolognese.
        Assert.Equal([soup, bolognese], list["meals"]!.AsArray().Select(m => Text(m!["entry"], "id")));
        Assert.Equal(6, Int(Meal(list, bolognese), "servingsToBuy")); // 4 + 2 to freeze
        Assert.Equal(4, Int(Meal(list, bolognese)["entry"], "servings"));
        Assert.True(Bool(Meal(list, bolognese)["entry"], "servingsFixed"));
        Assert.Equal(0, Int(Meal(list, soup), "servingsToBuy")); // freezer meals buy nothing
        Assert.Equal([bolognese], Item(list, mince)["entryIds"]!.AsArray().Select(e => e!.GetValue<string>()));
        Assert.Equal(600, Grams(list, mince));
    }

    [Fact]
    public async Task Typed_servings_rescale_the_list_and_only_parents_may_type_them()
    {
        var parent = await fixture.ApiClientAsync("parent");
        var child = await fixture.ApiClientAsync("child");
        var saturday = FreshSaturday();
        var (entry, mince) = await PlanMinceAsync(parent, saturday, servings: 4);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await child.PostAsJsonAsync($"/v1/meal-entries/{entry}:eaters", new { eaterIds = Array.Empty<string>(), servings = 9 }, Ct)).StatusCode);
        Assert.Equal(400, Grams(await ListAsync(parent, saturday), mince));

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{entry}:eaters", new { eaterIds = Array.Empty<string>(), servings = 6 }, Ct));
        var list = await ListAsync(child, saturday);
        Assert.Equal(600, Grams(list, mince));
        Assert.Equal(6, Int(Meal(list, entry), "servingsToBuy"));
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
    public async Task Without_javascript_a_parent_types_servings_and_is_sent_back_to_the_list()
    {
        var api = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var (entry, mince) = await PlanMinceAsync(api, saturday, servings: 0);
        await ReadAsync(await api.PostAsJsonAsync($"/v1/weeks/{D(saturday)}/shopping-list:check", new { key = mince, @checked = true }, Ct));
        var page = await fixture.PageClientAsync($"Shopper{Tag()}");
        var token = await TokenAsync(page, saturday);

        var typed = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/servings", token, htmx: false, ("servings", "9"));

        Assert.Equal(HttpStatusCode.Redirect, typed.StatusCode);
        Assert.Equal($"/shopping/{D(saturday)}", typed.Headers.Location?.OriginalString);
        var list = await ListAsync(api, saturday);
        Assert.Equal(900, Grams(list, mince));
        Assert.True(Bool(Item(list, mince), "checked")); // the tick is kept

        // Reset: back to following who's eating.
        var reset = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/reset", token, htmx: false);
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.False(Bool(Meal(await ListAsync(api, saturday), entry)["entry"], "servingsFixed"));
    }

    [Fact]
    public async Task Typing_what_whos_eating_works_out_to_keeps_following_it()
    {
        // The bug: servings fixed at just what who's eating works out to (shown "1" with "Reset to who's eating").
        var api = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var (entry, _) = await PlanMinceAsync(api, saturday, servings: 0);
        var needed = Int(Meal(await ListAsync(api, saturday), entry)["entry"], "servingsNeeded");
        var page = await fixture.PageClientAsync($"Shopper{Tag()}");
        var token = await TokenAsync(page, saturday);

        await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/servings", token, htmx: false, ("servings", needed.ToString()));
        await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/servings", token, htmx: false, ("servings", ""));

        Assert.False(Bool(Meal(await ListAsync(api, saturday), entry)["entry"], "servingsFixed"));
    }

    [Fact]
    public async Task With_htmx_extra_for_the_freezer_returns_the_list_with_the_new_quantities()
    {
        var api = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var (entry, mince) = await PlanMinceAsync(api, saturday, servings: 4);
        var page = await fixture.PageClientAsync($"Shopper{Tag()}");
        var token = await TokenAsync(page, saturday);

        var response = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/freeze", token, htmx: true, ("delta", "1"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var fragment = new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync(Ct));
        var list = fragment.QuerySelector("#shopping-list")!;
        var row = list.QuerySelector($".shopping-meal[data-entry-id='{entry}']")!;
        Assert.Equal("+1 portion", row.QuerySelector("[data-freezer-value]")!.TextContent.Trim());
        Assert.Contains("Buying for 5 serves", row.TextContent);
        var item = list.QuerySelectorAll(".shopping-item").Single(i => i.TextContent.Contains(mince, StringComparison.Ordinal));
        Assert.Contains("500 g", item.TextContent);

        // Without htmx it goes back to the list; it never drops below none.
        await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/freeze", token, htmx: false, ("delta", "-1"));
        var stepped = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/freeze", token, htmx: false, ("delta", "-1"));
        Assert.Equal(HttpStatusCode.Redirect, stepped.StatusCode);
        Assert.Equal(0, Int(Meal(await ListAsync(api, saturday), entry)["entry"], "extraToFreeze"));
    }

    [Fact]
    public async Task A_child_cannot_change_servings_or_the_freezer_from_the_shopping_page()
    {
        var api = await fixture.ApiClientAsync("parent");
        var saturday = FreshSaturday();
        var (entry, mince) = await PlanMinceAsync(api, saturday, servings: 4);
        var page = await fixture.PageClientAsync($"child-{Tag()}");
        var token = await TokenAsync(page, saturday);

        // The child sees who it feeds, but no stepper.
        var html = new HtmlParser().ParseDocument(await (await page.GetAsync($"/shopping/{D(saturday)}", Ct)).Content.ReadAsStringAsync(Ct));
        var row = html.QuerySelector($".shopping-meal[data-entry-id='{entry}']")!;
        Assert.Contains("Buying for 4 serves", row.TextContent);
        Assert.Null(row.QuerySelector(".stepper"));

        // htmx gets a plain 403 (its error toast shows); a form post goes to the "You can't do that" page.
        var typed = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/servings", token, htmx: true, ("servings", "9"));
        var freeze = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/freeze", token, htmx: true, ("delta", "1"));
        var reset = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/reset", token, htmx: true);
        var posted = await PostAsync(page, $"/shopping/{D(saturday)}/meals/{entry}/freeze", token, htmx: false, ("delta", "1"));

        Assert.Equal(HttpStatusCode.Forbidden, typed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, freeze.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, posted.StatusCode);
        Assert.Equal("/denied", posted.Headers.Location?.AbsolutePath);
        Assert.Equal(400, Grams(await ListAsync(api, saturday), mince));
    }
}
