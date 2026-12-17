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

    private static async Task AddAsync(IPage page, string date, string title, string button, string? servings = null)
    {
        var form = Day(page, date).Locator(".slot-dinner form.add-entry");
        await form.Locator("select[name=recipeId]").SelectOptionAsync(new SelectOptionValue { Label = title });
        if (servings is not null) await form.Locator("input[name=servings]").FillAsync(servings);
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
        await butter.Locator("button.tick").ClickAsync();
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
}
