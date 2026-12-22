using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// Planning ahead and in batches: one meal on several days from the add sheet ("3 nights", "Weekday lunches", next week),
/// cooked once (the rest are leftovers, bought once) or each time; freezer meals in the Cook list; the week navigation.
/// </summary>
[Collection(E2eCollection.Name)]
public class BatchPlanJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future fortnight (from a Saturday) so tests never share a plan.
    private static DateOnly FreshWeek() => new DateOnly(2048, 1, 4).AddDays(14 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Unique(string name) => $"{name} {Guid.NewGuid().ToString("N")[..6]}";

    private static ILocator Tile(IPage page, DateOnly date) => PlanUi.Tile(page, Text(date));

    private async Task RecipeAsync(IPage page, string title, string ingredient, bool batchable)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "2");
        await page.FillAsync("#ingredients", ingredient);
        if (batchable) await page.Locator("label.recipe-batchable").ClickAsync();
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
    }

    private async Task<ILocator> OpenAddAsync(IPage page, DateOnly week, DateOnly date, int slot, string? query = null)
    {
        var url = $"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(date)}&slot={slot}&kind=recipe";
        if (query is not null) url += "&q=" + Uri.EscapeDataString(query);
        await page.GotoAsync(url);
        var panel = PlanUi.Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        return panel;
    }

    [Fact]
    public async Task Three_nights_cooked_once_buy_once_and_show_leftovers_on_the_other_nights()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var title = Unique("Pasta bake");
        var tag = title[^6..];
        await RecipeAsync(page, title, $"200 g pasta{tag}", batchable: true);
        await Expect(page.Locator(".recipe__batchable")).ToHaveTextAsync("Good for batch cooking");
        var week = FreshWeek();
        var sunday = week.AddDays(1);

        var panel = await OpenAddAsync(page, week, sunday, 3, title);
        await panel.Locator("label.row", new() { HasTextString = title }).First.ClickAsync();
        var bulk = panel.Locator("section.bulk");
        // Good for batch cooking: ticking it chooses cook once.
        await Expect(bulk.Locator("input[name=cooking][value=once]")).ToBeCheckedAsync();
        await bulk.GetByRole(AriaRole.Button, new() { Name = "3 nights" }).ClickAsync();
        await Expect(panel.Locator(".bulk-grid input[name=days]:checked")).ToHaveCountAsync(3);
        // Good for batch cooking: cook once is chosen for it.
        await Expect(panel.Locator("input[name=cooking][value=once]")).ToBeCheckedAsync();
        await panel.Locator("#add-servings").FillAsync("2");
        await Expect(panel.Locator("[data-plan-button]")).ToHaveTextAsync($"Plan {title} for 3 nights");
        await panel.Locator("[data-plan-button]").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(Tile(page, sunday).Locator(".tile__title")).ToHaveTextAsync(title);
        await Expect(Tile(page, sunday.AddDays(1)).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Sunday");
        await Expect(Tile(page, sunday.AddDays(2)).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Sunday");

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        var pasta = page.Locator(".shopping-item", new() { HasTextString = $"pasta{tag}" });
        await Expect(pasta).ToHaveCountAsync(1);
        await Expect(pasta.Locator(".item-amount")).ToHaveTextAsync("600 g"); // 200 g for 2, cooked once for 3 nights of 2
    }

    [Fact]
    public async Task Weekday_lunches_cooked_once_flag_the_last_days_to_freeze()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var title = Unique("Frittata");
        await RecipeAsync(page, title, "6 eggs", batchable: false);
        var week = FreshWeek();
        var monday = week.AddDays(2);

        var panel = await OpenAddAsync(page, week, monday, 2, title);
        await panel.Locator("label.row", new() { HasTextString = title }).First.ClickAsync();
        await Expect(panel.Locator("section.bulk input[name=cooking][value=each]")).ToBeCheckedAsync();
        await panel.Locator("section.bulk").GetByRole(AriaRole.Button, new() { Name = "Weekday lunches (Mon–Fri)" }).ClickAsync();
        await Expect(panel.Locator(".bulk-grid input[name=days]:checked")).ToHaveCountAsync(5);
        // Not marked for batch cooking: cook each time unless changed.
        await Expect(panel.Locator("input[name=cooking][value=each]")).ToBeCheckedAsync();
        await panel.Locator(".bulk__cooking label", new() { HasTextString = "Cook once" }).ClickAsync();
        await Expect(panel.Locator("[data-freeze-warning]")).ToContainTextAsync("Cooked 4+ days earlier — freeze some portions");
        await panel.Locator("#add-servings").FillAsync("1");
        await panel.Locator("[data-plan-button]").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(Tile(page, monday)).ToContainTextAsync($"Lunch: {title}");
        await Expect(Tile(page, week.AddDays(6))).ToContainTextAsync($"Lunch: Leftovers: {title}");
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{Text(week.AddDays(6))}");
        await Expect(PlanUi.DayPanel(page).Locator(".leftovers-freeze")).ToHaveTextAsync("Cooked 4+ days earlier — freeze some portions");

        // On the desktop board the pill wraps inside Friday's card instead of running past its edge.
        await page.SetViewportSizeAsync(1440, 900);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");
        var card = page.Locator(".board__card", new() { HasTextString = title }).Filter(new() { Has = page.Locator(".leftovers-freeze") }).Last;
        await Expect(card).ToBeVisibleAsync();
        var cardBox = await card.BoundingBoxAsync();
        var pillBox = await card.Locator(".leftovers-freeze").BoundingBoxAsync();
        Assert.True(pillBox!.X + pillBox.Width <= cardBox!.X + cardBox.Width + 0.5,
            $"The pill ends at {pillBox.X + pillBox.Width}px, past its card's edge at {cardBox.X + cardBox.Width}px");
        Assert.True(await card.Locator(".leftovers-freeze").EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth"), "The pill's text runs past it");
    }

    [Fact]
    public async Task A_freezer_meal_is_offered_in_the_cook_list_and_comes_out_for_two_nights()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var name = Unique("Beef stew");
        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await page.FillAsync("#fz-name", name);
        await page.FillAsync("#fz-portions", "4");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add to freezer" }).ClickAsync();
        await Expect(page.Locator(".freezer-item", new() { HasTextString = name })).ToHaveCountAsync(1);
        var week = FreshWeek();
        var sunday = week.AddDays(1);

        var panel = await OpenAddAsync(page, week, sunday, 3);
        // The freezer comes before the recipes (saved meals, when any test has made one, come first of all).
        var sections = panel.Locator("#meal-choices h3.section-title");
        await Expect(sections.Filter(new() { HasTextString = "From the freezer" })).ToHaveCountAsync(1);
        var titles = await sections.AllTextContentsAsync();
        Assert.True(Array.IndexOf([.. titles.Select(t => t.Trim())], "From the freezer") < Array.IndexOf([.. titles.Select(t => t.Trim())], "Recipes"),
            "From the freezer should come before Recipes: " + string.Join(", ", titles));
        var row = panel.Locator("label.row", new() { HasTextString = name });
        await Expect(row).ToContainTextAsync("4 portions left");
        await row.ClickAsync();
        // Cook once or each time is for recipes: a freezer meal just comes out each day.
        await Expect(panel.Locator(".bulk__cooking")).ToBeHiddenAsync();
        await panel.Locator("#add-servings").FillAsync("2");
        await panel.Locator("section.bulk").GetByRole(AriaRole.Button, new() { Name = "3 nights" }).ClickAsync();
        await Expect(panel.Locator("[data-freezer-left]")).ToHaveTextAsync("4 portions left in the freezer: each day takes its own.");
        await Expect(panel.Locator("[data-freezer-short]")).ToHaveTextAsync($"Only 4 portions of {name} left — enough for 2 nights.");
        await panel.Locator("label[for='day-" + Text(sunday.AddDays(2)) + "-3']").ClickAsync();
        await Expect(panel.Locator("[data-freezer-short]")).ToHaveCountAsync(0);
        await panel.Locator("[data-plan-button]").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(Tile(page, sunday).Locator(".tile__title")).ToHaveTextAsync(name);
        await Expect(Tile(page, sunday.AddDays(1)).Locator(".tile__title")).ToHaveTextAsync(name);
        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await Expect(page.Locator(".freezer-item", new() { HasTextString = name })).ToHaveCountAsync(0); // all 4 portions out, so it's gone
    }

    [Fact]
    public async Task The_plan_and_the_shopping_list_step_to_next_week_and_jump_ahead()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var week = FreshWeek();
        var next = Text(week.AddDays(7));

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");
        var nav = page.Locator(".only-phone nav.week-nav");
        await nav.GetByRole(AriaRole.Link, new() { Name = "Next week" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{next}");
        await page.Locator(".only-phone nav.week-nav").GetByRole(AriaRole.Link, new() { Name = "Previous week" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");

        // "Week of…" lists the next four weeks from today.
        var thisWeek = DateOnly.Parse(PlanUi.WeekOf(PlanUi.Today()));
        await page.Locator(".only-phone .week-nav__jump summary").ClickAsync();
        var jumps = page.Locator(".only-phone .week-nav__jump a");
        await Expect(jumps).ToHaveCountAsync(4);
        await jumps.Nth(1).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(thisWeek.AddDays(14))}");

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        await page.Locator("nav.week-nav").GetByRole(AriaRole.Link, new() { Name = "Next week" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{next}");
        await page.Locator("nav.week-nav").GetByRole(AriaRole.Link, new() { Name = "This week" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{Text(thisWeek)}");
    }

    [Fact]
    public async Task Without_javascript_a_meal_is_ticked_into_next_week_and_cooked_once()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var title = Unique("Chilli");
        var tag = title[^6..];
        await RecipeAsync(page, title, $"500 g beans{tag}", batchable: false);
        var week = FreshWeek();
        var thursday = week.AddDays(5);
        var nextSaturday = week.AddDays(7);

        var panel = await OpenAddAsync(page, week, thursday, 3, title);
        await panel.Locator("label.row", new() { HasTextString = title }).First.ClickAsync();
        // "Next week" posts the form and comes back with the meal still ticked, showing next week's days.
        await panel.GetByRole(AriaRole.Button, new() { Name = "Next week" }).ClickAsync();
        panel = PlanUi.Panel(page);
        await Expect(panel.Locator(".bulk__range")).ToContainTextAsync("Sat");
        await Expect(panel.Locator($"input[name=pick][value^='r:']:checked")).ToHaveCountAsync(1);
        await Expect(panel.Locator(".bulk__elsewhere")).ToContainTextAsync("dinner");
        await panel.Locator($"label[for='day-{Text(nextSaturday)}-3']").ClickAsync();
        await panel.Locator(".bulk__cooking label", new() { HasTextString = "Cook once" }).ClickAsync();
        await panel.Locator("#add-servings").FillAsync("2");
        await panel.Locator("[data-plan-button]").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(Tile(page, thursday).Locator(".tile__title")).ToHaveTextAsync(title);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(nextSaturday)}");
        await Expect(Tile(page, nextSaturday).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Thursday");
        // Bought once, on Thursday's week: 500 g for 2 plus 2 more for Saturday's leftovers.
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        await Expect(page.Locator(".shopping-item", new() { HasTextString = $"beans{tag}" }).Locator(".item-amount")).ToHaveTextAsync("1 kg");
    }
}
