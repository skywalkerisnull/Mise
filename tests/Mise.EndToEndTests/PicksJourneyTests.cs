using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// "Pick from these" on a planned meal: the day sheet shows the roast's vegetables as ticks, and unticking one there (under htmx,
/// and as a plain form post) drops it from the shopping list.
/// </summary>
[Collection(E2eCollection.Name)]
public class PicksJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // A far-future Wednesday of its own, so no other test's meals are on its list.
    private static string FreshWednesday() =>
        new DateOnly(2077, 1, 6).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    /// <summary>A roast whose vegetables are a pick group (through the API: the editor's syntax is its own), planned on a fresh day.</summary>
    private async Task<(string Title, string Tag, string Date)> PlanRoastAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var title = $"Roast {tag}";
        using var api = await fixture.ApiClientAsync("parent");
        var created = await api.PostAsJsonAsync("v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new object[]
            {
                new { name = $"lamb{tag}", quantity = 1.5, unit = "kg" },
                new { name = $"pumpkin{tag}", quantity = 500.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = $"parsnip{tag}", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = $"carrot{tag}", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = false },
            },
            steps = new[] { "Roast." },
        }, TestContext.Current.CancellationToken);
        var text = await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(created.IsSuccessStatusCode, text);
        var recipeId = JsonNode.Parse(text)!["id"]!.GetValue<string>();

        var date = FreshWednesday();
        var planned = await api.PostAsJsonAsync("v1/meal-entries", new { date, slot = "MEAL_SLOT_DINNER", recipeId, servings = 4 },
            TestContext.Current.CancellationToken);
        Assert.True(planned.IsSuccessStatusCode, await planned.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (title, tag, date);
    }

    private static ILocator ItemRow(IPage page, string name) => page.Locator(".shopping-item", new() { HasText = name });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unticking_a_vegetable_on_the_meal_drops_it_from_the_shopping_list(bool javaScript)
    {
        var (title, tag, date) = await PlanRoastAsync();
        var week = PlanUi.WeekOf(date);
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(ItemRow(page, $"pumpkin{tag}")).ToHaveCountAsync(1);
        await Expect(ItemRow(page, $"carrot{tag}")).ToHaveCountAsync(0);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        var meal = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title });
        var picks = meal.Locator("details.meal-picks");
        await Expect(picks.Locator("summary")).ToHaveTextAsync($"Vegetables: Pumpkin{tag}, parsnip{tag}");
        await picks.Locator("summary").ClickAsync();
        await picks.Locator("label.check-label", new() { HasText = $"pumpkin{tag}" }).ClickAsync();
        await picks.Locator("label.check-label", new() { HasText = $"carrot{tag}" }).ClickAsync();
        await Expect(picks.Locator($"input[value='pumpkin{tag}']")).Not.ToBeCheckedAsync();
        await picks.GetByRole(AriaRole.Button, new() { Name = $"Save picks for {title}" }).ClickAsync();

        // htmx swapped the plan (closing the sheet); without JavaScript the post came back to the week.
        await Expect(PlanUi.DayPanel(page)).ToHaveCountAsync(0);
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title }).Locator("details.meal-picks summary"))
            .ToHaveTextAsync($"Vegetables: Parsnip{tag}, carrot{tag}");

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(ItemRow(page, $"lamb{tag}")).ToHaveCountAsync(1);
        await Expect(ItemRow(page, $"carrot{tag}")).ToHaveCountAsync(1);
        await Expect(ItemRow(page, $"parsnip{tag}")).ToHaveCountAsync(1);
        await Expect(ItemRow(page, $"pumpkin{tag}")).ToHaveCountAsync(0);
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_a_dishs_vegetables_on_the_whole_meal_start_sheet_cooks_them_and_saves_them_to_the_plan(bool javaScript)
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (beef, veg) = ($"Beef {tag}", $"Roast vegetables {tag}");
        var date = FreshWednesday();
        using (var api = await fixture.ApiClientAsync("parent"))
        {
            async Task<string> PostAsync(string url, object body)
            {
                var r = await api.PostAsJsonAsync(url, body, ct);
                var text = await r.Content.ReadAsStringAsync(ct);
                Assert.True(r.IsSuccessStatusCode, text);
                return JsonNode.Parse(text)!["id"]!.GetValue<string>();
            }

            var beefId = await PostAsync("v1/recipes", new { title = beef, servings = 4, ingredients = new[] { new { name = $"beef{tag}", quantity = 1.0, unit = "kg" } }, steps = new[] { "Fry the beef." } });
            var vegId = await PostAsync("v1/recipes", new
            {
                title = veg, servings = 4,
                ingredients = new object[]
                {
                    new { name = $"oil{tag}", quantity = 2.0, unit = "tbsp" },
                    new { name = $"pumpkin{tag}", quantity = 500.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                    new { name = $"parsnip{tag}", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                    new { name = $"carrot{tag}", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = false },
                },
                steps = new[] { "Roast the vegetables." },
            });
            var meal = await PostAsync("v1/meal-entries", new { date, slot = "MEAL_SLOT_DINNER", recipeId = beefId, servings = 4 });
            await PostAsync("v1/meal-entries", new { date, slot = "MEAL_SLOT_DINNER", recipeId = vegId, withEntryId = meal, course = "COURSE_SIDE" });
        }

        var week = PlanUi.WeekOf(date);
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        await PlanUi.DayPanel(page).GetByRole(AriaRole.Link, new() { Name = "Start cooking", Exact = true }).ClickAsync();

        // Under "Cook the whole meal": the dish's vegetables, ticked from its plan (the recipe's defaults).
        await Expect(page.Locator("#start-dishes")).ToBeCheckedAsync();
        var dishPicks = page.Locator(".start-sheet__dish-picks");
        await Expect(dishPicks.Locator(".field__label")).ToHaveTextAsync($"{veg} · Vegetables");
        var preview = page.Locator("#prep-preview");
        await Expect(preview).ToContainTextAsync("2 dishes, ready together");

        // Under htmx each tick re-renders the sheet (and its preview, planned with the ticks); without it they ride the next GET.
        async Task TickAsync(string name)
        {
            var label = dishPicks.Locator("label.check-line", new() { HasText = name });
            if (javaScript) await page.RunAndWaitForResponseAsync(() => label.ClickAsync(), r => r.Url.Contains("/_prep-sheet", StringComparison.Ordinal));
            else await label.ClickAsync();
        }

        await TickAsync($"pumpkin{tag}");
        await TickAsync($"carrot{tag}");
        if (!javaScript) await page.GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();
        await Expect(dishPicks.Locator($"input[value$=':carrot{tag}']")).ToBeCheckedAsync();
        await Expect(preview).ToContainTextAsync("2 dishes, ready together");
        await Expect(page.Locator(".start-sheet [role=alert]")).ToHaveCountAsync(0);
        await Expect(dishPicks.Locator($"input[value$=':pumpkin{tag}']")).Not.ToBeCheckedAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start cooking", Exact = true }).ClickAsync();
        if (!javaScript)
        {
            await Expect(page.Locator(".start-confirm h2")).ToHaveTextAsync("Ready to start");
            await page.Locator(".start-confirm button", new() { HasTextString = "Start cooking" }).ClickAsync();
        }

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(page.Url).AbsolutePath;
        await page.GotoAsync(fixture.BaseUrl + session + "/ingredients");
        var main = page.Locator("main");
        await Expect(main).ToContainTextAsync($"carrot{tag}");
        await Expect(main).ToContainTextAsync($"parsnip{tag}");
        await Expect(main).Not.ToContainTextAsync($"pumpkin{tag}");

        // Saved back to the planned dish: the day sheet and the shopping list match the cook.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        await Expect(PlanUi.DayPanel(page).Locator("details.meal-picks summary")).ToHaveTextAsync($"Vegetables: Parsnip{tag}, carrot{tag}");
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(ItemRow(page, $"carrot{tag}")).ToHaveCountAsync(1);
        await Expect(ItemRow(page, $"pumpkin{tag}")).ToHaveCountAsync(0);
        await page.Context.CloseAsync();
    }
}
