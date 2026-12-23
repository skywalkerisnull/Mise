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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_list_goes_to_the_coles_trolley_less_whats_ticked_off(bool javaScript)
    {
        var setup = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var code = Random.Shared.Next(1_000_000, 9_999_999);
        var (title, mince, leek) = ($"Coles pie {tag}", $"mince {tag}", $"leek {tag}");
        await setup.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await setup.FillAsync("#title", title);
        await setup.FillAsync("#servings", "4");
        await setup.FillAsync("#ingredients", $"900 g {mince}\n2 {leek}");
        await setup.ClickAsync("button:has-text('Save recipe')");
        await Expect(setup.Locator("h1")).ToHaveTextAsync(title);
        var week = new DateOnly(2053, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");
        await PlanUi.PlanAsync(setup, fixture.BaseUrl, week, "recipe", title);
        using (var api = await fixture.ApiClientAsync("parent"))
        {
            (await System.Net.Http.Json.HttpClientJsonExtensions.PostAsJsonAsync(api, "v1/product-links",
                new { ingredient = mince, url = $"https://www.coles.com.au/product/beef-mince-500g-{code}" }, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }

        var page = await fixture.SignInAsync(javaScript ? "ashley" : "ashley-nojs", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");
        var coles = page.Locator(".send-to-coles");
        var send = coles.GetByRole(AriaRole.Button, new() { Name = "Send 1 product to Coles" });
        await Expect(send).ToBeVisibleAsync();
        await Expect(coles).ToContainTextAsync($"No Coles product yet for {leek}.");

        await coles.Locator("summary").ClickAsync();
        await Expect(coles.Locator("li")).ToContainTextAsync("Beef mince 500g");
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
        {
            await coles.ScrollIntoViewIfNeededAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "send-to-coles.png") });
        }

        // It opens in a tab of its own. Coles is never contacted from a test: the redirect there is caught.
        var sentTo = "";
        await page.Context.RouteAsync("**/shopping/*/coles", async route =>
        {
            var answer = await route.FetchAsync(new() { MaxRedirects = 0 });
            sentTo = answer.Headers["location"];
            await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = "<h1>Coles</h1>" });
        });
        var tab = await page.RunAndWaitForPopupAsync(() => send.ClickAsync());
        await Expect(tab.Locator("h1")).ToHaveTextAsync("Coles");
        Assert.Matches($"^https://coles\\.com\\.au/ext-cart\\?cid=partner:referral:recipes&product_ids={code}_[0-9]+$", sentTo);
        await tab.CloseAsync();

        // The list catches up by itself (without JavaScript, when it's next loaded) and won't send it twice.
        if (!javaScript) await page.ReloadAsync();
        await Expect(coles).ToContainTextAsync("Sent 1 product to Coles.");
        await Expect(send).ToHaveCountAsync(0);
        await coles.GetByText("Didn't arrive?").ClickAsync();
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } after)
        {
            await coles.ScrollIntoViewIfNeededAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(after, "sent-to-coles.png") });
        }

        var again = await page.RunAndWaitForPopupAsync(() => coles.GetByRole(AriaRole.Button, new() { Name = "Send it all again" }).ClickAsync());
        await Expect(again.Locator("h1")).ToHaveTextAsync("Coles");
        Assert.Contains($"{code}_", sentTo);

        // A child only looks.
        var child = await fixture.SignInAsync("child-coles", javaScript: javaScript, width: 390, height: 844);
        await child.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");
        await Expect(child.Locator("#shopping-list")).ToBeVisibleAsync();
        await Expect(child.Locator(".send-to-coles")).ToHaveCountAsync(0);
    }
}
