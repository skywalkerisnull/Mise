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

    private static ILocator Day(IPage page, string date) => page.Locator($"#d-{date}");

    private static async Task AddAsync(IPage page, string date, string title, string button, string? servings = null, string? freeze = null)
    {
        var form = Day(page, date).Locator(".slot-dinner form.add-entry");
        await form.Locator("select[name=meal]").SelectOptionAsync(new SelectOptionValue { Label = title });
        if (servings is not null) await form.Locator("input[name=servings]").FillAsync(servings);
        if (freeze is not null) await form.Locator("input[name=extraToFreeze]").FillAsync(freeze);
        await form.Locator($"button:has-text('{button}')").ClickAsync();
    }

    [Fact]
    public async Task A_parent_plans_dinners_and_gets_a_combined_shopping_list()
    {
        var page = await fixture.SignInAsync("ashley");
        var id = Guid.NewGuid().ToString("N")[..6];
        var pie = await CreateRecipeAsync(page, $"Pie {id}", $"200g butter-{id}\n2 onions-{id}");
        var tart = await CreateRecipeAsync(page, $"Tart {id}", $"100 g butter-{id}");
        var week = FreshWeek();
        var sunday = DateOnly.Parse(week).AddDays(1).ToString("yyyy-MM-dd");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(page.Locator(".day")).ToHaveCountAsync(7);
        await Expect(page.Locator(".day").First.Locator(".day-name")).ToHaveTextAsync("Saturday");

        await AddAsync(page, week, pie, "Plan", servings: "8");
        await Expect(Day(page, week).Locator(".entry.planned")).ToContainTextAsync(pie);
        await Expect(Day(page, week).Locator(".entry.planned")).ToContainTextAsync("serves 8");
        await AddAsync(page, sunday, tart, "Plan");
        await Expect(Day(page, sunday).Locator(".entry.planned")).ToContainTextAsync(tart);

        await page.ClickAsync("a:has-text('Shopping list')");
        var butter = page.Locator(".shopping-item", new() { HasText = $"butter-{id}" });
        await Expect(butter.Locator(".item-amount")).ToHaveTextAsync("500 g"); // 200 g × 2 + 100 g
        await Expect(butter.Locator(".item-sources")).ToContainTextAsync(pie);
        await Expect(butter.Locator(".item-sources")).ToContainTextAsync(tart);

        // Tick it off as already in the pantry: it moves to "Already have" in place.
        await butter.GetByRole(AriaRole.Checkbox).ClickAsync();
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = $"butter-{id}" })).ToHaveCountAsync(1);
        await page.ReloadAsync();
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = $"butter-{id}" })).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task The_kids_vote_and_a_parent_picks_the_winner()
    {
        var parent = await fixture.SignInAsync("ashley");
        var id = Guid.NewGuid().ToString("N")[..6];
        var tacos = await CreateRecipeAsync(parent, $"Tacos {id}", "1 kg mince");
        var curry = await CreateRecipeAsync(parent, $"Curry {id}", "1 kg chicken");
        var week = FreshWeek();

        await parent.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await AddAsync(parent, week, tacos, "Add option");
        await Expect(Day(parent, week).Locator(".entry.candidate")).ToHaveCountAsync(1);
        await AddAsync(parent, week, curry, "Add option");
        await Expect(Day(parent, week).Locator(".entry.candidate")).ToHaveCountAsync(2);

        var kid = await fixture.SignInAsync("child-sam");
        await kid.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Expect(kid.Locator("form.add-entry")).ToHaveCountAsync(0);
        await Expect(kid.Locator("button:has-text('Pick')")).ToHaveCountAsync(0);
        var tacoOption = Day(kid, week).Locator(".entry.candidate", new() { HasText = tacos });
        await tacoOption.Locator("button:has-text('Vote')").ClickAsync();
        await Expect(Day(kid, week).Locator(".entry.candidate", new() { HasText = tacos }).Locator(".vote-count")).ToHaveTextAsync("1 vote");
        await Expect(Day(kid, week).Locator(".entry.candidate", new() { HasText = tacos })).ToContainTextAsync("child-sam");

        await parent.ReloadAsync();
        var winner = Day(parent, week).Locator(".entry.candidate", new() { HasText = tacos });
        await Expect(winner.Locator(".vote-count")).ToHaveTextAsync("1 vote");
        await winner.Locator("button:has-text('Pick')").ClickAsync();
        await Expect(Day(parent, week).Locator(".entry.candidate")).ToHaveCountAsync(0);
        await Expect(Day(parent, week).Locator(".entry.planned")).ToContainTextAsync(tacos);
    }

    [Fact]
    public async Task Planning_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false);
        var id = Guid.NewGuid().ToString("N")[..6];
        var soup = await CreateRecipeAsync(page, $"Soup {id}", "1 l stock");
        var week = FreshWeek();

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await AddAsync(page, week, soup, "Plan");
        await Expect(Day(page, week).Locator(".entry.planned")).ToContainTextAsync(soup);

        await Day(page, week).Locator(".entry.planned button:has-text('Remove')").ClickAsync();
        await Expect(Day(page, week).Locator(".entry")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task A_double_batch_goes_in_the_freezer_and_comes_back_out_onto_the_plan()
    {
        var page = await fixture.SignInAsync("ashley");
        var id = Guid.NewGuid().ToString("N")[..6];
        var goulash = await CreateRecipeAsync(page, $"Goulash {id}", $"500 g beef-{id}");
        var week = FreshWeek();
        var nextWeek = FreshWeek(); // a later week of its own, so no other test shares it

        // Cook a double batch: the shopping list covers both, and the extra goes in the freezer.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await AddAsync(page, week, goulash, "Plan", servings: "4", freeze: "4");
        var planned = Day(page, week).Locator(".entry.planned", new() { HasText = goulash });
        await Expect(planned).ToContainTextAsync("+4 to freeze");
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(page.Locator(".shopping-item", new() { HasText = $"beef-{id}" }).Locator(".item-amount")).ToHaveTextAsync("1 kg");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}");
        await Day(page, week).Locator(".entry.planned", new() { HasText = goulash }).Locator("button:has-text('Cooked & froze')").ClickAsync();
        await Expect(Day(page, week).Locator(".entry.planned", new() { HasText = goulash })).ToContainTextAsync("Cooked");

        await Nav.MainNav(page, "Freezer").ClickAsync();
        var batch = page.Locator(".freezer-item", new() { HasText = goulash });
        await Expect(batch.Locator(".item-amount")).ToHaveTextAsync("4 portions");

        // Next week, eat three of them from the freezer: nothing to buy, one left.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{nextWeek}");
        await AddAsync(page, nextWeek, $"{goulash} (4 portions left)", "Plan", servings: "3");
        await Expect(Day(page, nextWeek).Locator(".entry.planned .chip.k-freezer")).ToHaveTextAsync("Freezer");
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await Expect(page.Locator(".freezer-item", new() { HasText = goulash }).Locator(".item-amount")).ToHaveTextAsync("1 portion");

        // Asking for more than is left explains why, rather than failing.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{nextWeek}");
        var sunday = DateOnly.Parse(nextWeek).AddDays(1).ToString("yyyy-MM-dd");
        await AddAsync(page, sunday, $"{goulash} (1 portion left)", "Plan", servings: "2");
        await Expect(Day(page, sunday).Locator(".alert--error")).ToContainTextAsync("Only 1 portion");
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
