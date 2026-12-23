using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Who's home: the mark-out sheet (htmx and no JS), the day sheet's toggles, a child's own absence, and the board.</summary>
[Collection(E2eCollection.Name)]
public class WhosHomeJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future week (a Saturday), so absences never meet another test's.
    private static DateOnly FreshWeek() =>
        DateOnly.Parse(PlanUi.WeekOf("2037-01-07")).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Panel(IPage page) => page.Locator("dialog[open].panel-dialog");

    private static ILocator Switch(IPage page, string name) =>
        Panel(page).GetByRole(AriaRole.Switch, new() { Name = $"{name} is out", Exact = true });

    /// <summary>Adds a person through the no-JS People page.</summary>
    private async Task AddPersonAsync(string name)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people/new");
        await Panel(page).Locator("#p-name").FillAsync(name);
        await Panel(page).Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Parent$") }).ClickAsync();
        await Panel(page).Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^1$") }).ClickAsync();
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people");
        await page.Context.CloseAsync();
    }

    /// <summary>Marks <paramref name="name"/> out for <paramref name="date"/>'s dinner through the no-JS sheet.</summary>
    private async Task MarkOutAsync(string name, DateOnly date, string note)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var week = PlanUi.WeekOf(Text(date));
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/out?date={Text(date)}&slot=3");
        await Switch(page, name).CheckAsync();
        await Panel(page).Locator("#out-note").FillAsync(note);
        await Panel(page).Locator("button[type=submit].btn--primary").ClickAsync();
        await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Ticking_a_meal_while_the_sheet_catches_up_with_the_last_tick_is_kept()
    {
        var name = "Una" + Tag();
        await AddPersonAsync(name);
        var friday = FreshWeek().AddDays(6);
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(Text(friday))}/day/{Text(friday)}");
        await PlanUi.DayPanel(page).GetByRole(AriaRole.Link, new() { Name = "Mark someone out" }).ClickAsync();
        var panel = Panel(page);
        await Expect(panel.Locator("h2").First).ToHaveTextAsync("Who's out?");

        await PlanUi.SlowFirstAsync(page, "**/_out?**");
        await Switch(page, name).CheckAsync();
        await panel.Locator("label.slot-check", new() { HasTextString = "Lunch" }).ClickAsync();

        var button = panel.Locator("button[type=submit].btn--primary");
        await Expect(button).ToContainTextAsync(name);
        await Expect(button).ToContainTextAsync("lunch");
    }

    [Fact]
    public async Task A_parent_marks_someone_out_for_dinner_in_the_sheet()
    {
        var name = "Ivo" + Tag();
        await AddPersonAsync(name);
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));

        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        var day = PlanUi.DayPanel(page);
        await Expect(day.Locator(".whos-home h2")).ToHaveTextAsync("Who's home for dinner");
        await day.GetByRole(AriaRole.Link, new() { Name = "Mark someone out" }).ClickAsync();

        var panel = Panel(page);
        await Expect(panel.Locator("h2").First).ToHaveTextAsync("Who's out?");
        await Switch(page, name).CheckAsync();
        // The sheet re-renders from the form: the row and the button follow.
        var row = panel.Locator(".row", new() { Has = page.Locator(".row__title", new() { HasTextRegex = new Regex($"^{name}$") }) });
        await Expect(row.Locator(".row__sub")).ToHaveTextAsync("Out · portion 1");
        await Expect(panel.Locator("button[type=submit].btn--primary")).ToHaveTextAsync($"Mark {name} out for dinner");
        await panel.Locator("#out-note").FillAsync("At Nan's");
        await panel.Locator("button[type=submit].btn--primary").ClickAsync();

        await Expect(page.Locator("dialog.panel-dialog[open]")).ToHaveCountAsync(0);
        await Expect(PlanUi.Tile(page, Text(friday)).Locator(".tile__sub"))
            .ToHaveTextAsync(new Regex($@"^\d+ of \d+ home · {name} at Nan's$"));
        Assert.Equal($"{fixture.BaseUrl}/plan/{week}", page.Url);
    }

    [Fact]
    public async Task Marking_out_works_without_javascript()
    {
        var name = "Ivo" + Tag();
        await AddPersonAsync(name);
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));

        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        await PlanUi.DayPanel(page).GetByRole(AriaRole.Link, new() { Name = "Mark someone out" }).ClickAsync();
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == $"/plan/{week}/out");
        await Switch(page, name).CheckAsync();
        await Panel(page).Locator("#out-note").FillAsync("At Nan's");
        await Panel(page).Locator("button[type=submit].btn--primary").ClickAsync();

        await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(PlanUi.Tile(page, Text(friday)).Locator(".tile__sub"))
            .ToHaveTextAsync(new Regex($@"^\d+ of \d+ home · {name} at Nan's$"));

        // Nothing ticked under "Out for": the sheet says so and keeps the choice.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/out?date={Text(friday)}&slot=3");
        await Panel(page).Locator("label[for=out-slot-3]").ClickAsync();
        await Panel(page).Locator("button[type=submit].btn--primary").ClickAsync();
        await Expect(Panel(page).Locator(".alert--error")).ToHaveTextAsync("Choose at least one meal they'll be out for.");
        await Expect(Switch(page, name)).ToBeCheckedAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_day_sheet_toggle_marks_them_home_again(bool javaScript)
    {
        var name = "Ivo" + Tag();
        await AddPersonAsync(name);
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));
        await MarkOutAsync(name, friday, "At Nan's");

        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        var tileSub = PlanUi.Tile(page, Text(friday)).Locator(".tile__sub");
        await Expect(tileSub).ToContainTextAsync(name);

        await PlanUi.DayPanel(page).GetByRole(AriaRole.Button, new() { Name = $"{name}, out for dinner at Nan's. Mark home" }).ClickAsync();

        var toggle = PlanUi.DayPanel(page).GetByRole(AriaRole.Button, new() { Name = $"{name}, home for dinner. Mark out" });
        await Expect(toggle).ToHaveAttributeAsync("aria-pressed", "true");
        // The plan behind the sheet follows (out of band under htmx; the reloaded page without JS). With nobody out, the
        // empty week goes back to "Nothing planned yet", so no tile names them.
        await Expect(page.Locator(".week-tiles .tile", new() { HasTextString = name })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_child_can_only_mark_themselves_out()
    {
        var name = "Ivo" + Tag();
        await AddPersonAsync(name);
        var kid = "kid-" + Tag();
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));

        var page = await fixture.SignInAsync(kid, javaScript: false, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        var day = PlanUi.DayPanel(page);
        await Expect(day.GetByRole(AriaRole.Button, new() { Name = $"{name}, home for dinner. Mark out" })).ToBeDisabledAsync();
        await day.GetByRole(AriaRole.Button, new() { Name = $"{kid}, home for dinner. Mark out" }).ClickAsync();
        await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        await Expect(PlanUi.Tile(page, Text(friday)).Locator(".tile__sub")).ToContainTextAsync(kid);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/out?date={Text(friday)}&slot=3");
        await Expect(Switch(page, kid)).ToBeCheckedAsync();
        await Expect(Switch(page, name)).ToBeDisabledAsync();

        // A crafted post for someone else is refused by the API: the denied page, and nothing stored.
        await Switch(page, name).EvaluateAsync("e => { e.disabled = false; e.checked = true; }");
        await Panel(page).Locator("button[type=submit].btn--primary").ClickAsync();
        await page.WaitForURLAsync($"{fixture.BaseUrl}/denied");
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(PlanUi.Tile(page, Text(friday)).Locator(".tile__sub")).ToContainTextAsync(kid);
        await Expect(page.Locator(".week-tiles .tile", new() { HasTextString = name })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task The_board_shows_who_is_out()
    {
        var name = "Ivo" + Tag();
        await AddPersonAsync(name);
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));
        await MarkOutAsync(name, friday, "At Nan's");

        var page = await fixture.SignInAsync("ashley", width: 1280, height: 800);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        var link = page.Locator($".board .board__cell[data-date='{Text(friday)}'][data-slot='3'] a.board__home");
        await Expect(link).ToHaveAttributeAsync("aria-label",
            new Regex($@"^Who's home Friday dinner: \d+ of \d+\. .*{name} is out, at Nan's\..* Change$"));
        await Expect(link.Locator(".board__sub")).ToContainTextAsync($"{name} out, at Nan's");

        await link.ClickAsync();
        await Expect(Panel(page).Locator("h2").First).ToHaveTextAsync("Who's out?");
        await Expect(Switch(page, name)).ToBeCheckedAsync();
        await Expect(Panel(page).Locator("#out-note")).ToHaveValueAsync("At Nan's");
    }
}
