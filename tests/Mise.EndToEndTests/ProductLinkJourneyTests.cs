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
        await page.ClickAsync($"a[aria-label='Paste a link for {mince}']");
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_product_is_picked_from_the_list_in_mise(bool javaScript)
    {
        var setup = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (title, cocoa) = ($"Mud cake {tag}", $"cocoa {tag}");
        await setup.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await setup.FillAsync("#title", title);
        await setup.FillAsync("#servings", "4");
        await setup.FillAsync("#ingredients", $"100 g {cocoa}");
        await setup.ClickAsync("button:has-text('Save recipe')");
        await Expect(setup.Locator("h1")).ToHaveTextAsync(title);
        var recipe = setup.Url;
        var week = new DateOnly(2053, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");
        await PlanUi.PlanAsync(setup, fixture.BaseUrl, week, "recipe", title);

        var page = await fixture.SignInAsync(javaScript ? "ashley" : "ashley-nojs", javaScript: javaScript, width: 390, height: 844);
        // Coles' picture server: one photo there, one missing.
        await page.Context.RouteAsync("https://productimages.coles.com.au/**", route => route.Request.Url.EndsWith("/1/1838060.jpg", StringComparison.Ordinal)
            ? route.FulfillAsync(new() { ContentType = "image/svg+xml", Body = "<svg xmlns='http://www.w3.org/2000/svg' width='600' height='600'><rect x='150' y='60' width='300' height='480' fill='#7a3b1d'/></svg>" })
            : route.FulfillAsync(new() { Status = 404 }));
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");
        await page.GetByRole(AriaRole.Link, new() { Name = $"Find {cocoa} on Coles" }).ClickAsync();
        await Expect(page.Locator("#q")).ToHaveValueAsync(cocoa);
        var search = page.GetByRole(AriaRole.Button, new() { Name = "Search", Exact = true });
        if (!javaScript) await search.ClickAsync(); // with it, the search runs by itself
        await Expect(page.Locator("#found li")).ToHaveCountAsync(2);
        await Expect(page.Locator("#found li").First).ToContainTextAsync("$");
        var photo = page.Locator("#found li", new() { HasTextString = "Coles Cocoa Powder" }).Locator("img");
        await Expect(photo).ToHaveJSPropertyAsync("naturalWidth", 600);
        Assert.Equal(72, (await photo.BoundingBoxAsync())!.Width);
        if (javaScript) await Expect(page.Locator("#found li", new() { HasTextString = "Nestle" }).Locator("img")).ToHaveCSSAsync("visibility", "hidden");
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "find-in-mise.png") });
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= 390"));

        // Other words, then back to these.
        await page.FillAsync("#q", "zzz");
        await search.ClickAsync();
        await Expect(page.GetByText("Nothing for \"zzz\"")).ToBeVisibleAsync();
        await page.FillAsync("#q", "cocoa");
        await search.ClickAsync();

        // One tap links it and goes back to the list.
        await page.GetByRole(AriaRole.Button, new() { Name = "Use Coles Cocoa Powder 250g" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{PlanUi.WeekOf(week)}");
        await Expect(page.Locator(".shopping-item", new() { HasText = cocoa }).Locator(".shopping-item__product"))
            .ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^Coles · Coles cocoa powder 250g × [0-9]+$"));

        // From a recipe, the first product for an ingredient is everyone's; another for one that has it is that recipe's own.
        await page.GotoAsync($"{fixture.BaseUrl}/products/search?ingredient={Uri.EscapeDataString("nibs " + cocoa)}&recipe={new Uri(recipe).Segments[^1]}&q=cocoa");
        await Expect(page.GetByLabel($"Only in {title}")).Not.ToBeCheckedAsync();
        await page.GotoAsync($"{fixture.BaseUrl}/products/new?ingredient={Uri.EscapeDataString("nibs " + cocoa)}&recipe={new Uri(recipe).Segments[^1]}");
        await Expect(page.GetByLabel($"Only in {title}")).Not.ToBeCheckedAsync();
        await page.GotoAsync($"{fixture.BaseUrl}/products/search?ingredient={Uri.EscapeDataString(cocoa)}&recipe={new Uri(recipe).Segments[^1]}&q=cocoa");
        await Expect(page.GetByLabel($"Only in {title}")).ToBeCheckedAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Use Nestle Bakers' Choice Baking Cocoa Powder 190g" }).ClickAsync();
        await Expect(page.GetByText("Only in this recipe")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_ingredient_without_a_product_takes_a_similar_ones(bool javaScript)
    {
        var setup = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        await setup.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await setup.FillAsync("#title", $"Cake {tag}");
        await setup.FillAsync("#servings", "4");
        await setup.FillAsync("#ingredients", $"100 g {tag} sugar\n50 g melted {tag} butter");
        await setup.ClickAsync("button:has-text('Save recipe')");
        await Expect(setup.Locator("h1")).ToHaveTextAsync($"Cake {tag}");
        foreach (var (ingredient, slug, code) in new[] { ($"white {tag} sugar", $"white-{tag}x-sugar-1kg", 5422530), ($"{tag} butter", $"butter-{tag}x-500g", 210604) })
        {
            await setup.GotoAsync(fixture.BaseUrl + "/products/new?ingredient=" + Uri.EscapeDataString(ingredient));
            await setup.FillAsync("#p-url", $"https://www.coles.com.au/product/{slug}-{code}");
            await setup.ClickAsync("button:has-text('Save')");
            await setup.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/products");
        }

        var page = await fixture.SignInAsync(javaScript ? "ashley" : "ashley-nojs", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/products?view=linked");
        await Expect(page.Locator("[data-link-id]", new() { HasText = $"butter {tag}x 500g" }).Locator(".ingredient-uses summary")).ToHaveTextAsync($"1 recipe, also as melted {tag} butter");
        await page.GetByRole(AriaRole.Radio, new() { Name = "Needs a product" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Needs a product" })).ToBeVisibleAsync();
        await page.GotoAsync(fixture.BaseUrl + "/products?view=needs&all=true");
        var row = page.Locator($"[data-unlinked='{tag} sugar']");
        await Expect(row).ToContainTextAsync("1 recipe");
        // Which recipe, how it writes it, and a product for just that one.
        await row.Locator("summary").ClickAsync();
        await Expect(row.Locator(".ingredient-uses li")).ToContainTextAsync($"100 g {tag} sugar");
        await Expect(row.GetByRole(AriaRole.Link, new() { Name = $"Cake {tag}", Exact = true })).ToBeVisibleAsync();
        var only = (await row.GetByRole(AriaRole.Link, new() { Name = $"just for Cake {tag}" }).GetAttributeAsync("href"))!;
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= 390"));
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
        {
            await row.ScrollIntoViewIfNeededAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "products-unlinked.png") });
            await page.SetViewportSizeAsync(1400, 900);
            await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "products-asked-wide.png") });
            await page.SetViewportSizeAsync(390, 844);
            await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        }

        await using (var context = await page.Context.Browser!.NewContextAsync(new() { StorageState = await page.Context.StorageStateAsync(), JavaScriptEnabled = false }))
        {
            var search = await context.NewPageAsync();
            await search.GotoAsync(fixture.BaseUrl + only + "&q=cocoa");
            await Expect(search.GetByLabel($"Only in Cake {tag}")).ToBeCheckedAsync();
        }

        // It says what the tap will do, then what it did, and can be undone.
        var also = row.GetByRole(AriaRole.Button, new() { Name = $"Buy it for {tag} sugar too" });
        await Expect(row).ToContainTextAsync($"You already buy this for white {tag} sugar:");
        await row.GetByRole(AriaRole.Button, new() { Name = "Not the same" }).ClickAsync();
        await Expect(also).ToHaveCountAsync(0);
        if (!javaScript)
        {
            await page.WaitForURLAsync(u => u.EndsWith("/products?view=needs", StringComparison.Ordinal));
            await page.GotoAsync(fixture.BaseUrl + "/products?view=needs&all=true");
            await Expect(also).ToHaveCountAsync(0);
        }

        await Expect(row.GetByRole(AriaRole.Link, new() { Name = $"Find {tag} sugar on Coles" })).ToBeVisibleAsync();
        if (!javaScript) return; // without it there's no undo beside the row
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } refused) await page.ScreenshotAsync(new() { Path = Path.Combine(refused, "products-not-same.png") });
        await Expect(row).ToContainTextAsync($"OK, not the same as white {tag} sugar.");
        await row.GetByRole(AriaRole.Button, new() { Name = "Undo" }).ClickAsync();
        await also.ClickAsync();
        var done = page.GetByText($"{Mise.Server.Web.ProductText.Sentence(tag + " sugar")} is now bought as White {tag}x sugar 1kg, in 1 recipe.");
        await Expect(done).ToBeVisibleAsync();
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } after)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(after, "products-done.png") });
            await page.SetViewportSizeAsync(1400, 900);
            await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await page.ScreenshotAsync(new() { Path = Path.Combine(after, "products-wide.png") });
            await page.SetViewportSizeAsync(390, 844);
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "Undo" }).ClickAsync();
        await Expect(done).ToHaveCountAsync(0);
        await page.GotoAsync(fixture.BaseUrl + "/products?view=needs&all=true");
        await also.ClickAsync();
        await Expect(done).ToBeVisibleAsync();
        await page.GotoAsync(fixture.BaseUrl + "/products?view=linked");
        await Expect(page.Locator("[data-link-id]", new() { HasText = $"White {tag}x sugar 1kg" })).ToHaveCountAsync(2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_item_is_found_on_coles_and_sent_back(bool javaScript)
    {
        var setup = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (title, cocoa) = ($"Brownies {tag}", $"cocoa {tag}");
        await setup.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await setup.FillAsync("#title", title);
        await setup.FillAsync("#servings", "4");
        await setup.FillAsync("#ingredients", $"100 g {cocoa}");
        await setup.ClickAsync("button:has-text('Save recipe')");
        await Expect(setup.Locator("h1")).ToHaveTextAsync(title);
        var week = new DateOnly(2053, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");
        await PlanUi.PlanAsync(setup, fixture.BaseUrl, week, "recipe", title);

        var page = await fixture.SignInAsync(javaScript ? "ashley" : "ashley-nojs", javaScript: javaScript, width: 390, height: 844);
        // Coles is never contacted from a test: the redirect there is caught, keeping the cookie that came with it.
        var sentTo = "";
        await page.Context.RouteAsync("**/products/find?*", async route =>
        {
            var answer = await route.FetchAsync(new() { MaxRedirects = 0 });
            sentTo = answer.Headers["location"];
            await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Headers = new Dictionary<string, string> { ["set-cookie"] = answer.Headers["set-cookie"], ["content-type"] = "text/html" }, Body = "<h1>Coles</h1>" });
        });
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");
        var find = page.GetByRole(AriaRole.Link, new() { Name = $"Find {cocoa} on Coles" });
        await find.ClickAsync();
        // For what isn't in Mise's list: Coles' website, in a tab of its own.
        var website = page.GetByRole(AriaRole.Link, new() { Name = "Search Coles' website" });
        var tab = await page.RunAndWaitForPopupAsync(() => website.ClickAsync());
        await Expect(tab.Locator("h1")).ToHaveTextAsync("Coles");
        Assert.Equal("https://www.coles.com.au/search/products?q=" + Uri.EscapeDataString(cocoa), sentTo);

        if (javaScript)
        {
            // The tab they came from is ready for a paste (an iPhone).
            await Expect(page.Locator("#p-ingredient")).ToHaveValueAsync(cocoa);
            await page.Context.GrantPermissionsAsync(["clipboard-read", "clipboard-write"]);
            await page.BringToFrontAsync();
            await page.EvaluateAsync("navigator.clipboard.writeText('Cocoa https://www.coles.com.au/product/cocoa-250g-1838060')");
            await page.ClickAsync("text=Paste the address");
            await Expect(page.Locator("#p-url")).ToHaveValueAsync("https://www.coles.com.au/product/cocoa-250g-1838060");
            await Shot("find-on-coles-form.png", page.Locator("#p-url"));
        }
        else
        {
            await Expect(website).ToBeVisibleAsync();
        }

        // Sent from the shop's page: a search page is refused, a product fills in the form, and nothing is saved until Save.
        await tab.GotoAsync($"{fixture.BaseUrl}/products/shared?url={Uri.EscapeDataString(sentTo)}");
        await Expect(tab.GetByText("That isn't a Coles product page.")).ToBeVisibleAsync();
        await tab.GotoAsync($"{fixture.BaseUrl}/products/shared?url={Uri.EscapeDataString($"https://www.coles.com.au/product/cocoa-{tag}x-250g-1838060")}");
        await Expect(tab.Locator("#p-ingredient")).ToHaveValueAsync(cocoa);
        await Expect(tab.Locator("#p-name")).ToHaveValueAsync($"Cocoa {tag}x 250g");
        await Expect(tab.Locator("#p-pack")).ToHaveValueAsync("250");
        await Expect(tab.Locator("#p-unit")).ToHaveValueAsync("g");
        await tab.ClickAsync("button:has-text('Save')");
        await tab.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{PlanUi.WeekOf(week)}");
        var item = tab.Locator(".shopping-item", new() { HasText = cocoa });
        await Expect(item.Locator(".shopping-item__product")).ToHaveTextAsync(
            new System.Text.RegularExpressions.Regex($"^Coles · Cocoa {tag}x 250g × [0-9]+$")); // how many depends on who else the other tests have living here
        Assert.DoesNotContain(await tab.Context.CookiesAsync(), c => c.Name == "mise-finding");

        // How to send one, and the bookmark for a computer.
        await tab.GotoAsync(fixture.BaseUrl + "/products");
        await Expect(tab.GetByRole(AriaRole.Link, new() { Name = "Save to Mise" })).ToHaveAttributeAsync("href",
            $"javascript:location.href='{fixture.BaseUrl}/products/shared?url='+encodeURIComponent(location.href)");
        Assert.True(await tab.EvaluateAsync<bool>("document.documentElement.scrollWidth <= 390"));
        await Shot("find-on-coles-help.png", tab.Locator("#send"));

        var child = await fixture.SignInAsync("child-finder", javaScript: javaScript, width: 390, height: 844);
        await child.GotoAsync($"{fixture.BaseUrl}/shopping/{week}?view=all");
        await Expect(child.Locator("#shopping-list")).ToBeVisibleAsync();
        await Expect(child.GetByText("Find on Coles")).ToHaveCountAsync(0);

        async Task Shot(string name, ILocator at)
        {
            if (!javaScript || Environment.GetEnvironmentVariable("MISE_SHOTS") is not { Length: > 0 } shots) return;
            await at.ScrollIntoViewIfNeededAsync();
            await at.Page.ScreenshotAsync(new() { Path = Path.Combine(shots, name) });
        }
    }
}
