using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>The add-meal panel: Cook / Freezer / Leftovers / Takeaway, as a sheet (JS) and as a page (no JS).</summary>
[Collection(E2eCollection.Name)]
public class AddMealJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future week (a Saturday) so tests never share a plan.
    private static DateOnly FreshWeek() => new DateOnly(2032, 1, 3).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Unique(string name) => $"{name} {Guid.NewGuid().ToString("N")[..6]}";

    private static ILocator Tile(IPage page, DateOnly date) => PlanUi.Tile(page, Text(date));

    private async Task CreatePlaceAsync(IPage page, string name, string usualOrder = "")
    {
        await page.GotoAsync(fixture.BaseUrl + "/takeaway/new");
        await page.Locator("#t-name").FillAsync(name);
        if (usualOrder.Length > 0) await page.Locator("#t-note").FillAsync(usualOrder);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();
        await Expect(page.Locator("#places .row__title", new() { HasTextString = name })).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task A_parent_plans_takeaway_from_a_saved_place_in_the_sheet()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var place = Unique("Rosso's Pizza");
        await CreatePlaceAsync(page, place, "Two large, one garlic bread");
        var week = FreshWeek();
        var friday = week.AddDays(6);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(friday)}&slot=3&kind=takeaway");
        var panel = PlanUi.Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        Assert.True(await panel.EvaluateAsync<bool>("d => d.matches(':modal')"));
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync("Friday dinner");
        await Expect(panel.Locator("#t-note")).ToHaveValueAsync("");

        await panel.Locator("label.row", new() { HasTextString = place }).ClickAsync();
        await Expect(panel.Locator("#t-note")).ToHaveValueAsync("Two large, one garlic bread");
        await Expect(panel.Locator("[data-plan-button]")).ToHaveTextAsync($"Plan {place} for Friday");
        await panel.Locator("[data-plan-button]").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        var tile = Tile(page, friday);
        await Expect(tile.Locator(".tile__title")).ToHaveTextAsync(place);
        await Expect(tile.Locator(".tile__sub")).ToHaveTextAsync("Takeaway · Two large, one garlic bread");
        await Expect(tile.Locator(".dayblock.k-takeaway")).ToHaveCountAsync(1);
        await Expect(PlanUi.Panel(page)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Takeaway_can_be_planned_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var place = Unique("Thai Orchid");
        await CreatePlaceAsync(page, place, "Green curry");
        var week = FreshWeek();
        var friday = week.AddDays(6);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(friday)}&slot=3");
        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("nav.kind-picker a[aria-current=true]")).ToHaveTextAsync("Cook");
        await panel.Locator("nav.kind-picker a", new() { HasTextString = "Takeaway" }).ClickAsync();
        await Expect(panel.Locator("nav.kind-picker a[aria-current=true]")).ToHaveTextAsync("Takeaway");
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync("Friday dinner");

        await panel.Locator("label.row", new() { HasTextString = place }).ClickAsync();
        await panel.Locator("#t-note").FillAsync("Extra rice");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Plan it" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(Tile(page, friday).Locator(".tile__title")).ToHaveTextAsync(place);
        await Expect(Tile(page, friday).Locator(".tile__sub")).ToHaveTextAsync("Takeaway · Extra rice");
    }

    [Fact]
    public async Task Nothing_chosen_is_explained_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var week = FreshWeek();
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(week)}&slot=3&kind=freezer");
        await PlanUi.Panel(page).GetByRole(AriaRole.Button, new() { Name = "Plan it" }).ClickAsync();
        await Expect(PlanUi.Panel(page).Locator(".alert")).ToHaveTextAsync("Choose what to plan first.");
        await Expect(PlanUi.Panel(page).Locator("nav.kind-picker a[aria-current=true]")).ToHaveTextAsync("Freezer");
    }

    [Fact]
    public async Task Stepping_onto_the_worked_out_servings_keeps_following_whos_eating()
    {
        // The bug: with servings left blank (placeholder = what who's eating works out to), pressing − (or + then −) put that
        // number in the box, so the meal was planned with typed servings and stopped following who's eating.
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var title = Unique("Peanut curry");
        await CreateRecipeAsync(page, title);
        var week = FreshWeek();
        var monday = week.AddDays(2);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(monday)}&slot=3&kind=recipe&q={Uri.EscapeDataString(title)}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = title }).First.ClickAsync();
        var servings = panel.Locator("#add-servings");
        var worked = await servings.GetAttributeAsync("placeholder");
        Assert.False(string.IsNullOrEmpty(worked));

        await panel.GetByRole(AriaRole.Button, new() { Name = "Fewer servings" }).ClickAsync();
        if (worked != "1") await panel.GetByRole(AriaRole.Button, new() { Name = "More servings" }).ClickAsync();
        await Expect(servings).ToHaveValueAsync(""); // back on what who's eating works out to: still blank
        await panel.GetByRole(AriaRole.Button, new() { Name = "More servings" }).ClickAsync();
        await Expect(servings).ToHaveValueAsync((int.Parse(worked!) + 1).ToString());
        await panel.GetByRole(AriaRole.Button, new() { Name = "Fewer servings" }).ClickAsync();
        await Expect(servings).ToHaveValueAsync("");

        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        var row = page.Locator(".shopping-meal", new() { HasTextString = title });
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row.Locator("[data-servings-changed]")).ToHaveCountAsync(0); // not "you changed this"
    }

    [Fact]
    public async Task Leftovers_raise_the_source_servings_on_the_shopping_list()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var title = Unique("Roast beef");
        var tag = title[^6..];
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "6");
        await page.FillAsync("#ingredients", $"600 g beef{tag}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var week = FreshWeek();
        var sunday = Text(week.AddDays(1));
        var monday = Text(week.AddDays(2));
        await PlanUi.PlanAsync(page, fixture.BaseUrl, sunday, "recipe", title, servings: "6");
        await PlanUi.PlanAsync(page, fixture.BaseUrl, monday, "leftovers", title, servings: "4");
        await Expect(Tile(page, week.AddDays(2)).Locator(".tile__sub")).ToHaveTextAsync("Leftovers from Sunday");

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{Text(week)}");
        var beef = page.Locator(".shopping-item", new() { HasTextString = $"beef{tag}" });
        await Expect(beef.Locator(".item-amount")).ToHaveTextAsync("1 kg"); // 600 g for 6, plus 4 more: 1000 g
    }

    [Fact]
    public async Task The_kids_vote_between_two_takeaway_places()
    {
        var parent = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var pizza = Unique("Pizza place");
        var chips = Unique("Chip shop");
        await CreatePlaceAsync(parent, pizza);
        await CreatePlaceAsync(parent, chips);
        var week = FreshWeek();
        var friday = week.AddDays(6);
        await PlanUi.PlanAsync(parent, fixture.BaseUrl, Text(friday), "takeaway", pizza, mode: "vote");
        await PlanUi.PlanAsync(parent, fixture.BaseUrl, Text(friday), "takeaway", chips, mode: "vote");

        var kid = await fixture.SignInAsync("child-ella", width: 390, height: 844);
        await kid.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");
        var vote = kid.Locator($".tile--vote[data-date='{Text(friday)}']");
        await vote.Locator(".vote-btn", new() { HasTextString = chips }).ClickAsync();
        await Expect(vote.Locator(".vote-btn--mine")).ToContainTextAsync(chips);

        await parent.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");
        var parentVote = parent.Locator($".tile--vote[data-date='{Text(friday)}']");
        await Expect(parentVote.Locator(".tile__sub")).ToHaveTextAsync("1 vote so far");
        await Expect(parentVote.Locator(".vote-btn", new() { HasTextString = chips }).Locator("small")).ToContainTextAsync("child-ella");
        await Expect(parentVote.Locator(".vote-btn", new() { HasTextString = pizza }).Locator("small")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(390, 560, true)]
    [InlineData(390, 560, false)]
    [InlineData(1280, 560, true)]
    public async Task Plan_and_vote_stay_in_sight_while_the_list_scrolls(int width, int height, bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: width, height: height);
        var week = FreshWeek();
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(week.AddDays(6))}&slot=3&kind=recipe");
        var panel = PlanUi.Panel(page);
        await Expect(panel).ToBeVisibleAsync();

        // The sheet is taller than the screen: its body scrolls.
        var scroller = panel.Locator(".panel");
        Assert.True(await scroller.EvaluateAsync<bool>("p => p.scrollHeight > p.clientHeight + 40"), "the add sheet should overflow at this height");

        foreach (var atEnd in new[] { false, true })
        {
            if (atEnd) await scroller.EvaluateAsync("p => p.scrollTop = p.scrollHeight");
            foreach (var mode in new[] { "plan", "vote" })
            {
                var button = panel.Locator($"button[name=mode][value={mode}]");
                var box = (await button.BoundingBoxAsync())!;
                Assert.True(box.Y >= 0 && box.Y + box.Height <= height + 0.5, $"{mode} at {box.Y}..{box.Y + box.Height}, screen {height} (scrolled to end: {atEnd})");
                // Nothing in the list paints over it.
                Assert.True(await button.EvaluateAsync<bool>(
                    "b => { const r = b.getBoundingClientRect(); const hit = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2); return b === hit || b.contains(hit); }"),
                    $"{mode} is covered (scrolled to end: {atEnd})");
            }
        }
    }

    private async Task CreateRecipeAsync(IPage page, string title)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "1 onion");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
    }

    private static async Task ExpectBothPlannedAsync(IPage page, DateOnly week, DateOnly day, string first, string second)
    {
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        var titles = Tile(page, day).Locator(".tile__title");
        await Expect(titles).ToHaveCountAsync(2);
        await Expect(titles.Filter(new() { HasTextString = first })).ToHaveCountAsync(1);
        await Expect(titles.Filter(new() { HasTextString = second })).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task A_parent_ticks_two_recipes_for_one_dinner_in_the_sheet()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var pasta = $"Kids pasta {tag}";
        var curry = $"Grown-up curry {tag}";
        await CreateRecipeAsync(page, pasta);
        await CreateRecipeAsync(page, curry);
        var week = FreshWeek();
        var friday = week.AddDays(6);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(friday)}&slot=3&kind=recipe&q={Uri.EscapeDataString(pasta)}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.add-choice", new() { HasTextString = pasta }).ClickAsync();
        await Expect(panel.Locator("[data-plan-button]")).ToHaveTextAsync($"Plan {pasta} for Friday");

        // Searching for the next one keeps the first ticked.
        await panel.Locator("#add-q").FillAsync(curry);
        await Expect(panel.Locator("label.add-choice", new() { HasTextString = curry })).ToHaveCountAsync(1);
        await Expect(panel.Locator("label.add-choice", new() { HasTextString = pasta }).Locator("input[name=pick]")).ToBeCheckedAsync();
        await panel.Locator("label.add-choice", new() { HasTextString = curry }).ClickAsync();
        await Expect(panel.Locator("[data-plan-button]")).ToHaveTextAsync("Plan 2 dishes for Friday");
        await panel.Locator("#add-separate").CheckAsync();

        await panel.Locator("[data-plan-button]").ClickAsync();
        await ExpectBothPlannedAsync(page, week, friday, pasta, curry);
        await Expect(PlanUi.Panel(page)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Two_recipes_can_be_ticked_for_one_dinner_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var pasta = $"Kids pasta {tag}";
        var curry = $"Grown-up curry {tag}";
        await CreateRecipeAsync(page, pasta);
        await CreateRecipeAsync(page, curry);
        var week = FreshWeek();
        var friday = week.AddDays(6);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(friday)}&slot=3&kind=recipe&q={tag}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.add-choice", new() { HasTextString = pasta }).ClickAsync();
        await panel.Locator("label.add-choice", new() { HasTextString = curry }).ClickAsync();
        await Expect(panel.Locator("input[type=checkbox][name=pick]:checked")).ToHaveCountAsync(2);
        await panel.Locator("#add-separate").CheckAsync();
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();

        await ExpectBothPlannedAsync(page, week, friday, pasta, curry);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_dinner_is_added_from_the_week_list(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (pasta, curry) = ($"Kids pasta {tag}", $"Grown-up curry {tag}");
        await CreateRecipeAsync(page, pasta);
        await CreateRecipeAsync(page, curry);
        var week = FreshWeek();
        var friday = week.AddDays(6);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(friday), "recipe", pasta);

        await page.Locator($".week-tiles a.tile-add[aria-label='Add another dinner on Friday']").ClickAsync();
        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync("Friday dinner");
        if (javaScript) Assert.True(await panel.EvaluateAsync<bool>("d => d.matches(':modal')"));
        await panel.Locator("#add-q").FillAsync(curry);
        if (!javaScript) await panel.GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
        await panel.Locator("label.add-choice", new() { HasTextString = curry }).ClickAsync();
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();

        await ExpectBothPlannedAsync(page, week, friday, pasta, curry);
    }

    [Fact]
    public async Task A_second_dinner_is_added_from_the_board()
    {
        var page = await fixture.SignInAsync("ashley", width: 1440, height: 900);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (pasta, curry) = ($"Kids pasta {tag}", $"Grown-up curry {tag}");
        await CreateRecipeAsync(page, pasta);
        await CreateRecipeAsync(page, curry);
        var week = FreshWeek();
        var friday = week.AddDays(6);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(friday), "recipe", pasta);

        var cell = page.Locator($".board__cell[data-date='{Text(friday)}'][data-slot='3']");
        await cell.GetByRole(AriaRole.Link, new() { Name = "Add another dinner on Friday" }).ClickAsync();
        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync("Friday dinner");
        await panel.Locator("#add-q").FillAsync(curry);
        await panel.Locator("label.add-choice", new() { HasTextString = curry }).ClickAsync();
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();

        await Expect(PlanUi.Panel(page)).ToHaveCountAsync(0);
        await Expect(cell.Locator(".board__card")).ToHaveCountAsync(2);
        await Expect(cell).ToContainTextAsync(pasta);
        await Expect(cell).ToContainTextAsync(curry);
    }

    [Fact]
    public async Task Switching_kind_keeps_the_day_and_slot()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var week = FreshWeek();
        var friday = week.AddDays(6);
        var url = $"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(friday)}&slot=3";
        await page.GotoAsync(url);
        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("#add-q")).ToBeVisibleAsync();

        await panel.Locator("nav.kind-picker a", new() { HasTextString = "Takeaway" }).ClickAsync();
        await Expect(panel.Locator("nav.kind-picker a[aria-current=true]")).ToHaveTextAsync("Takeaway");
        await Expect(panel.Locator("#add-places")).ToHaveTextAsync("Our places");
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync("Friday dinner");
        await Expect(panel.Locator("input[type=hidden][name=date]")).ToHaveValueAsync(Text(friday));
        Assert.True(await panel.EvaluateAsync<bool>("d => d.open && d.matches(':modal')"));
        Assert.Equal(url, page.Url);
    }
}
