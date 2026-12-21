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
}
