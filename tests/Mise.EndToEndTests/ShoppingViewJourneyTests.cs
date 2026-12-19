using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// "All items" / "By meal" above the list to buy: each meal's share under its own heading, ticks shared with All items,
/// and the choice remembered. With htmx (only the list swaps) and as a plain GET form.
/// </summary>
[Collection(E2eCollection.Name)]
public class ShoppingViewJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static int weekOffset;

    private static DateOnly FreshSaturday() => new DateOnly(2047, 1, 5).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task RecipeAsync(IPage page, string title, string ingredients)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", ingredients);
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
    }

    /// <summary>A curry on Saturday and a stew on Monday, both using "beef {tag}".</summary>
    private async Task<(string Curry, string Stew, string Beef, string Carrot, string Week, DateOnly Saturday)> PlanTwoAsync(IPage page)
    {
        var tag = Tag();
        var (curry, stew, beef, carrot) = ($"Curry {tag}", $"Stew {tag}", $"beef {tag}", $"carrot {tag}");
        await RecipeAsync(page, curry, $"800 g {beef}\n200 ml cream {tag}");
        await RecipeAsync(page, stew, $"400 g {beef}\n3 {carrot}");
        var saturday = FreshSaturday();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(saturday), "recipe", curry);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(saturday.AddDays(2)), "recipe", stew);
        return (curry, stew, beef, carrot, Text(saturday), saturday);
    }

    private static ILocator Group(IPage page, string title) => page.Locator(".shopping-group", new() { HasText = title });

    private static ILocator Switch(IPage page, string name) => page.Locator("form.shopping-view").GetByRole(AriaRole.Radio, new() { Name = name });

    [Fact]
    public async Task By_meal_shows_each_meals_share_and_ticks_carry_across_views()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var (curry, stew, beef, carrot, week, saturday) = await PlanTwoAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");

        // All items is the combined list: 800 g + 400 g of beef, scaled to who's eating; By meal splits it.
        await Expect(Switch(page, "All items")).ToHaveAttributeAsync("aria-checked", "true");
        var combined = await page.Locator(".shopping-items .shopping-item", new() { HasText = beef }).Locator(".item-amount").InnerTextAsync();
        await page.EvaluateAsync("document.querySelector('.shopping-meals').dataset.probe = 'kept'");
        await Switch(page, "By meal").ClickAsync();
        await Expect(Switch(page, "By meal")).ToHaveAttributeAsync("aria-checked", "true");
        await page.WaitForURLAsync(u => u.EndsWith($"/shopping/{week}?view=meal", StringComparison.Ordinal));
        Assert.Equal("kept", await page.EvaluateAsync<string>("document.querySelector('.shopping-meals').dataset.probe")); // only the list swapped

        var sat = Group(page, curry);
        var mon = Group(page, stew);
        await Expect(sat.Locator("h3")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex($@"^{saturday:ddd d} · Dinner · {curry} · Buying for \d+$"));
        await Expect(sat.Locator(".shopping-item", new() { HasText = beef }).Locator(".item-sources")).ToHaveTextAsync("also in Mon dinner");
        await Expect(mon.Locator(".shopping-item", new() { HasText = beef }).Locator(".item-sources")).ToHaveTextAsync("also in Sat dinner");
        await Expect(mon.Locator(".shopping-item", new() { HasText = carrot })).ToHaveCountAsync(1);
        await Expect(sat.Locator(".shopping-item", new() { HasText = carrot })).ToHaveCountAsync(0);
        var satBeef = await sat.Locator(".shopping-item", new() { HasText = beef }).Locator(".item-amount").InnerTextAsync();
        Assert.NotEqual(combined, satBeef); // the curry's share, not the week's total
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= 390"));

        // A tick under the curry shows under the stew too, and in All items.
        await sat.Locator(".shopping-item", new() { HasText = beef }).GetByRole(AriaRole.Checkbox).ClickAsync();
        await Expect(Group(page, stew).Locator(".shopping-item.checked", new() { HasText = beef })).ToHaveCountAsync(1);
        await Expect(Switch(page, "By meal")).ToHaveAttributeAsync("aria-checked", "true"); // the tick keeps the view
        await Switch(page, "All items").ClickAsync();
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = beef })).ToHaveCountAsync(1);

        // Remembered: back to By meal, and a plain visit opens in it.
        await Switch(page, "By meal").ClickAsync();
        await Expect(Group(page, curry)).ToHaveCountAsync(1);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(Switch(page, "By meal")).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(Group(page, stew)).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Without_javascript_the_switch_is_a_form_and_the_view_sticks()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        var (curry, stew, _, carrot, week, _) = await PlanTwoAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");

        await Switch(page, "By meal").ClickAsync();
        await page.WaitForURLAsync(u => u.Contains("view=meal", StringComparison.Ordinal));
        await Expect(Group(page, curry)).ToHaveCountAsync(1);

        // A tick posts and comes back to the list, still By meal.
        await Group(page, stew).Locator(".shopping-item", new() { HasText = carrot }).GetByRole(AriaRole.Checkbox).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(Switch(page, "By meal")).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(Group(page, stew).Locator(".shopping-item.checked", new() { HasText = carrot })).ToHaveCountAsync(1);

        await Switch(page, "All items").ClickAsync();
        await page.WaitForURLAsync(u => u.Contains("view=all", StringComparison.Ordinal));
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = carrot })).ToHaveCountAsync(1);
    }
}
