using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class PlanJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future week (a Saturday) so tests never share a plan.
    private static string FreshWeek() =>
        new DateOnly(2031, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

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

    private static string Plus(string date, int days) => DateOnly.Parse(date).AddDays(days).ToString("yyyy-MM-dd");

    [Fact]
    public async Task A_parent_plans_dinners_and_gets_a_combined_shopping_list()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var pie = await CreateRecipeAsync(page, $"Pie {id}", $"200g cream-{id}\n2 onions-{id}");
        var tart = await CreateRecipeAsync(page, $"Tart {id}", $"100 g cream-{id}");
        var week = FreshWeek();
        var sunday = Plus(week, 1);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(page.Locator("section.empty", new() { HasText = "Nothing planned yet" })).ToHaveCountAsync(1);

        await PlanUi.PlanAsync(page, fixture.BaseUrl, week, "recipe", pie, servings: "8");
        await Expect(page.Locator(".week-tiles .tile")).ToHaveCountAsync(7);
        await Expect(page.Locator(".week-tiles .tile").First.Locator(".dayblock")).ToContainTextAsync("Sat");
        await Expect(PlanUi.Tile(page, week).Locator(".tile__title")).ToHaveTextAsync(pie);
        await Expect(PlanUi.Tile(page, week).Locator(".tile__sub")).ToHaveTextAsync("Recipe · serves 8");
        await PlanUi.PlanAsync(page, fixture.BaseUrl, sunday, "recipe", tart, servings: "4");
        await Expect(PlanUi.Tile(page, sunday)).ToContainTextAsync(tart);

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        var cream = page.Locator(".shopping-item", new() { HasText = $"cream-{id}" });
        await Expect(cream.Locator(".item-amount")).ToHaveTextAsync("500 g"); // 200 g × 2 + 100 g
        await Expect(cream.Locator(".item-sources")).ToContainTextAsync(pie);
        await Expect(cream.Locator(".item-sources")).ToContainTextAsync(tart);

        // Tick it off as already in the pantry: it moves to "Already have" in place.
        await cream.GetByRole(AriaRole.Checkbox).ClickAsync();
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = $"cream-{id}" })).ToHaveCountAsync(1);
        await page.ReloadAsync();
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = $"cream-{id}" })).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task The_kids_vote_and_a_parent_picks_the_winner()
    {
        var parent = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var tacos = await CreateRecipeAsync(parent, $"Tacos {id}", "1 kg mince");
        var curry = await CreateRecipeAsync(parent, $"Curry {id}", "1 kg chicken");
        var week = FreshWeek();

        await PlanUi.PlanAsync(parent, fixture.BaseUrl, week, "recipe", tacos, mode: "vote");
        await PlanUi.PlanAsync(parent, fixture.BaseUrl, week, "recipe", curry, mode: "vote");
        var vote = parent.Locator($".tile--vote[data-date='{week}']");
        await Expect(vote.Locator(".vote-btn")).ToHaveCountAsync(2);
        await Expect(vote.Locator(".tile__sub")).ToHaveTextAsync("No votes yet");

        var kid = await fixture.SignInAsync("child-sam", width: 390, height: 844);
        await kid.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        var kidVote = kid.Locator($".tile--vote[data-date='{week}']");
        await Expect(kidVote.Locator("a:has-text('Pick')")).ToHaveCountAsync(0);
        await Expect(kid.Locator(".tile .btn-icon--primary")).ToHaveCountAsync(0);
        await kidVote.Locator(".vote-btn", new() { HasText = tacos }).ClickAsync();
        await Expect(kidVote.Locator(".vote-btn--mine")).ToContainTextAsync(tacos);
        await Expect(kidVote.Locator(".vote-btn--mine small")).ToContainTextAsync("child-sam");
        await Expect(kidVote.Locator(".tile__title")).ToHaveTextAsync($"Your vote: {tacos}");

        await parent.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(vote.Locator(".tile__sub")).ToHaveTextAsync("1 vote so far");
        await vote.Locator("a:has-text('Pick')").ClickAsync();
        var winner = PlanUi.DayPanel(parent).Locator(".entry.candidate", new() { HasText = tacos });
        await Expect(winner).ToContainTextAsync("1 vote");
        await winner.GetByRole(AriaRole.Button, new() { Name = "Pick" }).ClickAsync();
        await Expect(PlanUi.DayPanel(parent)).ToHaveCountAsync(0);
        await Expect(parent.Locator(".tile--vote")).ToHaveCountAsync(0);
        await Expect(PlanUi.Tile(parent, week).Locator(".tile__title")).ToHaveTextAsync(tacos);
    }

    [Fact]
    public async Task Planning_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var soup = await CreateRecipeAsync(page, $"Soup {id}", "1 l stock");
        var week = FreshWeek();

        await PlanUi.PlanAsync(page, fixture.BaseUrl, week, "recipe", soup);
        await Expect(PlanUi.Tile(page, week).Locator(".tile__title")).ToHaveTextAsync(soup);

        await PlanUi.RemoveAsync(page, fixture.BaseUrl, week, soup);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(page.Locator("section.empty", new() { HasText = "Nothing planned yet" })).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task A_double_batch_goes_in_the_freezer_and_comes_back_out_onto_the_plan()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var goulash = await CreateRecipeAsync(page, $"Goulash {id}", $"500 g beef-{id}");
        var week = FreshWeek();
        var nextWeek = FreshWeek(); // a later week of its own, so no other test shares it

        // Cook a double batch: the shopping list covers both, and the extra goes in the freezer.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/add?date={week}&slot=3&kind=recipe&q={Uri.EscapeDataString(goulash)}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = goulash }).ClickAsync();
        await panel.Locator("#add-servings").FillAsync("4");
        await panel.Locator("#add-extra").FillAsync("4");
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await Expect(PlanUi.Tile(page, week).Locator(".tile__sub")).ToHaveTextAsync("Recipe · serves 4, 4 extra to freeze");
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(page.Locator(".shopping-item", new() { HasText = $"beef-{id}" }).Locator(".item-amount")).ToHaveTextAsync("1 kg");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{week}");
        await PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = goulash }).Locator("button:has-text('Cooked & froze')").ClickAsync();
        await Expect(PlanUi.DayPanel(page)).ToHaveCountAsync(0);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{week}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = goulash }).Locator(".chip--success")).ToHaveTextAsync("Had it");

        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        var batch = page.Locator(".freezer-item", new() { HasText = goulash });
        await Expect(batch.Locator(".item-amount")).ToHaveTextAsync("4 portions");

        // Next week, eat three of them from the freezer: nothing to buy, one left.
        await PlanUi.PlanAsync(page, fixture.BaseUrl, nextWeek, "freezer", goulash, servings: "3");
        await Expect(PlanUi.Tile(page, nextWeek)).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bk-freezer\b"));
        await Expect(PlanUi.Tile(page, nextWeek).Locator(".tile__sub")).ToContainTextAsync("Freezer · frozen");
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await Expect(page.Locator(".freezer-item", new() { HasText = goulash }).Locator(".item-amount")).ToHaveTextAsync("1 portion");

        // Asking for more than is left explains why in the open sheet, rather than failing.
        var sunday = Plus(nextWeek, 1);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{nextWeek}/add?date={sunday}&slot=3&kind=freezer");
        await panel.Locator("label.row", new() { HasText = goulash }).ClickAsync();
        await panel.Locator("#add-servings").FillAsync("2");
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await Expect(PlanUi.Panel(page).Locator(".alert--error")).ToContainTextAsync("Only 1 portion");
    }

    [Fact]
    public async Task Tonight_shows_todays_dinner_and_the_morning_after_asks_about_it()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var title = await CreateRecipeAsync(page, $"Tonight pie {id}", $"1 pie crust-{id}");
        var today = PlanUi.Today();

        await PlanUi.PlanAsync(page, fixture.BaseUrl, today, "recipe", title);
        try
        {
            await page.GotoAsync($"{fixture.BaseUrl}/plan");
            var tonight = page.Locator("section.tonight");
            await Expect(tonight).ToContainTextAsync(title);
            await Expect(tonight.Locator(".chip.k-recipe")).ToHaveTextAsync("Recipe");
            await Expect(page.Locator("h2", new() { HasText = "Rest of the week" })).ToHaveCountAsync(1);
            await Expect(page.Locator(".week-tiles .tile[data-date='" + today + "']")).ToHaveCountAsync(0);
            // No clock control here, so the morning prompt is covered by PlanModelTests and PlanComponentTests.
        }
        finally
        {
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, today, title);
        }
    }

    [Fact]
    public async Task The_day_sheet_opens_over_the_plan_and_actions_update_the_week()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var title = await CreateRecipeAsync(page, $"Sheet stew {id}", $"1 kg beef-{id}");
        var week = FreshWeek();
        var sunday = Plus(week, 1);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, week, "recipe", title); // Saturday too, so the week isn't empty after
        await PlanUi.PlanAsync(page, fixture.BaseUrl, sunday, "recipe", title);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await PlanUi.Tile(page, sunday).ClickAsync();
        var sheet = PlanUi.DayPanel(page);
        await Expect(sheet).ToBeVisibleAsync();
        Assert.True(await sheet.EvaluateAsync<bool>("d => d.matches(':modal')"));
        Assert.Equal($"/plan/{week}", new Uri(page.Url).AbsolutePath);
        await Expect(sheet.Locator("#day-panel-title")).ToHaveTextAsync("Sunday");
        await Expect(sheet.Locator(".overlay__title .t-small")).ToContainTextAsync(DateOnly.Parse(sunday).ToString("d MMMM", System.Globalization.CultureInfo.GetCultureInfo("en-AU")) + " · ");
        await Expect(sheet.Locator(".entry.planned")).ToContainTextAsync(title);

        await sheet.Locator(".entry.planned", new() { HasText = title }).GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
        await Expect(PlanUi.DayPanel(page)).ToHaveCountAsync(0);
        await Expect(PlanUi.Tile(page, sunday).Locator(".tile__title")).ToHaveTextAsync("Nothing yet");
    }

    [Fact]
    public async Task The_day_page_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        var id = Guid.NewGuid().ToString("N")[..6];
        var title = await CreateRecipeAsync(page, $"Page pasta {id}", $"500 g pasta-{id}");
        var week = FreshWeek();
        var monday = Plus(week, 2);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, monday, "recipe", title);

        await PlanUi.Tile(page, monday).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}/day/{monday}");
        var sheet = PlanUi.DayPanel(page);
        await Expect(sheet).ToBeVisibleAsync();
        await sheet.Locator(".entry.planned", new() { HasText = title }).GetByRole(AriaRole.Button, new() { Name = "Cooked" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{monday}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned .chip--success")).ToHaveTextAsync("Had it");
        await Expect(PlanUi.DayPanel(page).GetByRole(AriaRole.Button, new() { Name = "Cooked" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Freezer_stock_can_be_added_and_adjusted_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false);
        var name = $"Lasagne {Guid.NewGuid():N}"[..14];

        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await page.FillAsync("#fz-name", name);
        await page.FillAsync("#fz-portions", "2");
        await page.ClickAsync("button:has-text('Add to freezer')");
        var row = page.Locator(".freezer-item", new() { HasText = name });
        await Expect(row.Locator(".item-amount")).ToHaveTextAsync("2 portions");

        await row.GetByRole(AriaRole.Button, new() { Name = $"One fewer portion of {name}" }).ClickAsync();
        await Expect(page.Locator(".freezer-item", new() { HasText = name }).Locator(".item-amount")).ToHaveTextAsync("1 portion");

        var kid = await fixture.SignInAsync("child-alex");
        await kid.GotoAsync($"{fixture.BaseUrl}/freezer");
        await Expect(kid.Locator(".freezer-item", new() { HasText = name })).ToHaveCountAsync(1);
        await Expect(kid.Locator("button:has-text('Add to freezer')")).ToHaveCountAsync(0);
        await Expect(kid.Locator(".freezer-item button")).ToHaveCountAsync(0);
    }
}
