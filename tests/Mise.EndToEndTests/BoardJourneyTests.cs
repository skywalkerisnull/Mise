using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// The desktop planning board (1280×800): the week as days by meals, dragging cards and shelf items (JS), and the
/// no-JS paths that do the same (a card's "Move to…", a shelf item's "+"). Every test plans in its own far-future week.
/// </summary>
[Collection(E2eCollection.Name)]
public class BoardJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    private static DateOnly FreshWeek() =>
        DateOnly.Parse(PlanUi.WeekOf("2035-01-03")).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Unique() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Cell(IPage page, DateOnly d, int slot = 3) =>
        page.Locator($".board .board__cell[data-date='{Text(d)}'][data-slot='{slot}']");

    private async Task<string> CreateRecipeAsync(IPage page, string title)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"500 g board-{title}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        return title;
    }

    private async Task<string> CreatePlaceAsync(IPage page, string name)
    {
        await page.GotoAsync(fixture.BaseUrl + "/takeaway/new");
        var panel = page.Locator("dialog[open].panel-dialog");
        await panel.Locator("#t-name").FillAsync(name);
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();
        await Expect(page.Locator("#places .row__title", new() { HasTextString = name })).ToHaveCountAsync(1);
        return name;
    }

    [Fact]
    public async Task The_board_shows_the_week_as_days_by_meals()
    {
        var page = await fixture.SignInAsync("ashley");
        var roast = await CreateRecipeAsync(page, $"Board roast {Unique()}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        // Typed: who's eating depends on everyone the e2e sign-ins have added to the household.
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", roast, servings: "4");

        await Expect(page.Locator(".board")).ToBeVisibleAsync();
        await Expect(page.Locator(".week-tiles")).ToBeHiddenAsync();
        await Expect(page.Locator(".board .board__day")).ToHaveCountAsync(7);
        await Expect(page.Locator(".board .board__cell")).ToHaveCountAsync(21);
        var card = Cell(page, sunday).Locator(".board__card");
        await Expect(card.Locator(".board__title")).ToHaveTextAsync(roast);
        await Expect(card.Locator(".board__sub")).ToHaveTextAsync("Recipe · serves 4");
        await Expect(Cell(page, week, 1)).ToHaveAttributeAsync("data-drop-label", "Drop to plan Saturday breakfast");
        await Expect(page.Locator("aside.d-aside h2")).ToHaveTextAsync("Add to the week");
    }

    [Theory]
    [InlineData(1272, false)] // a laptop at 150%: the shelf goes under the board
    [InlineData(1440, false)]
    [InlineData(1600, true)]
    [InlineData(1920, true)]
    public async Task The_days_are_wide_enough_to_read(int width, bool beside)
    {
        var page = await fixture.SignInAsync("ashley", width: width, height: 785);
        var recipe = await CreateRecipeAsync(page, $"Beef curried in sweet peanut sauce {Unique()}");
        await CreatePlaceAsync(page, $"Fish corner {Unique()}");
        var week = FreshWeek();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(week.AddDays(1)), "recipe", recipe, servings: "4");

        var cell = (await Cell(page, week.AddDays(1)).BoundingBoxAsync())!;
        Assert.True(cell.Width >= 118, $"A day is {cell.Width}px wide at {width}.");
        var board = (await page.Locator(".board").BoundingBoxAsync())!;
        var shelf = (await page.Locator("aside.shelf").BoundingBoxAsync())!;
        Assert.Equal(beside, shelf.X >= board.X + board.Width);
        Assert.Equal(!beside, shelf.Y >= board.Y + board.Height);
        // Nothing in a card sticks out of its day.
        Assert.True(await Cell(page, week.AddDays(1)).EvaluateAsync<bool>("c => c.scrollWidth <= c.clientWidth"));
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
        {
            await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark });
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"board-{width}.png") });
        }
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Dragging_a_card_moves_the_meal()
    {
        var page = await fixture.SignInAsync("ashley");
        var pie = await CreateRecipeAsync(page, $"Board pie {Unique()}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var wednesday = week.AddDays(4);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", pie);

        await Cell(page, sunday).Locator(".board__card").DragToAsync(Cell(page, wednesday));

        await Expect(Cell(page, wednesday).Locator(".board__card .board__title")).ToHaveTextAsync(pie);
        await Expect(Cell(page, sunday).Locator(".board__card")).ToHaveCountAsync(0);
        await Expect(Cell(page, sunday)).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("board__cell--empty"));

        // It really moved: a reload shows the same.
        await page.ReloadAsync();
        await Expect(Cell(page, wednesday).Locator(".board__card .board__title")).ToHaveTextAsync(pie);
    }

    [Fact]
    public async Task Dragging_a_shelf_place_plans_takeaway()
    {
        var page = await fixture.SignInAsync("ashley");
        var place = await CreatePlaceAsync(page, $"Board pizza {Unique()}");
        var week = FreshWeek();
        var friday = week.AddDays(6);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");

        var item = page.Locator("aside.d-aside .shelf__item", new() { HasTextString = place });
        await item.DragToAsync(Cell(page, friday));

        var card = Cell(page, friday).Locator(".board__card");
        await Expect(card.Locator(".board__title")).ToHaveTextAsync(place);
        await Expect(card.Locator(".board__sub")).ToHaveTextAsync("Takeaway");
        await Expect(card.Locator(".mag.k-takeaway")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Move_to_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false);
        var soup = await CreateRecipeAsync(page, $"Board soup {Unique()}");
        var week = FreshWeek();
        var sunday = week.AddDays(1);
        var wednesday = week.AddDays(4);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(sunday), "recipe", soup);

        var card = Cell(page, sunday).Locator(".board__card");
        await card.Locator("details.menu-wrap > summary").ClickAsync();
        await card.GetByRole(AriaRole.Link, new() { Name = "Move to…" }).ClickAsync();
        var panel = page.Locator("dialog[open]#move-to-panel");
        await Expect(panel.Locator("h2").First).ToHaveTextAsync($"Move {soup}");
        await panel.Locator($"label.night:has(input[value='{Text(wednesday)}'])").ClickAsync();
        await panel.Locator("label:has(input[name=slot][value='3'])").ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Move it" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");

        await Expect(Cell(page, wednesday).Locator(".board__card .board__title")).ToHaveTextAsync(soup);
        await Expect(Cell(page, sunday).Locator(".board__card")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Shelf_plus_plans_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false);
        var place = await CreatePlaceAsync(page, $"Board noodles {Unique()}");
        var week = FreshWeek();
        var friday = week.AddDays(6);

        // Find it with the shelf's search (a plain GET without JS), then press its +.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}");
        await page.Locator("#shelf-q").FillAsync(place);
        await page.Locator("aside.d-aside").GetByRole(AriaRole.Button, new() { Name = "Search" }).ClickAsync();
        await page.Locator("aside.d-aside").GetByRole(AriaRole.Link, new() { Name = $"Add {place} to a day" }).ClickAsync();

        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("h2").First).ToHaveTextAsync("Add a meal");
        await Expect(panel.Locator("input[name=pick][value^='t:']:checked")).ToHaveCountAsync(1);
        await panel.Locator($"label.night:has(input[value='{Text(friday)}'])").ClickAsync();
        await panel.Locator("label:has(input[name=slot][value='3'])").ClickAsync();
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");

        await Expect(Cell(page, friday).Locator(".board__card .board__title")).ToHaveTextAsync(place);
    }

    [Fact]
    public async Task Searching_the_shelf()
    {
        var page = await fixture.SignInAsync("ashley");
        var place = await CreatePlaceAsync(page, $"Board search {Unique()}");
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(FreshWeek())}");

        await page.Locator("#shelf-q").PressSequentiallyAsync(place);

        var items = page.Locator("#shelf-results .shelf__item");
        await Expect(items).ToHaveCountAsync(1);
        await Expect(items.Locator(".row__title")).ToHaveTextAsync(place);
    }
}
