using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// On a phone the week nav is one compact row (‹ the week ›) on the shopping list and the plan, and in dark mode the
/// active tab is a tinted pill with its count on the corner, not a white fill.
/// </summary>
[Collection(E2eCollection.Name)]
public class WeekNavLayoutTests(E2eFixture fixture)
{
    private static async Task AssertOneRowAsync(IPage page, string scope)
    {
        var nav = page.Locator($"{scope} nav.week-nav");
        var previous = await nav.Locator("a[aria-label='Previous week']").BoundingBoxAsync();
        var week = await nav.Locator(".week-nav__jump summary").BoundingBoxAsync();
        var next = await nav.Locator("a[aria-label='Next week']").BoundingBoxAsync();
        Assert.NotNull(previous);
        Assert.NotNull(week);
        Assert.NotNull(next);
        static float Middle(LocatorBoundingBoxResult b) => b.Y + b.Height / 2;
        Assert.True(Math.Abs(Middle(previous) - Middle(week)) <= 2 && Math.Abs(Middle(next) - Middle(week)) <= 2,
            $"{page.Url}: ‹ the week › are not on one row (y {previous.Y}, {week.Y}, {next.Y})");
        Assert.True(previous.X < week.X && week.X < next.X, $"{page.Url}: ‹ the week › are out of order");
        Assert.True(next.X + next.Width <= 390, $"{page.Url}: › is off the screen at {next.X + next.Width}px");
        Assert.True(previous.Height <= 44 && next.Height <= 44, $"{page.Url}: the arrows are taller than 44px");
    }

    [Fact]
    public async Task The_week_nav_is_one_row_at_390px_on_shopping_and_the_plan()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var thisWeek = PlanUi.WeekOf(PlanUi.Today());
        // A week that spans two months has the longest name.
        var across = "2042-12-27";

        foreach (var week in new[] { thisWeek, across })
        {
            await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
            await AssertOneRowAsync(page, "main");
            await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Back to the plan" })).ToHaveCountAsync(0);
            await Expect(page.Locator("main .alert")).ToHaveTextAsync("Tick what we already have at home.");

            await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
            await AssertOneRowAsync(page, ".only-phone");
        }

        // "This week" is a small link away from this week only.
        await Expect(page.Locator(".only-phone nav.week-nav").GetByRole(AriaRole.Link, new() { Name = "This week" })).ToHaveCountAsync(1);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{thisWeek}");
        await Expect(page.Locator("main nav.week-nav").GetByRole(AriaRole.Link, new() { Name = "This week" })).ToHaveCountAsync(0);

        // The week opens "Week of…".
        await page.Locator("main .week-nav__jump summary").ClickAsync();
        await Expect(page.Locator("main .week-nav__jump a")).ToHaveCountAsync(4);
    }

    [Fact]
    public async Task In_dark_mode_the_active_tab_is_a_tinted_pill_with_its_count_on_the_corner()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.Context.AddCookiesAsync([new() { Name = "mise-theme", Value = "dark", Url = fixture.BaseUrl }]);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var title = $"Tab pie {tag}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"200 g flour{tag}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var today = PlanUi.Today();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, today, "recipe", title);
        try
        {
            await page.GotoAsync($"{fixture.BaseUrl}/shopping");
            await Expect(page.Locator("html")).ToHaveAttributeAsync("data-theme", "dark");
            var pill = page.Locator(".tabbar a[aria-current='page'] svg");
            var background = await pill.EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor");
            Assert.NotEqual("rgb(255, 255, 255)", background);

            var count = page.Locator(".tabbar a[aria-current='page'] .count");
            await Expect(count).ToBeVisibleAsync();
            var pillBox = (await pill.BoundingBoxAsync())!;
            var countBox = (await count.BoundingBoxAsync())!;
            // On the pill's top-right corner: mostly past its right edge, and no lower than its middle.
            Assert.True(countBox.X + countBox.Width / 2 >= pillBox.X + pillBox.Width - 4,
                $"The count ({countBox.X}+{countBox.Width}) covers the pill ({pillBox.X}+{pillBox.Width})");
            Assert.True(countBox.Y <= pillBox.Y, $"The count ({countBox.Y}) sits below the pill's top ({pillBox.Y})");
        }
        finally
        {
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, today, title);
        }
    }
}
