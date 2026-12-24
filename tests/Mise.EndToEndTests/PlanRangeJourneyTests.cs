using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Choosing which days the plan opens on: this week, a rolling week or two weeks, with at most two days gone by.
/// With htmx and as a plain form post.</summary>
[Collection(E2eCollection.Name)]
public class PlanRangeJourneyTests(E2eFixture fixture)
{
    private static string Day(int fromToday) => DateOnly.Parse(PlanUi.Today()).AddDays(fromToday).ToString("yyyy-MM-dd");

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, name + ".png"), FullPage = true });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_plan_remembers_the_days_chosen(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844, planRange: null);
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        var phone = page.Locator(".plan-phone");
        // A device that has never chosen has two days back, today and four ahead.
        await Expect(phone.Locator(".plan-range button[aria-checked=true]")).ToHaveTextAsync("Rolling week");
        await ExpectDaysAsync(4);

        await phone.GetByRole(AriaRole.Radio, new() { Name = "This week" }).ClickAsync();
        await Expect(phone.Locator(".plan-range button[aria-checked=true]")).ToHaveTextAsync("This week");
        await phone.GetByRole(AriaRole.Radio, new() { Name = "Rolling week" }).ClickAsync();
        await Expect(phone.Locator(".plan-range button[aria-checked=true]")).ToHaveTextAsync("Rolling week");
        await Expect(page).ToHaveURLAsync(fixture.BaseUrl + "/plan");
        await ExpectDaysAsync(4);
        await ShotAsync(page, $"range-rolling-390-{javaScript}");

        // The next visit opens the same way; another week is still whole, with no switch.
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await ExpectDaysAsync(4);
        await phone.GetByRole(AriaRole.Radio, new() { Name = "Two weeks" }).ClickAsync();
        await ExpectDaysAsync(11);
        await phone.GetByRole(AriaRole.Link, new() { Name = "Next week" }).ClickAsync();
        await Expect(page.Locator(".plan-range")).ToHaveCountAsync(0);
        await page.Context.CloseAsync();

        async Task ExpectDaysAsync(int ahead)
        {
            await Expect(PlanUi.Tile(page, Day(-2)).First).ToBeVisibleAsync();
            await Expect(PlanUi.Tile(page, Day(-1)).First).ToBeVisibleAsync();
            await Expect(PlanUi.Tile(page, Day(-3))).ToHaveCountAsync(0);
            await Expect(PlanUi.Tile(page, Day(ahead)).First).ToBeVisibleAsync();
            await Expect(PlanUi.Tile(page, Day(ahead + 1))).ToHaveCountAsync(0);
        }
    }

    [Fact]
    public async Task A_change_to_a_later_week_stays_on_the_days_chosen()
    {
        var title = "Range pasta " + Guid.NewGuid().ToString("N")[..6];
        var page = await fixture.SignInAsync("ashley", width: 1440, height: 1000);
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        var desk = page.Locator(".plan-desk");
        await desk.GetByRole(AriaRole.Radio, new() { Name = "Two weeks" }).ClickAsync();
        await Expect(desk.Locator(".board")).ToHaveCountAsync(2);
        await Expect(desk.Locator(".board__day")).ToHaveCountAsync(14);

        // Ten days on is never in this week.
        var date = Day(10);
        var cell = desk.Locator($".board__cell[data-date='{date}'][data-slot='1']");
        await cell.Locator("a[data-panel][href*='/add?']").Last.ClickAsync();
        var panel = PlanUi.Panel(page);
        await panel.Locator("nav.kind-picker a", new() { HasTextString = "Quick" }).ClickAsync();
        await panel.Locator("#n-note").FillAsync(title);
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await Expect(cell).ToContainTextAsync(title);
        await Expect(desk.Locator(".board")).ToHaveCountAsync(2);
        await Expect(page).ToHaveURLAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(PlanUi.Today())}");
        await ShotAsync(page, "range-fortnight-1440");

        // Its menu works from here too.
        await cell.Locator(".board__menu summary").First.ClickAsync();
        await cell.GetByText("Remove", new() { Exact = true }).First.ClickAsync();
        await Expect(cell).Not.ToContainTextAsync(title);
        await Expect(desk.Locator(".board")).ToHaveCountAsync(2);
        await desk.GetByRole(AriaRole.Radio, new() { Name = "Rolling week" }).ClickAsync();
        await Expect(desk.Locator(".board__day")).ToHaveCountAsync(7);
        await ShotAsync(page, "range-rolling-1440");
        await page.Context.CloseAsync();
    }
}
