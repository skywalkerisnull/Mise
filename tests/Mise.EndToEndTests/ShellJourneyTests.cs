using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>The app shell: desktop sidebar, phone header and tab bar, the More page and the theme switch.</summary>
[Collection(E2eCollection.Name)]
public partial class ShellJourneyTests(E2eFixture fixture)
{
    private static ILocator MainNavigation(IPage page) => page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });

    [Fact]
    public async Task Desktop_has_a_sidebar_and_no_tab_bar()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/shopping");

        var nav = MainNavigation(page);
        await Expect(nav).ToBeVisibleAsync();
        string[] links = ["Plan", "Recipes", "What can we make", "Cook", "Shopping", "Pantry", "Freezer", "Roast guides"];
        foreach (var link in links)
        {
            await Expect(nav.GetByRole(AriaRole.Link, new() { Name = link })).ToBeVisibleAsync();
        }

        await Expect(Nav.MainNav(page, "Shopping")).ToHaveAttributeAsync("aria-current", "page");
        await Expect(Nav.MainNav(page, "Plan")).Not.ToHaveAttributeAsync("aria-current", "page");
        await Expect(page.Locator(".tabbar")).ToBeHiddenAsync();
        await Expect(page.Locator("h1")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Phone_has_a_tab_bar_and_a_more_page()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/plan");

        await Expect(page.Locator(".tabbar a")).ToHaveTextAsync(TabLabels);
        await Expect(page.Locator(".sidebar")).ToBeHiddenAsync();

        await Nav.MainNav(page, "More").ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/more");
        await Expect(page.Locator("h1")).ToHaveCountAsync(1);
        await Expect(page.Locator("h1 .only-phone")).ToBeVisibleAsync();
        await Expect(page.Locator("h1 .only-phone")).ToHaveTextAsync("More");
        await Expect(page.Locator("h1 .only-desktop")).ToBeHiddenAsync();
        var household = page.GetByRole(AriaRole.Region, new() { Name = "Household" });
        await Expect(household.GetByRole(AriaRole.Link, new() { Name = "Pantry" })).ToBeVisibleAsync();
        await Expect(household.GetByRole(AriaRole.Link, new() { Name = "Freezer" })).ToBeVisibleAsync();

        await household.GetByRole(AriaRole.Link, new() { Name = "Pantry" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/pantry");
        await Expect(Nav.MainNav(page, "More")).ToHaveAttributeAsync("aria-current", "page");
    }

    [Fact]
    public async Task Phone_header_links_to_the_account()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var account = page.Locator("header a.avatar-link[aria-label='Signed in as ashley']");
        await Expect(account).ToBeVisibleAsync();
        await account.ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/more");
        await Expect(page.GetByText("Signed in as ashley")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_child_sees_no_roast_guides()
    {
        var page = await fixture.SignInAsync("child-ella");
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await Expect(Nav.MainNav(page, "Pantry")).ToBeVisibleAsync();
        await Expect(Nav.MainNav(page, "Roast guides")).ToHaveCountAsync(0);

        await page.GotoAsync(fixture.BaseUrl + "/more");
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "Household" }).GetByRole(AriaRole.Link, new() { Name = "Freezer" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Roast guides" })).ToHaveCountAsync(0);
        await Expect(page.GetByText("Child: can see the plan and vote")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Shopping_count_shows_whats_left_to_buy()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        var before = await ToBuyAsync(page);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var title = $"Count pie {tag}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"200 g flour{tag}\n2 apples{tag}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var today = PlanUi.Today();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, today, "recipe", title);
        await Expect(page.Locator(".tonight", new() { HasText = title })).ToHaveCountAsync(1);

        try
        {
            await page.GotoAsync(fixture.BaseUrl + "/plan");
            Assert.Equal(before + 2, await ToBuyAsync(page));
            await Expect(Nav.MainNav(page, "Shopping")).ToContainTextAsync("to buy");
        }
        finally
        {
            // Take it off the plan so other tests' lists for this week are unaffected.
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, today, title);
        }
    }

    [Fact]
    public Task Theme_choice_persists_and_renders_server_side() => ThemeChoicePersistsAsync(javaScript: true);

    [Fact]
    public Task Theme_choice_works_without_javascript() => ThemeChoicePersistsAsync(javaScript: false);

    private async Task ThemeChoicePersistsAsync(bool javaScript)
    {
        var page = await fixture.SignInAsync(javaScript ? "ashley" : "robin", javaScript);
        var html = page.Locator("html");
        await page.GotoAsync(fixture.BaseUrl + "/more");

        var appearance = page.GetByRole(AriaRole.Radiogroup, new() { Name = "Appearance" });
        await appearance.GetByRole(AriaRole.Radio, new() { Name = "Dark" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/more");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(appearance.GetByRole(AriaRole.Radio, new() { Name = "Dark" })).ToHaveAttributeAsync("aria-checked", "true");
        // With JavaScript the page changes at once and the cookie is saved behind it.
        for (var tries = 0; !(await page.Context.CookiesAsync()).Any(c => c.Name == "mise-theme" && c.Value == "dark"); tries++)
        {
            Assert.True(tries < 50, "The choice wasn't saved.");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        await page.GotoAsync(fixture.BaseUrl + "/recipes");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");

        // It's on the profile page only, which the name at the foot of the sidebar opens.
        await Expect(page.GetByRole(AriaRole.Radiogroup)).ToHaveCountAsync(0);
        await page.Locator(".sidebar__foot a").ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/more");
        await appearance.GetByRole(AriaRole.Radio, new() { Name = "Auto" }).ClickAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "auto");
        await Expect(appearance.GetByRole(AriaRole.Radio, new() { Name = "Auto" })).ToHaveAttributeAsync("aria-checked", "true");
    }

    [Theory]
    [InlineData(1272, 785)]
    [InlineData(390, 844)]
    public async Task Every_place_on_the_more_page_has_its_own_colour(int width, int height)
    {
        var page = await fixture.SignInAsync("ashley", width: width, height: height);
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
        await page.GotoAsync(fixture.BaseUrl + "/more");

        var colours = await page.EvaluateAsync<string[]>("[...document.querySelectorAll('main .mag')].map(m => getComputedStyle(m).backgroundColor)");
        // The six places, and Notifications.
        Assert.Equal(7, colours.Length);
        Assert.Equal(7, colours.Distinct().Count());
        if (width < 1024)
        {
            var tabs = await page.EvaluateAsync<string[]>("[...document.querySelectorAll('.tabbar a svg')].map(m => getComputedStyle(m).backgroundColor)");
            Assert.Equal(5, tabs.Length);
            Assert.Equal(5, tabs.Distinct().Count());
        }
        else
        {
            var nav = await page.EvaluateAsync<string[]>("[...document.querySelectorAll('.sidebar .nav .mag')].map(m => getComputedStyle(m).backgroundColor)");
            Assert.Equal(11, nav.Length);
            Assert.Equal(11, nav.Distinct().Count());
            if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } light)
            {
                await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
                await page.ScreenshotAsync(new() { Path = Path.Combine(light, "more-light.png") });
                await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            }
        }
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"more-{width}.png") });
        if (width < 1024 && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } phone)
        {
            await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
            await page.ScreenshotAsync(new() { Path = Path.Combine(phone, "more-390-light.png") });
        }
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task With_javascript_the_theme_changes_without_reloading_the_page()
    {
        var page = await fixture.SignInAsync("ashley");
        var html = page.Locator("html");
        await page.GotoAsync(fixture.BaseUrl + "/more");
        await page.EvaluateAsync("window.__noReload = true");

        var appearance = page.GetByRole(AriaRole.Radiogroup, new() { Name = "Appearance" });
        await appearance.GetByRole(AriaRole.Radio, new() { Name = "Dark" }).ClickAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(appearance.GetByRole(AriaRole.Radio, new() { Name = "Dark" })).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(page.Locator("meta[name=color-scheme]")).ToHaveAttributeAsync("content", "dark");
        Assert.True(await page.EvaluateAsync<bool>("window.__noReload === true"));

        // The choice is still saved for the next page, which the server renders.
        for (var i = 0; i < 50 && !(await page.Context.CookiesAsync()).Any(c => c.Name == "mise-theme" && c.Value == "dark"); i++)
            await Task.Delay(100, TestContext.Current.CancellationToken);
        await page.GotoAsync(fixture.BaseUrl + "/recipes");
        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");

        await page.GotoAsync(fixture.BaseUrl + "/more");
        await page.GetByRole(AriaRole.Radiogroup, new() { Name = "Appearance" }).GetByRole(AriaRole.Radio, new() { Name = "Auto" }).ClickAsync();
        await Expect(html).ToHaveAttributeAsync("data-theme", "auto");
    }

    [Fact]
    public async Task Auto_follows_a_dark_device()
    {
        var page = await fixture.SignInAsync("ashley", colorScheme: ColorScheme.Dark);
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "auto");
        var background = await page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor");
        Assert.Equal("rgb(15, 18, 32)", background);
    }

    [Fact]
    public async Task An_anonymous_page_renders_without_the_app_chrome()
    {
        var context = await fixture.Browser.NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(fixture.BaseUrl + "/not-found");

        await Expect(page.Locator("h1")).ToHaveTextAsync("We couldn't find that page");
        await Expect(page.GetByRole(AriaRole.Navigation, new() { Name = "Main", IncludeHidden = true })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Radiogroup, new() { IncludeHidden = true })).ToHaveCountAsync(0);
        await Expect(page.Locator(".count")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_failed_htmx_action_shows_the_error_toast()
    {
        const string Message = "Couldn't reach Mise. Your changes weren't saved. Check the Wi-Fi, then try again.";
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        var toast = page.Locator("#error-toast");
        await Expect(toast).ToBeHiddenAsync();
        var item = $"Errorberry {Guid.NewGuid():N}"[..18];

        // The server answers with an error: the toast says so, and nothing is added.
        await page.RouteAsync(fixture.BaseUrl + "/pantry", route =>
            route.Request.Method == "POST" ? route.FulfillAsync(new() { Status = 500, Body = "", Headers = new Dictionary<string, string> { ["X-Mise"] = "test" } }) : route.ContinueAsync());
        await page.FillAsync("#pt-name", item);
        await page.ClickAsync("button:has-text('Add')");
        await Expect(toast).ToBeVisibleAsync();
        await Expect(toast).ToHaveTextAsync(Message);
        await Expect(toast).ToHaveAttributeAsync("role", "status");
        await Expect(page).ToHaveURLAsync(fixture.BaseUrl + "/pantry");
        await Expect(page.Locator(".pantry-item", new() { HasText = item })).ToHaveCountAsync(0);

        // A tap dismisses it. With no answer at all (the Wi-Fi dropped) a pantry change is kept to send later, so no toast.
        await toast.ClickAsync();
        await Expect(toast).ToBeHiddenAsync();
        await page.UnrouteAllAsync();
        await page.RouteAsync(fixture.BaseUrl + "/pantry", route =>
            route.Request.Method == "POST" ? route.AbortAsync() : route.ContinueAsync());
        await page.ClickAsync("button:has-text('Add')");
        await Expect(page.Locator("#sync-bar summary")).ToHaveTextAsync("1 change to send");
        await Expect(toast).ToBeHiddenAsync();
        await page.EvaluateAsync("localStorage.clear()");

        // Something that can't wait (a shared kitchen timer) shows it again.
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        await page.RouteAsync(fixture.BaseUrl + "/cook/timers", route => route.AbortAsync());
        await page.EvaluateAsync("document.getElementById('timer-label').value = 'Pasta'; document.getElementById('timer-label').form.requestSubmit()");
        await Expect(toast).ToBeVisibleAsync();
        await Expect(toast).ToHaveTextAsync(Message);
    }

    [Fact]
    public async Task The_shell_fits_a_320px_phone()
    {
        var page = await fixture.SignInAsync("ashley", width: 320, height: 640);
        foreach (var path in new[] { "/more", "/plan" })
        {
            await page.GotoAsync(fixture.BaseUrl + path);
            await Expect(page.Locator(".tabbar")).ToBeVisibleAsync();
            var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
            var culprits = await page.EvaluateAsync<string>("[...document.querySelectorAll('body *')].filter(e=>e.getBoundingClientRect().right>320.5).slice(0,12).map(e=>e.tagName+'.'+e.className+' r='+Math.round(e.getBoundingClientRect().right)+' t='+(e.textContent||'').trim().slice(0,60)).join(' || ')");
            Assert.True(scrollWidth <= 320, $"{path} scrolls sideways: {scrollWidth}px wide past the edge: {culprits}");

            foreach (var tab in await page.Locator(".tabbar a").AllAsync())
            {
                var box = await tab.BoundingBoxAsync();
                Assert.NotNull(box);
                Assert.True(box.Height >= 44, $"{path}: a tab is {box.Height}px tall");
            }
        }
    }

    [Fact]
    public async Task The_shell_fits_a_320px_phone_with_a_meal_planned()
    {
        var page = await fixture.SignInAsync("ashley", width: 320, height: 640);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var title = $"Slow-cooked lamb shoulder with rosemary and garlic {tag}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"200 g flour{tag}\n2 apples{tag}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var today = PlanUi.Today();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, today, "recipe", title);
        try
        {
            await page.GotoAsync(fixture.BaseUrl + "/plan");
            await Expect(page.Locator(".tabbar .count")).ToBeVisibleAsync();
            var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
            var culprits = await page.EvaluateAsync<string>("[...document.querySelectorAll('body *')].filter(e=>e.getBoundingClientRect().right>320.5).slice(0,12).map(e=>e.tagName+'.'+e.className+' r='+Math.round(e.getBoundingClientRect().right)+' t='+(e.textContent||'').trim().slice(0,60)).join(' || ')");
            Assert.True(scrollWidth <= 320, $"/plan scrolls sideways: {scrollWidth}px wide past the edge: {culprits}");
            await Expect(page.Locator(".tabbar a")).ToHaveTextAsync(TabLabels);
        }
        finally
        {
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, today, title);
        }
    }

    /// <summary>The phone tabs; Shopping may carry its to-buy count, depending on what other tests planned.</summary>
    private static readonly Regex[] TabLabels =
        [new("^Plan$"), new("^Recipes$"), new("^Cook$"), new(@"^Shopping(, \d+ to buy)?$"), new("^More$")];

    /// <summary>The count on the sidebar's Shopping item, or 0 when it shows none.</summary>
    private static async Task<int> ToBuyAsync(IPage page)
    {
        var count = Nav.MainNav(page, "Shopping").Locator(".count");
        if (await count.CountAsync() == 0) return 0;
        var match = Digits().Match(await count.TextContentAsync() ?? "");
        Assert.True(match.Success, "The shopping count has no number");
        return int.Parse(match.Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();
}
