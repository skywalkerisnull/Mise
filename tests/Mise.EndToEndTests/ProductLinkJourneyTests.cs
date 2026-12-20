using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Linking a recipe's ingredient to a shop product, from the shopping list, with and without JavaScript.</summary>
[Collection(E2eCollection.Name)]
public class ProductLinkJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_parent_links_an_item_and_the_list_shows_the_product(bool javaScript)
    {
        var page = await fixture.SignInAsync(javaScript ? "ashley" : "ashley-nojs", javaScript: javaScript, width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (title, mince) = ($"Pie {tag}", $"mince {tag}");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"500 g {mince}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var recipe = page.Url;

        var setup = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var week = new DateOnly(2053, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");
        await PlanUi.PlanAsync(setup, fixture.BaseUrl, week, "recipe", title);

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");
        await page.ClickAsync("text=Link items to shop products");
        await page.ClickAsync($"a[aria-label='Link {mince}']");
        await Expect(page.Locator("#p-ingredient")).ToHaveValueAsync(mince);

        // Not a product's page: refused, with what was typed kept.
        await page.FillAsync("#p-url", "https://www.coles.com.au/");
        await page.FillAsync("#p-name", "Our mince");
        await page.FillAsync("#p-pack", "1.5");
        await page.Locator("#p-unit").SelectOptionAsync("kg");
        await page.ClickAsync("button:has-text('Save')");
        await Expect(page.GetByText("That isn't a Coles product page.")).ToBeVisibleAsync();
        await Expect(page.Locator("#p-name")).ToHaveValueAsync("Our mince");
        await Expect(page.Locator("#p-pack")).ToHaveValueAsync("1.5");
        await Expect(page.Locator("#p-unit")).ToHaveValueAsync("kg");
        await page.Locator("#p-unit").SelectOptionAsync("");
        await page.ClickAsync("button:has-text('Save')");
        await Expect(page.Locator("#p-unit")).ToHaveValueAsync(""); // items
        await page.FillAsync("#p-name", "");
        await page.FillAsync("#p-pack", "");
        await Expect(page.Locator("#p-ingredient")).ToHaveValueAsync(mince);

        // No size in the address: it asks, then goes back to the list.
        await page.FillAsync("#p-url", $"https://www.woolworths.com.au/shop/productdetails/123456/beef-mince-{tag}x");
        await page.ClickAsync("button:has-text('Save')");
        await Expect(page.GetByText("doesn't say how much a pack holds")).ToBeVisibleAsync();
        await page.FillAsync("#p-pack", "10");
        await page.Locator("#p-unit").SelectOptionAsync("kg");
        await page.ClickAsync("button:has-text('Save')");
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{PlanUi.WeekOf(week)}");
        var product = page.Locator(".shopping-item", new() { HasText = mince }).Locator(".shopping-item__product");
        await Expect(product).ToHaveTextAsync($"Woolworths · Beef mince {tag}x × 1");
        await Expect(product).ToHaveAttributeAsync("href", $"https://www.woolworths.com.au/shop/productdetails/123456/beef-mince-{tag}x");

        // This recipe can have its own.
        await page.GotoAsync(recipe + "/products");
        await Expect(page.GetByText("Our usual", new() { Exact = true })).ToBeVisibleAsync();
        await page.ClickAsync("text=Change here");
        await page.FillAsync("#p-url", "https://www.aldi.com.au/product/lean-mince-1kg-00001");
        await page.ClickAsync("button:has-text('Save')");
        await Expect(page.GetByText("Only in this recipe")).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= 390"));
    }
}
