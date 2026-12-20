using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Pick-and-mix meals on the plan: several ticks make one meal, and dishes are added to a planned one.</summary>
[Collection(E2eCollection.Name)]
public class DishesJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    private static DateOnly FreshWeek() => new DateOnly(2046, 1, 6).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private async Task RecipeAsync(IPage page, string title, string course)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.Locator("#title").FillAsync(title);
        await page.Locator("#ingredients").FillAsync("1 onion");
        await StepsUi.FillAsync(page, $"Chop for {title}.", $"Simmer {title}.");
        await page.Locator("#course").SelectOptionAsync(new SelectOptionValue { Label = course });
        await page.GetByRole(AriaRole.Button, new() { Name = "Save recipe" }).ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
    }

    [Theory]
    [InlineData(true, 390)]
    [InlineData(false, 390)]
    [InlineData(true, 1440)]
    public async Task A_roast_its_sauce_and_the_greens_are_one_dinner(bool javaScript, int width)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: width, height: 900);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (sauce, beef) = ($"Aioli {tag}", $"Roast beef {tag}");
        await RecipeAsync(page, sauce, "Sauce");
        await RecipeAsync(page, beef, "Main");
        var week = FreshWeek();
        var day = Text(week.AddDays(1));

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={day}&slot=3&kind=recipe&q={tag}");
        var panel = PlanUi.Panel(page);
        Assert.True(await panel.Locator("nav.kind-picker").EvaluateAsync<bool>("n => [...n.querySelectorAll('a')].every(a => a.scrollWidth <= a.clientWidth)"), "A kind's name spills out of its tile.");
        await panel.Locator("label.row", new() { HasText = sauce }).ClickAsync();
        await panel.Locator("label.row", new() { HasText = beef }).ClickAsync();
        if (javaScript) await Expect(panel.Locator("[data-plan-button]")).ToHaveTextAsync("Plan 2 dishes for Sunday");
        await Expect(panel.Locator("#add-separate")).Not.ToBeCheckedAsync();
        await PlanUi.ShotAsync(page, $"dishes-add-{width}-{javaScript}");
        await panel.Locator("[data-plan-button]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");

        // One dinner, named for the main.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{day}");
        panel = PlanUi.Panel(page);
        await Expect(panel.Locator(".planned h3")).ToHaveTextAsync([beef]);
        await Expect(panel.Locator(".dish .row__title")).ToHaveTextAsync([sauce]);

        await panel.GetByRole(AriaRole.Link, new() { Name = $"Add a dish to {beef}" }).ClickAsync();
        panel = PlanUi.Panel(page);
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync($"Add to {beef}");
        await panel.Locator("nav.kind-picker a", new() { HasTextString = "Quick" }).ClickAsync();
        await panel.Locator("#n-note").FillAsync("Steamed greens");
        await PlanUi.ShotAsync(page, $"dishes-dish-{width}-{javaScript}");
        await panel.Locator("[data-plan-button]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(page.GetByText($"with {sauce} and Steamed greens").Filter(new() { Visible = true })).ToHaveCountAsync(1);
        await PlanUi.ShotAsync(page, $"dishes-plan-{width}-{javaScript}");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{day}");
        panel = PlanUi.Panel(page);
        await PlanUi.ShotAsync(page, $"dishes-day-{width}-{javaScript}");
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Remove {sauce}" }).ClickAsync();
        await Expect(page.GetByText("with Steamed greens").Filter(new() { Visible = true })).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_meal_is_saved_changed_and_planned_again(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 900);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (sauce, beef, name) = ($"Aioli {tag}", $"Roast beef {tag}", $"Sunday roast {tag}");
        await RecipeAsync(page, sauce, "Sauce");
        await RecipeAsync(page, beef, "Main");
        var week = FreshWeek();
        var day = Text(week.AddDays(1));
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={day}&slot=3&kind=recipe&q={tag}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = sauce }).ClickAsync();
        await panel.Locator("label.row", new() { HasText = beef }).ClickAsync();
        await panel.Locator("[data-plan-button]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{day}");
        await PlanUi.Panel(page).GetByRole(AriaRole.Link, new() { Name = "Save this meal" }).ClickAsync();
        await Expect(page.Locator(".saved-dish__title")).ToHaveTextAsync([beef, sauce]);
        await page.Locator("#m-name").FillAsync(name);
        await page.Locator("#m-note").FillAsync("Steamed greens");
        await page.Locator("#m-add-course").SelectOptionAsync(new SelectOptionValue { Label = "Side" });
        await page.GetByRole(AriaRole.Button, new() { Name = "Add this dish" }).ClickAsync();
        await Expect(page.Locator(".saved-dish__title")).ToHaveTextAsync([beef, sauce, "Steamed greens"]);
        await Expect(page.Locator("#m-name")).ToHaveValueAsync(name);
        await PlanUi.ShotAsync(page, $"saved-edit-{javaScript}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save meal" }).ClickAsync();
        await Expect(page.Locator("li.row", new() { HasText = name }).Locator(".row__sub")).ToHaveTextAsync($"{beef} with {sauce} and Steamed greens");

        // The same name again is refused, with what was typed still there.
        await page.GotoAsync(fixture.BaseUrl + "/meals/new");
        await page.Locator("#m-name").FillAsync(name);
        await page.Locator("#m-note").FillAsync("Toast");
        await page.GetByRole(AriaRole.Button, new() { Name = "Save meal" }).ClickAsync();
        await Expect(page.Locator("#m-name-error")).ToContainTextAsync("already have a meal");
        await Expect(page.Locator(".saved-dish__title")).ToHaveTextAsync(["Toast"]);

        // Planned again from the top of the add sheet.
        var next = week.AddDays(3);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/add?date={Text(next)}&slot=3&kind=recipe&q={Uri.EscapeDataString(name)}");
        panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = name }).ClickAsync();
        await PlanUi.ShotAsync(page, $"saved-add-{javaScript}");
        await panel.Locator("[data-plan-button]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{Text(week)}");
        await Expect(page.Locator($".week-tiles .tile[data-date='{Text(next)}']")).ToContainTextAsync($"with {sauce} and Steamed greens");

        await page.GotoAsync(fixture.BaseUrl + "/meals");
        await page.GetByRole(AriaRole.Link, new() { Name = name }).ClickAsync();
        await page.GetByLabel($"Take out {sauce}").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Save meal" }).ClickAsync();
        await Expect(page.Locator("li.row", new() { HasText = name }).Locator(".row__sub")).ToHaveTextAsync($"{beef} with Steamed greens");
        await page.GetByRole(AriaRole.Link, new() { Name = name }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = $"Delete {name}" }).ClickAsync();
        await Expect(page.Locator("li.row", new() { HasText = name })).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(true, 390)]
    [InlineData(false, 390)]
    [InlineData(true, 1440)]
    public async Task The_whole_meal_is_cooked_as_one_set_of_steps(bool javaScript, int width)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: width, height: 900);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (sauce, beef) = ($"Aioli {tag}", $"Roast beef {tag}");
        await RecipeAsync(page, sauce, "Sauce");
        await RecipeAsync(page, beef, "Main");
        var week = FreshWeek();
        var day = Text(week);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{day}/add?date={day}&slot=3&kind=recipe&q={tag}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = sauce }).ClickAsync();
        await panel.Locator("label.row", new() { HasText = beef }).ClickAsync();
        await panel.Locator("[data-plan-button]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{day}");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{day}/day/{day}");
        await PlanUi.Panel(page).GetByRole(AriaRole.Link, new() { Name = "Start cooking", Exact = true }).ClickAsync();
        await Expect(page.Locator("#start-dishes")).ToBeCheckedAsync();
        await Expect(page.Locator(".start-sheet__dishes")).ToContainTextAsync($"With {sauce}");
        await Expect(page.Locator("#prep-preview")).ToContainTextAsync("2 dishes, ready together");
        await PlanUi.ShotAsync(page, $"together-start-{width}-{javaScript}");
        if (javaScript)
        {
            await page.Locator("#start-dishes").UncheckAsync();
            await Expect(page.Locator("#prep-preview")).Not.ToContainTextAsync("2 dishes");
            await page.Locator("#start-dishes").CheckAsync();
            await Expect(page.Locator("#prep-preview")).ToContainTextAsync("2 dishes, ready together");
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "Start cooking", Exact = true }).ClickAsync();
        if (!javaScript) await page.GetByRole(AriaRole.Button, new() { Name = "Start cooking", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/"));
        await Expect(page.Locator(".cook-dish").Filter(new() { Visible = true }).First).ToContainTextAsync(tag);
        await PlanUi.ShotAsync(page, $"together-cook-{width}-{javaScript}");
        var session = new Uri(page.Url).AbsolutePath;
        await page.GotoAsync(fixture.BaseUrl + session + "/ingredients");
        foreach (var dish in new[] { beef, sauce }) await Expect(page.Locator("h3.section-title", new() { HasText = dish }).Filter(new() { Visible = true }).First).ToBeVisibleAsync();
        await PlanUi.ShotAsync(page, $"together-ings-{width}-{javaScript}");
        await page.GotoAsync(fixture.BaseUrl + session + "/timeline");
        await PlanUi.ShotAsync(page, $"together-timeline-{width}-{javaScript}");
    }

    [Fact]
    public async Task Supper_shows_once_it_has_something()
    {
        var page = await fixture.SignInAsync("ashley", width: 1440, height: 900);
        var week = FreshWeek();
        var day = Text(week);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{Text(week)}/day/{day}");
        await Expect(page.Locator(".board__rowlabel")).ToHaveTextAsync(["Breakfast", "Lunch", "Dinner"]);
        await PlanUi.Panel(page).GetByRole(AriaRole.Link, new() { Name = "Add supper" }).ClickAsync();
        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("#add-panel-title")).ToHaveTextAsync("Saturday supper");
        await panel.Locator("nav.kind-picker a", new() { HasTextString = "Quick" }).ClickAsync();
        await panel.Locator("#n-note").FillAsync("Cheese on toast");
        await panel.Locator("[data-plan-button]").ClickAsync();
        await Expect(page.Locator(".board__rowlabel")).ToHaveTextAsync(["Breakfast", "Lunch", "Dinner", "Supper"]);
        await Expect(page.Locator(".board__cell[data-slot='5'] .board__title")).ToHaveTextAsync("Cheese on toast");
        await PlanUi.ShotAsync(page, "supper-board");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task An_open_panel_has_the_only_scrollbar(int width)
    {
        var page = await fixture.SignInAsync("ashley", width: width, height: 700);
        for (var i = 0; i < 4; i++) await RecipeAsync(page, $"Scroll {i} {Guid.NewGuid().ToString("N")[..6]}", "Side");
        var week = Text(FreshWeek());
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/add?date={week}&slot=2&kind=recipe");
        var panel = PlanUi.Panel(page);
        await Expect(panel.Locator("label.row").First).ToBeVisibleAsync();
        Assert.Equal("0 hidden hidden true", await panel.EvaluateAsync<string>(
            "d => { const p = d.querySelector('.panel'); d.scrollTop = 9999; return [d.scrollHeight - d.clientHeight, getComputedStyle(d).overflowY, getComputedStyle(document.documentElement).overflowY, p.scrollHeight > p.clientHeight].join(' '); }"));
    }
}
