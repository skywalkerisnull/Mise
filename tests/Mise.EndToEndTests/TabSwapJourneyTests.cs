using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>The tab bar swaps a page in place (MainLayout's hx-boost), and falls back to an ordinary load when Mise doesn't answer.</summary>
[Collection(E2eCollection.Name)]
public class TabSwapJourneyTests(E2eFixture fixture)
{
    [Fact]
    public async Task A_tab_is_swapped_in_without_loading_the_page_again()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await page.EvaluateAsync("window.kept = 1");
        var tabs = page.Locator("nav.tabbar");

        await tabs.GetByRole(AriaRole.Link, new() { Name = "Recipes" }).ClickAsync();
        await page.WaitForURLAsync("**/recipes");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Recipes");
        await Expect(page).ToHaveTitleAsync(new System.Text.RegularExpressions.Regex("^Recipes"));
        await Expect(tabs.Locator("a[href='/recipes']")).ToHaveAttributeAsync("aria-current", "page");
        Assert.Equal(1, await page.EvaluateAsync<int>("window.kept"));

        // The Cook tab's timers go live, though the page came without the SignalR client.
        await tabs.GetByRole(AriaRole.Link, new() { Name = "Cook" }).ClickAsync();
        await page.WaitForURLAsync("**/cook");
        await Expect(page.Locator("#kitchen-timers")).ToBeVisibleAsync();
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-kitchen-watching", "true");
        Assert.Equal(1, await page.EvaluateAsync<int>("window.kept"));

        await page.GoBackAsync();
        await page.WaitForURLAsync("**/recipes");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Recipes");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_tab_that_gets_no_answer_loads_the_ordinary_way()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await page.EvaluateAsync("window.kept = 1");
        await page.RouteAsync("**/shopping", route => route.Request.Headers.ContainsKey("hx-request") ? route.AbortAsync() : route.ContinueAsync());

        await page.Locator("nav.tabbar").GetByRole(AriaRole.Link, new() { Name = "Shopping" }).ClickAsync();
        await page.WaitForURLAsync("**/shopping");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Shopping");
        Assert.True(await page.EvaluateAsync<bool>("window.kept === undefined"));
        await Expect(page.Locator("#error-toast")).ToBeHiddenAsync();
        await page.Context.CloseAsync();
    }
}
