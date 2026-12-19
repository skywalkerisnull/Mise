using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Who's eating: splitting a dinner between two meals in the add sheet (htmx and no JS), and the eaters panel's servings.</summary>
[Collection(E2eCollection.Name)]
public class EatersJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future week (a Saturday), so meals never meet another test's.
    private static DateOnly FreshWeek() =>
        DateOnly.Parse(PlanUi.WeekOf("2039-01-05")).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Panel(IPage page) => page.Locator("dialog[open].panel-dialog");

    /// <summary>The ticked person tiles in the open panel, other than <paramref name="keep"/>.</summary>
    private static ILocator TickedExcept(IPage page, string keep) =>
        Panel(page).Locator("label.person-check:has(input:checked)").Filter(new() { HasNot = Name(page, keep) });

    /// <summary>A person tile's name (the avatar's initial is text too).</summary>
    private static ILocator Name(IPage page, string name) =>
        page.Locator("span:not(.avatar)", new() { HasTextRegex = new Regex($"^{Regex.Escape(name)}$") });

    /// <summary>Ticks <paramref name="keep"/> and unticks everyone else, one at a time (under htmx each tick re-renders the
    /// sheet). A later meal in a slot starts with nobody ticked, so <paramref name="keep"/> may need ticking.</summary>
    private static async Task TickOnlyAsync(IPage page, string keep)
    {
        var mine = Panel(page).Locator("label.person-check", new() { Has = Name(page, keep) }).Locator("input");
        if (!await mine.IsCheckedAsync())
        {
            await Panel(page).Locator("label.person-check", new() { Has = Name(page, keep) }).ClickAsync();
            await Expect(Panel(page).Locator("label.person-check", new() { Has = Name(page, keep) }).Locator("input")).ToBeCheckedAsync();
        }

        var others = TickedExcept(page, keep);
        for (var left = await others.CountAsync(); left > 0; left--)
        {
            await others.First.ClickAsync();
            await Expect(others).ToHaveCountAsync(left - 1);
        }

        await Expect(Panel(page).Locator("label.person-check:has(input:checked) > span:not(.avatar)")).ToHaveTextAsync(keep);
    }

    /// <summary>Adds a parent with a portion of 1 through the no-JS People page.</summary>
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

    private async Task CreateRecipeAsync(string title)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"500 g eaters-{title}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        await page.Context.CloseAsync();
    }

    /// <summary>Opens the add sheet's page on <paramref name="date"/>'s dinner, searched for <paramref name="title"/>, and picks it.</summary>
    private async Task PickAsync(IPage page, DateOnly date, string title)
    {
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(Text(date))}/add?date={Text(date)}&slot=3&kind=recipe&q={Uri.EscapeDataString(title)}");
        await Panel(page).Locator("label.row", new() { HasText = title }).First.ClickAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_dinners_split_who_is_eating(bool javaScript)
    {
        var tag = Tag();
        var (ivo, una) = ("Ivo" + tag, "Una" + tag);
        await AddPersonAsync(ivo);
        await AddPersonAsync(una);
        await CreateRecipeAsync($"Curry {tag}");
        await CreateRecipeAsync($"Pasta {tag}");
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));

        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        // Curry on the defaults: everyone's ticked.
        await PickAsync(page, friday, $"Curry {tag}");
        await Expect(Panel(page).Locator(".eaters[role=group] .field__label")).ToHaveTextAsync("Who's eating");
        await Expect(Panel(page).Locator("label.person-check", new() { Has = Name(page, una) }).Locator("input")).ToBeCheckedAsync();
        await Panel(page).Locator("button[name=mode][value=plan]").ClickAsync();
        if (javaScript) await Expect(Panel(page)).ToHaveCountAsync(0);
        else await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}");

        // Pasta for Una only.
        await PickAsync(page, friday, $"Pasta {tag}");
        await TickOnlyAsync(page, una);
        if (javaScript)
        {
            // The sheet re-rendered from the form: the servings hint follows the ticks.
            await Expect(Panel(page).Locator("#add-servings")).ToHaveAttributeAsync("placeholder", "1");
        }

        await Panel(page).Locator("button[name=mode][value=plan]").ClickAsync();
        if (javaScript) await Expect(Panel(page)).ToHaveCountAsync(0);
        else await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}");

        var titles = PlanUi.Tile(page, Text(friday)).Locator(".tile__title");
        await Expect(titles.Filter(new() { HasTextString = $"Pasta {tag}" })).ToHaveTextAsync($"Pasta {tag} · {una}");
        var curry = titles.Filter(new() { HasTextString = $"Curry {tag}" });
        await Expect(curry).ToContainTextAsync(ivo);
        await Expect(curry).Not.ToContainTextAsync(una);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Changing_who_is_eating_updates_the_servings(bool javaScript)
    {
        var tag = Tag();
        var ivo = "Ivo" + tag;
        await AddPersonAsync(ivo);
        await CreateRecipeAsync($"Stew {tag}");
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));

        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, Text(friday), "recipe", $"Stew {tag}");
        var sub = PlanUi.Tile(page, Text(friday)).Locator(".tile__sub");
        await Expect(sub).ToHaveTextAsync(new Regex(@"^Recipe · serves \d+$"));

        async Task ChangeAsync(Func<Task> edit)
        {
            await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
            var day = PlanUi.DayPanel(page);
            await day.GetByRole(AriaRole.Link, new() { Name = $"Change who's eating Stew {tag}" }).ClickAsync();
            await Expect(Panel(page).Locator("h2").First).ToHaveTextAsync($"Who's eating Stew {tag}?");
            await edit();
            await Panel(page).GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
            if (javaScript) await Expect(Panel(page)).ToHaveCountAsync(0);
            else await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}");
        }

        await ChangeAsync(() => TickOnlyAsync(page, ivo));
        await Expect(sub).ToHaveTextAsync("Recipe · serves 1");

        await ChangeAsync(() => Panel(page).Locator("#eaters-servings").FillAsync("6"));
        await Expect(sub).ToHaveTextAsync("Recipe · serves 6");

        // The day sheet names who's eating.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        await Expect(PlanUi.DayPanel(page).Locator(".eaters-line__text")).ToHaveTextAsync(ivo);
    }
}
