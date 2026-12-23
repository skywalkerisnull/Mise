using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// Meals that didn't happen: move (with htmx and without JS), swap, turn into leftovers, skip; and "Done shopping"
/// keeping moved meals on the list they were bought on. "Today" is real, so every week is far in the future and a
/// meal's nights start the day after it.
/// </summary>
[Collection(E2eCollection.Name)]
public class DidntHappenJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future week (a Saturday) so tests never share a plan.
    // Two weeks apart: a test may move a meal into the week after its own.
    private static DateOnly FreshWeek() =>
        DateOnly.Parse(PlanUi.WeekOf("2033-01-05")).AddDays(14 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Unique() => Guid.NewGuid().ToString("N")[..6];

    private static string DayAndDate(DateOnly d) => d.ToString("dddd d", System.Globalization.CultureInfo.GetCultureInfo("en-AU"));

    /// <summary>The didn't-happen panel, open (a modal sheet with JS, the page's open dialog without).</summary>
    private static ILocator Panel(IPage page) => page.Locator("dialog[open]#didnt-happen-panel");

    private static ILocator Night(ILocator panel, DateOnly d) => panel.Locator($"label.night:has(input[value='{Text(d)}'])");

    private async Task<string> CreateRecipeAsync(IPage page, string title, string ingredients)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", ingredients);
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        return title;
    }

    /// <summary>Opens the day page and follows the planned meal's link (e.g. "Didn't happen" or "Move").</summary>
    private async Task OpenFromDayAsync(IPage page, DateOnly day, string title, string link)
    {
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(Text(day))}/day/{Text(day)}");
        var entry = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasTextString = title });
        await entry.GetByRole(AriaRole.Link, new() { Name = link, Exact = true }).ClickAsync();
    }

    [Fact]
    public async Task Moving_a_meal_that_did_not_happen_with_htmx()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Unique();
        var roast = await CreateRecipeAsync(page, $"Rib {id} roast", $"2 kg rib eye-{id}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var thursday = week.AddDays(5);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", roast);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(week.AddDays(2)), "leftovers", roast);

        // The day sheet, then Didn't happen: both open over the plan.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");
        await PlanUi.Tile(page, Text(sunday)).ClickAsync();
        await Expect(PlanUi.DayPanel(page)).ToBeVisibleAsync();
        await PlanUi.DayPanel(page).GetByRole(AriaRole.Link, new() { Name = "Didn't happen", Exact = true }).ClickAsync();
        var panel = Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        Assert.True(await panel.EvaluateAsync<bool>("d => d.matches(':modal')"));
        await Expect(panel.Locator("h2").First).ToHaveTextAsync("Sunday's roast didn't happen");
        await Expect(panel.Locator("input[name=what][value=move]")).ToBeCheckedAsync();

        // Choosing Thursday shows what changes, in place.
        await Night(panel, thursday).ClickAsync();
        await Expect(panel.Locator(".alert", new() { HasTextString = $"They'll move to {DayAndDate(thursday.AddDays(1))} too." })).ToHaveCountAsync(1);
        await Expect(panel.Locator(".alert--warn", new() { HasTextString = "That's 4 days later." })).ToHaveCountAsync(1);
        var move = panel.GetByRole(AriaRole.Button, new() { Name = $"Move roast to {DayAndDate(thursday)}" });
        await move.ClickAsync();

        await Expect(Panel(page)).ToHaveCountAsync(0);
        await Expect(PlanUi.Tile(page, Text(thursday)).Locator(".tile__title")).ToHaveTextAsync(roast);
        await Expect(PlanUi.Tile(page, Text(thursday.AddDays(1))).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Thursday");
        await Expect(PlanUi.Tile(page, Text(sunday)).Locator(".tile__title")).ToHaveTextAsync("Nothing yet");
    }

    [Fact]
    public async Task Moving_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        var id = Unique();
        var roast = await CreateRecipeAsync(page, $"Pork {id} roast", $"2 kg pork-{id}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var thursday = week.AddDays(5);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", roast);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(week.AddDays(2)), "leftovers", roast);

        await OpenFromDayAsync(page, sunday, roast, "Didn't happen");
        var panel = Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        await Night(panel, thursday).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Show what changes" }).ClickAsync();

        await Expect(Panel(page).Locator(".alert--warn", new() { HasTextString = "That's 4 days later." })).ToHaveCountAsync(1);
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = $"Move roast to {DayAndDate(thursday)}" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(PlanUi.Tile(page, Text(thursday)).Locator(".tile__title")).ToHaveTextAsync(roast);
        await Expect(PlanUi.Tile(page, Text(thursday.AddDays(1))).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Thursday");
    }

    [Fact]
    public async Task Swapping_two_dinners()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Unique();
        var bolognese = await CreateRecipeAsync(page, $"Spaghetti {id} bolognese", $"500 g mince-{id}");
        var soup = $"Soup {id}";
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await page.FillAsync("#fz-name", soup);
        await page.FillAsync("#fz-portions", "4");
        await page.ClickAsync("button:has-text('Add to freezer')");
        await Expect(page.Locator(".freezer-item", new() { HasText = soup })).ToHaveCountAsync(1);

        var week = FreshWeek();
        var tuesday = week.AddDays(3);
        var wednesday = week.AddDays(4);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(tuesday), "recipe", bolognese);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(wednesday), "freezer", soup, servings: "4");

        await OpenFromDayAsync(page, tuesday, bolognese, "Didn't happen");
        var panel = Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        await Expect(Night(panel, wednesday)).ToContainTextAsync("Swap");
        await Night(panel, wednesday).ClickAsync();
        var card = panel.Locator(".swap-card");
        await Expect(card.Locator("h2")).ToHaveTextAsync($"Swap with {soup}?");
        await Expect(card).ToContainTextAsync($"{soup} moves to {DayAndDate(tuesday)}");
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Swap bolognese and {soup}" }).ClickAsync();

        await Expect(Panel(page)).ToHaveCountAsync(0);
        await Expect(PlanUi.Tile(page, Text(tuesday)).Locator(".tile__title")).ToHaveTextAsync(soup);
        await Expect(PlanUi.Tile(page, Text(wednesday)).Locator(".tile__title")).ToHaveTextAsync(bolognese);
    }

    [Fact]
    public async Task A_choice_made_while_the_last_one_loads_is_kept()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Unique();
        var stew = await CreateRecipeAsync(page, $"Slow {id} stew", $"1 kg chuck-{id}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var monday = week.AddDays(2);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", stew);
        await OpenFromDayAsync(page, sunday, stew, "Didn't happen");
        var panel = Panel(page);

        await PlanUi.SlowFirstAsync(page, "**/plan/entries/_didnt-happen?**");
        await panel.Locator("label.row", new() { HasTextString = "Turn into leftovers" }).ClickAsync();
        await Night(panel, monday).ClickAsync();

        await Expect(panel.GetByRole(AriaRole.Button, new() { Name = $"Plan leftovers for {DayAndDate(monday)}" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Turning_a_meal_into_leftovers()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Unique();
        var stew = await CreateRecipeAsync(page, $"Beef {id} stew", $"1 kg chuck-{id}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var monday = week.AddDays(2);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", stew);

        await OpenFromDayAsync(page, sunday, stew, "Didn't happen");
        var panel = Panel(page);
        await panel.Locator("label.row", new() { HasTextString = "Turn into leftovers" }).ClickAsync();
        await Expect(panel.Locator("input[name=what][value=leftovers]")).ToBeCheckedAsync();
        await Night(panel, monday).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Plan leftovers for {DayAndDate(monday)}" }).ClickAsync();

        await Expect(Panel(page)).ToHaveCountAsync(0);
        await Expect(PlanUi.Tile(page, Text(monday)).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Sunday");
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{Text(sunday)}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasTextString = stew }).Locator(".chip--success")).ToHaveTextAsync("Had it");
    }

    [Fact]
    public async Task Skipping_a_meal_keeps_it_as_a_skipped_line()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        var id = Unique();
        var curry = await CreateRecipeAsync(page, $"Curry {id}", $"1 kg chicken-{id}");
        var week = FreshWeek();
        var tuesday = week.AddDays(3);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(tuesday), "recipe", curry);
        // Something else that week, so it still shows its days (a week with only skipped meals shows "Nothing planned yet").
        var dal = await CreateRecipeAsync(page, $"Dal {id}", $"1 cup lentils-{id}");
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(week), "recipe", dal);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        await Expect(page.Locator(".shopping-item", new() { HasTextString = $"chicken-{id}" })).ToHaveCountAsync(1);

        await OpenFromDayAsync(page, tuesday, curry, "Didn't happen");
        await Panel(page).Locator("label.row", new() { HasTextString = "Skip it" }).ClickAsync();
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = "Show what changes" }).ClickAsync();
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = $"Skip {curry}" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(PlanUi.Tile(page, Text(tuesday))).ToContainTextAsync($"Skipped: {curry}");
        await Expect(PlanUi.Tile(page, Text(tuesday)).Locator(".tile__title")).ToHaveTextAsync("Nothing yet");
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        await Expect(page.Locator(".shopping-item", new() { HasTextString = $"chicken-{id}" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Done_shopping_keeps_moved_meals_on_the_bought_list()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Unique();
        var pie = await CreateRecipeAsync(page, $"Pie {id}", $"500 g steak-{id}");
        var week = FreshWeek();
        var tuesday = week.AddDays(3);
        var nextTuesday = tuesday.AddDays(7);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(tuesday), "recipe", pie);

        // Done shopping (htmx): the list says so in place.
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Done shopping" }).ClickAsync();
        await Expect(page.Locator("#shopping-list .alert--success")).ToContainTextAsync("Shopped ");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Done shopping" })).ToHaveCountAsync(0);

        // Move it to next week through "Move to…", without JS.
        var nojs = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        await OpenFromDayAsync(nojs, tuesday, pie, "Move");
        var move = nojs.Locator("dialog[open]#move-to-panel");
        await Expect(move.Locator("h2").First).ToHaveTextAsync($"Move {pie}");
        await move.GetByRole(AriaRole.Link, new() { Name = "Later week" }).ClickAsync();
        move = nojs.Locator("dialog[open]#move-to-panel");
        await Night(move, nextTuesday).ClickAsync();
        await move.GetByRole(AriaRole.Button, new() { Name = "Move it" }).ClickAsync();
        await nojs.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");

        await nojs.GotoAsync($"{fixture.BaseUrl}/plan/{Text(nextTuesday.AddDays(-3))}");
        await Expect(PlanUi.Tile(nojs, Text(nextTuesday)).Locator(".tile__title")).ToHaveTextAsync(pie);
        await nojs.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        await Expect(nojs.Locator(".shopping-item", new() { HasTextString = $"steak-{id}" })).ToHaveCountAsync(1);
        await nojs.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week.AddDays(7))}");
        await Expect(nojs.Locator(".shopping-item", new() { HasTextString = $"steak-{id}" })).ToHaveCountAsync(0);

        // Not done yet brings the button back.
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Not done yet" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Done shopping" })).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Children_cannot_open_didnt_happen()
    {
        var parent = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Unique();
        var soup = await CreateRecipeAsync(parent, $"Pumpkin {id} soup", $"1 pumpkin-{id}");
        var week = FreshWeek();
        var tuesday = week.AddDays(3);
        await PlanUi.PlanAsync(parent, fixture.BaseUrl, Text(tuesday), "recipe", soup);
        await parent.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{Text(tuesday)}");
        var path = await PlanUi.DayPanel(parent).Locator(".entry.planned", new() { HasTextString = soup })
            .GetByRole(AriaRole.Link, new() { Name = "Didn't happen" }).GetAttributeAsync("href");
        Assert.StartsWith("/plan/entries/", path);

        var kid = await fixture.SignInAsync("child-sam", width: 390, height: 844);
        await kid.GotoAsync(fixture.BaseUrl + path);
        await Expect(kid.Locator("h1")).ToHaveTextAsync("You can't do that");
        await Expect(kid.Locator("#didnt-happen-panel")).ToHaveCountAsync(0);

        await kid.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{Text(tuesday)}");
        var entry = PlanUi.DayPanel(kid).Locator(".entry.planned", new() { HasTextString = soup });
        await Expect(entry).ToHaveCountAsync(1);
        await Expect(entry.GetByRole(AriaRole.Link, new() { Name = "Move", Exact = true })).ToHaveCountAsync(0);
        await Expect(entry.GetByRole(AriaRole.Link, new() { Name = "Didn't happen" })).ToHaveCountAsync(0);
    }
}
