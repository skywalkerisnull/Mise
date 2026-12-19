using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Mise.IntegrationTests;

/// <summary>
/// The servings box on the add sheet and the who's-eating sheet: a number equal to what who's eating works out to (the
/// box's placeholder) is "keep following who's eating", never typed servings. The bug: a stepper press that landed on the
/// worked-out number (or a phone still running the old panel.js) posted it, and the meal was stored with fixed servings
/// (shown on the shopping list as "1" with "Reset to who's eating"); a meal planned across days fixed every day.
/// </summary>
[Collection(MiseCollection.Name)]
public class ServingsLeftAsWorkedOutTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static int weekOffset;

    private static DateOnly FreshSaturday() => new DateOnly(2043, 1, 3).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text)!;
    }

    private static string Text(JsonNode? node, string name) => node?[name]?.GetValue<string>() ?? "";

    private static async Task<IDocument> PageAsync(HttpClient page, string path)
    {
        var response = await page.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>What a browser would post for <paramref name="form"/> as rendered: hidden and text fields, ticked boxes.</summary>
    private static List<KeyValuePair<string, string>> Fields(IElement form)
    {
        var fields = new List<KeyValuePair<string, string>>();
        foreach (var input in form.QuerySelectorAll("input[name]"))
        {
            var type = input.GetAttribute("type") ?? "text";
            if (input.HasAttribute("disabled") || input.HasAttribute("form")) continue;
            if (type is "checkbox" or "radio" && !input.HasAttribute("checked")) continue;
            if (type is "submit" or "button") continue;
            fields.Add(new(input.GetAttribute("name")!, input.GetAttribute("value") ?? (type is "checkbox" or "radio" ? "on" : "")));
        }

        return fields;
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient page, string path, IEnumerable<KeyValuePair<string, string>> fields)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(fields) };
        return await page.SendAsync(request, Ct);
    }

    private async Task<(HttpClient Api, HttpClient Page, string Recipe)> SetUpAsync()
    {
        var api = await fixture.ApiClientAsync("parent");
        // Someone in the household, so who's eating works the servings out.
        await ReadAsync(await api.PostAsJsonAsync("/v1/people", new { name = $"Ava{Tag()}", role = "HOUSEHOLD_ROLE_PARENT", portion = 1 }, Ct));
        var recipe = Text(await ReadAsync(await api.PostAsJsonAsync("/v1/recipes",
            new { title = $"Peanut curry {Tag()}", servings = 4, ingredients = new[] { new { name = $"beef{Tag()}", quantity = 500.0, unit = "g" } } }, Ct)), "id");
        return (api, await fixture.PageClientAsync($"Planner{Tag()}"), recipe);
    }

    private static async Task<List<JsonNode>> EntriesAsync(HttpClient api, DateOnly week, string recipe) =>
        (await ReadAsync(await api.GetAsync($"/v1/weeks/{D(week)}", Ct)))["entries"]!.AsArray()
            .Where(e => Text(e, "recipeId") == recipe).Select(e => e!).ToList();

    /// <summary>The add sheet's form for <paramref name="recipe"/> on <paramref name="date"/>'s dinner, with servings set to its placeholder.</summary>
    private static async Task<List<KeyValuePair<string, string>>> AddFormWithWorkedOutServingsAsync(HttpClient page, DateOnly week, DateOnly date, string recipe)
    {
        var html = await PageAsync(page, $"/plan/{D(week)}/add?date={D(date)}&slot=3&kind=recipe&pick=r:{recipe}");
        var servings = html.QuerySelector("#add-servings")!;
        var worked = servings.GetAttribute("placeholder");
        Assert.False(string.IsNullOrEmpty(worked));
        var fields = Fields(servings.Closest("form")!).Where(f => f.Key != "servings").ToList();
        fields.Add(new("servings", worked!));
        fields.Add(new("mode", "plan"));
        return fields;
    }

    [Fact]
    public async Task Planning_with_the_worked_out_servings_keeps_following_whos_eating()
    {
        var (api, page, recipe) = await SetUpAsync();
        var saturday = FreshSaturday();

        var fields = await AddFormWithWorkedOutServingsAsync(page, saturday, saturday, recipe);
        var planned = await PostAsync(page, $"/plan/{D(saturday)}/entries", fields);

        Assert.Equal(HttpStatusCode.Redirect, planned.StatusCode);
        var entry = Assert.Single(await EntriesAsync(api, saturday, recipe));
        Assert.False(entry["servingsFixed"]?.GetValue<bool>() ?? false, entry.ToJsonString());
    }

    [Fact]
    public async Task Planning_across_days_with_the_worked_out_servings_fixes_no_day()
    {
        var (api, page, recipe) = await SetUpAsync();
        var saturday = FreshSaturday();

        var fields = await AddFormWithWorkedOutServingsAsync(page, saturday, saturday, recipe);
        fields.RemoveAll(f => f.Key is "days" or "daysPosted" or "cooking");
        fields.AddRange([new("daysPosted", "true"), new("days", $"{D(saturday)}:3"), new("days", $"{D(saturday.AddDays(2))}:3"), new("cooking", "each")]);
        var planned = await PostAsync(page, $"/plan/{D(saturday)}/entries", fields);

        Assert.Equal(HttpStatusCode.Redirect, planned.StatusCode);
        var entries = await EntriesAsync(api, saturday, recipe);
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.False(e["servingsFixed"]?.GetValue<bool>() ?? false, e.ToJsonString()));
    }

    [Fact]
    public async Task Saving_whos_eating_with_the_worked_out_servings_keeps_following_it()
    {
        var (api, page, recipe) = await SetUpAsync();
        var saturday = FreshSaturday();
        var entry = Text(await ReadAsync(await api.PostAsJsonAsync("/v1/meal-entries",
            new { date = D(saturday), slot = "MEAL_SLOT_DINNER", recipeId = recipe }, Ct)), "id");

        var html = await PageAsync(page, $"/plan/entries/{entry}/eaters?week={D(saturday)}");
        var servings = html.QuerySelector("#eaters-servings")!;
        var fields = Fields(servings.Closest("form")!).Where(f => f.Key != "servings").ToList();
        fields.Add(new("servings", servings.GetAttribute("placeholder")!));
        var saved = await PostAsync(page, $"/plan/entries/{entry}/eaters", fields);

        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var stored = Assert.Single(await EntriesAsync(api, saturday, recipe));
        Assert.False(stored["servingsFixed"]?.GetValue<bool>() ?? false, stored.ToJsonString());
    }

    [Fact]
    public async Task Servings_that_differ_from_whos_eating_are_still_kept()
    {
        var (api, page, recipe) = await SetUpAsync();
        var saturday = FreshSaturday();

        var fields = await AddFormWithWorkedOutServingsAsync(page, saturday, saturday, recipe);
        var worked = int.Parse(fields.Single(f => f.Key == "servings").Value);
        fields.RemoveAll(f => f.Key == "servings");
        fields.Add(new("servings", (worked + 3).ToString()));
        await PostAsync(page, $"/plan/{D(saturday)}/entries", fields);

        var entry = Assert.Single(await EntriesAsync(api, saturday, recipe));
        Assert.True(entry["servingsFixed"]?.GetValue<bool>() ?? false);
        Assert.Equal(worked + 3, entry["servings"]!.GetValue<int>());
    }
}
