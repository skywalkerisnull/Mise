using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Allergy warnings: on the recipe page (and who's eating there), in the add sheet and on the plan. They never block.</summary>
[Collection(E2eCollection.Name)]
public class AllergyJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // Each test works in its own far-future week (a Saturday), so meals never meet another test's.
    private static DateOnly FreshWeek() =>
        DateOnly.Parse(PlanUi.WeekOf("2041-01-09")).AddDays(7 * Interlocked.Increment(ref weekOffset));

    private static string Text(DateOnly d) => d.ToString("yyyy-MM-dd");

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Panel(IPage page) => page.Locator("dialog[open].panel-dialog");

    /// <summary>The food as a chip shows it: first letter capitalised.</summary>
    private static string Chip(string food) => char.ToUpperInvariant(food[0]) + food[1..];

    /// <summary>
    /// A person "Ivo{tag}" allergic to "{tag}zorbnuts" and a recipe "Satay {tag}" with "{tag}zorbnut butter" (the tag goes
    /// first: plurals fold at the end of a word). Returns the names and the recipe's id.
    /// </summary>
    private async Task<(string Name, string Food, string Title, string RecipeId)> SetUpAsync()
    {
        var tag = Tag();
        var (name, food, title) = ("Ivo" + tag, tag + "zorbnuts", "Satay " + tag);
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people/new");
        await Panel(page).Locator("#p-name").FillAsync(name);
        await Panel(page).Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Parent$") }).ClickAsync();
        await Panel(page).Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^1$") }).ClickAsync();
        await Panel(page).Locator("#p-allergies").FillAsync(food);
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people");

        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"500 g chicken{tag}\n3 tbsp {tag}zorbnut butter");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var id = new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];
        await page.Context.CloseAsync();
        return (name, food, title, id);
    }

    private static ILocator AllergyAlert(IPage page, string name) =>
        page.Locator(".food-alerts .alert--error strong", new() { HasTextRegex = new Regex($"{Regex.Escape(name)}") });

    [Fact]
    public async Task The_recipe_warns_who_is_allergic()
    {
        var (name, food, _, id) = await SetUpAsync();
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");

        await Expect(AllergyAlert(page, name)).ToHaveTextAsync($"Contains {food} — {name} is allergic");
        var butter = page.Locator("li.ing", new() { HasTextString = "zorbnut butter" });
        await Expect(butter.Locator(".chip.chip--danger")).ToHaveTextAsync(Chip(food));
        await Expect(page.Locator("li.ing", new() { HasTextString = "chicken" }).Locator(".chip")).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = $"{name} is eating, allergic to {food}", Exact = true }))
            .ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Untoggling_the_person_clears_the_warning(bool javaScript)
    {
        var (name, food, _, id) = await SetUpAsync();
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");
        await Expect(AllergyAlert(page, name)).ToHaveCountAsync(1);

        await page.GetByRole(AriaRole.Button, new() { Name = $"{name} is eating, allergic to {food}", Exact = true }).ClickAsync();

        var off = page.GetByRole(AriaRole.Button, new() { Name = $"{name} isn't eating, allergic to {food}", Exact = true });
        await Expect(off).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(AllergyAlert(page, name)).ToHaveCountAsync(0);
        await Expect(page.Locator("li.ing", new() { HasTextString = "zorbnut butter" }).Locator(".chip--danger")).ToHaveCountAsync(0);
        Assert.Contains("eaters=", page.Url);

        // Scaling keeps who's eating.
        await page.FillAsync("#servings", "7");
        await page.Locator("form.scale button").ClickAsync();
        await Expect(page.Locator("#servings")).ToHaveValueAsync("7");
        await Expect(off).ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(page.Locator("li.ing", new() { HasTextString = "zorbnut butter" }).Locator(".chip--danger")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task The_plan_warns_but_still_plans()
    {
        var (name, food, title, _) = await SetUpAsync();
        var friday = FreshWeek().AddDays(6);
        var week = PlanUi.WeekOf(Text(friday));

        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/add?date={Text(friday)}&slot=3&kind=recipe&q={Uri.EscapeDataString(title)}");
        var row = Panel(page).Locator("label.row", new() { HasText = title });
        await Expect(row.Locator(".chip--danger")).ToHaveTextAsync($"{Chip(food)} · {name}");
        await row.ClickAsync();
        await Panel(page).Locator("button[name=mode][value=plan]").ClickAsync();
        await page.WaitForURLAsync($"{fixture.BaseUrl}/plan/{week}");

        var tile = PlanUi.Tile(page, Text(friday));
        await Expect(tile.Locator(".tile__title")).ToHaveTextAsync(title);
        await Expect(tile.Locator(".tile__warn .sr-only")).ToHaveTextAsync($"Contains {food} — {name} is allergic");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{Text(friday)}");
        var day = PlanUi.DayPanel(page);
        await Expect(AllergyAlert(page, name)).ToHaveTextAsync($"Contains {food} — {name} is allergic");

        // Mark them out for dinner: the warning goes with them.
        await day.GetByRole(AriaRole.Button, new() { Name = $"{name}, home for dinner. Mark out", Exact = true }).ClickAsync();
        await Expect(PlanUi.DayPanel(page).GetByRole(AriaRole.Button, new() { Name = $"{name}, out for dinner. Mark home", Exact = true }))
            .ToHaveAttributeAsync("aria-pressed", "false");
        await Expect(AllergyAlert(page, name)).ToHaveCountAsync(0);
    }
}
