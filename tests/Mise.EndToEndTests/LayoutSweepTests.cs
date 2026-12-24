using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// Every page, swept for the layout rules: it fits a 320 px phone with 44 px touch targets, has exactly one
/// visible h1 on phone and desktop, and renders the dark theme from the cookie.
/// </summary>
[Collection(E2eCollection.Name)]
public class LayoutSweepTests(E2eFixture fixture, LayoutSweepTests.SweepRecipe recipe) : IClassFixture<LayoutSweepTests.SweepRecipe>
{
    public static TheoryData<string> Pages =>
    [
        "/plan", "/recipes", "/recipes/new", "/recipes/{id}", "/recipes/{warned}", "/recipes/{id}/edit", "/recipes/{id}/prep",
        "/recipes/{id}/prep?kg=2&start=1", "/recipes/{id}/prep?when=now&kg=2&start=1", "/cook", "/what-can-we-make",
        "/pantry", "/products", "/products/new", "/recipes/{id}/products", "/freezer", "/takeaway", "/takeaway/new", "/people", "/people/new", "/plan/{week}/add?date={today}&slot=3", "/plan/{week}/day/{today}", "/plan/{week}/out?date={today}&slot=3",
        "/plan/entries/{entry}/didnt-happen?week={week}", "{session}", "{session}/steps", "{session}/ingredients", "{session}/finish", "{session}/timeline", "/shopping", "/roasts", "/roasts/new", "/more", "/denied", "/not-found",
    ];

    private const string TouchTargets = ".btn, .btn-icon, .tabbar a, .chip--tap, .switch-tap";

    [Theory, MemberData(nameof(Pages))]
    public async Task Every_page_fits_a_320px_phone(string path)
    {
        var page = await fixture.SignInAsync("ashley", width: 320, height: 640);
        await OpenAsync(page, path);

        var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.True(scrollWidth <= 320, $"{path} scrolls sideways: {scrollWidth}px wide");

        var small = new List<string>();
        foreach (var target in await page.Locator(TouchTargets).AllAsync())
        {
            if (!await target.IsVisibleAsync()) continue;
            var box = await target.BoundingBoxAsync();
            if (box is null || box.Height >= 44) continue;
            var label = await target.EvaluateAsync<string>(
                "e => `${e.tagName.toLowerCase()}.${[...e.classList].join('.')} \"${(e.getAttribute('aria-label') ?? e.textContent ?? '').trim()}\"`");
            small.Add($"{label}: {box.Height}px");
        }

        Assert.True(small.Count == 0, $"{path}: targets under 44px tall: {string.Join("; ", small)}");
    }

    [Theory, MemberData(nameof(Pages))]
    public async Task Every_page_has_one_h1_in_both_layouts(string path)
    {
        foreach (var (width, height) in new[] { (390, 844), (1280, 800) })
        {
            var page = await fixture.SignInAsync("ashley", width: width, height: height);
            await OpenAsync(page, path);
            await Expect(page.Locator("h1:visible")).ToHaveCountAsync(1);
            await page.Context.CloseAsync();
        }
    }

    [Theory]
    [InlineData("/plan")]
    [InlineData("/plan/{week}/add?date={today}&slot=3")]
    public async Task The_planning_board_fits_1280_without_scrolling_sideways(string path)
    {
        var page = await fixture.SignInAsync("ashley", width: 1280, height: 800);
        // A rolling week always has all seven days; this week leaves off the ones long gone.
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await page.Locator(".plan-desk .plan-range button[value=rolling]").ClickAsync();
        await Expect(page.Locator(".plan-desk .plan-range button[value=rolling]")).ToHaveAttributeAsync("aria-checked", "true");
        await OpenAsync(page, path);

        await Expect(page.Locator(".board")).ToBeVisibleAsync();
        await Expect(page.Locator("aside.d-aside")).ToBeVisibleAsync();
        await Expect(page.Locator(".board .board__cell")).ToHaveCountAsync(21);
        var scrollWidth = await page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        Assert.True(scrollWidth <= 1280, $"{path} scrolls sideways at 1280: {scrollWidth}px wide");
    }

    [Fact]
    public async Task The_import_button_sits_level_with_the_link_box()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.SetViewportSizeAsync(1440, 900);
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        var input = await page.Locator("#import-url").BoundingBoxAsync();
        var button = await page.Locator("form.import button:has-text('Import')").BoundingBoxAsync();
        Assert.NotNull(input);
        Assert.NotNull(button);
        Assert.InRange(button!.Y + button.Height / 2 - (input!.Y + input.Height / 2), -2, 2);
    }

    [Theory, MemberData(nameof(Pages))]
    public async Task No_link_is_the_browsers_blue(string path)
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await OpenAsync(page, path);

        // Chromium's own link colours, unvisited and visited, on a link's own words (not those of an avatar inside it).
        var blue = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll('a')]
              .filter(a => a.getClientRects().length > 0 && [...a.childNodes].some(n => n.nodeType === Node.TEXT_NODE && n.textContent.trim())
                && ['rgb(0, 0, 238)', 'rgb(85, 26, 139)'].includes(getComputedStyle(a).color))
              .map(a => `a.${[...a.classList].join('.')} "${a.textContent.trim()}"`)
            """);
        Assert.True(blue.Length == 0, $"{path}: links in the browser's blue: {string.Join("; ", blue)}");
    }

    [Theory, MemberData(nameof(Pages))]
    public async Task Every_page_renders_dark(string path)
    {
        var page = await fixture.SignInAsync("ashley");
        await page.Context.AddCookiesAsync([new() { Name = "mise-theme", Value = "dark", Url = fixture.BaseUrl }]);
        await OpenAsync(page, path);

        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
        var background = await page.EvaluateAsync<string>("getComputedStyle(document.body).backgroundColor");
        Assert.Equal("rgb(15, 18, 32)", background);
    }

    private async Task OpenAsync(IPage page, string path) =>
        await page.GotoAsync(fixture.BaseUrl + path
            .Replace("{id}", recipe.Id, StringComparison.Ordinal)
            .Replace("{warned}", recipe.WarnedId, StringComparison.Ordinal)
            .Replace("{entry}", recipe.EntryId, StringComparison.Ordinal)
            .Replace("{session}", recipe.SessionPath, StringComparison.Ordinal)
            .Replace("{week}", PlanUi.WeekOf(PlanUi.Today()), StringComparison.Ordinal)
            .Replace("{today}", PlanUi.Today(), StringComparison.Ordinal));

    /// <summary>One recipe with a roast guide, planned for dinner today, so every page has something on it. Its
    /// ingredients are tagged so no other test's list counts them, and it comes off the plan when the sweep ends
    /// so the shopping count other tests see is unchanged.</summary>
    public sealed class SweepRecipe(E2eFixture fixture) : IAsyncLifetime
    {
        public string Id { get; private set; } = "";
        /// <summary>The plan entry of today's dinner.</summary>
        public string EntryId { get; private set; } = "";
        /// <summary>A cook session of the roast (2 kg, started now, from the recipe alone): "/cook/sessions/{id}".</summary>
        public string SessionPath { get; private set; } = "";
        /// <summary>A recipe with an allergy warning: someone in the household is allergic to an ingredient.</summary>
        public string WarnedId { get; private set; } = "";
        private string title = "";

        public async ValueTask InitializeAsync()
        {
            var page = await fixture.SignInAsync("ashley");
            title = $"Sweep roast with a deliberately long title to wrap {Guid.NewGuid().ToString("N")[..6]}";
            var tag = title[^6..];
            await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
            await page.FillAsync("#title", title);
            await page.FillAsync("#servings", "6");
            await page.FillAsync("#ingredients", $"2 kg rolled rib eye{tag}\n1 tbsp olive oil{tag}");
            await StepsUi.FillAsync(page, "Season the beef.", "Roast it.");
            await page.FillAsync("#tags", "roast, Sunday");
            await page.Locator("#roast").SelectOptionAsync(new SelectOptionValue { Label = "Beef: rolled rib eye / scotch fillet roast" });
            await page.ClickAsync("button:has-text('Save recipe')");
            await Expect(page.Locator("h1")).ToHaveTextAsync(title);
            Id = new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];

            await PlanUi.PlanAsync(page, fixture.BaseUrl, PlanUi.Today(), "recipe", title);
            await Expect(page.Locator(".tonight", new() { HasText = title })).ToHaveCountAsync(1);
            await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(PlanUi.Today())}/day/{PlanUi.Today()}");
            var didnt = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasTextString = title }).GetByRole(AriaRole.Link, new() { Name = "Didn't happen" });
            EntryId = new Uri(fixture.BaseUrl + await didnt.GetAttributeAsync("href")).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[2];

            await page.Context.CloseAsync();

            // Someone allergic to an ingredient of a second recipe, with a long food name to wrap (the no-JS pages).
            page = await fixture.SignInAsync("ashley", javaScript: false);

            // A cook session of the roast, for the cook mode pages.
            await page.GotoAsync($"{fixture.BaseUrl}/recipes/{Id}/prep?when=now&kg=2&start=1");
            await page.Locator(".start-confirm").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
            await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
            SessionPath = new Uri(page.Url).AbsolutePath;

            await page.GotoAsync(fixture.BaseUrl + "/people/new");
            var panel = page.Locator("dialog[open].panel-dialog");
            await panel.Locator("#p-name").FillAsync("Sweeper" + tag);
            await panel.Locator(".segmented--radios label", new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^Child$") }).ClickAsync();
            await panel.Locator("#p-allergies").FillAsync(tag + "sweepnuts");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
            await page.WaitForURLAsync(fixture.BaseUrl + "/people");
            await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
            await page.FillAsync("#title", $"Sweep satay {tag}");
            await page.FillAsync("#servings", "4");
            await page.FillAsync("#ingredients", $"3 tbsp {tag}sweepnut butter with a long description\n500 g chicken{tag}");
            await page.ClickAsync("button:has-text('Save recipe')");
            await Expect(page.Locator("h1")).ToHaveTextAsync($"Sweep satay {tag}");
            WarnedId = new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];
            await page.Context.CloseAsync();
        }

        public async ValueTask DisposeAsync()
        {
            var page = await fixture.SignInAsync("ashley");
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, PlanUi.Today(), title);
            await page.Context.CloseAsync();
        }
    }
}
