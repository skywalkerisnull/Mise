using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class RecipeJourneyTests(E2eFixture fixture)
{
    private const string RecipeEatersNobody = "none";
    private static string Unique(string title) => $"{title} {Guid.NewGuid().ToString("N")[..6]}";

    private async Task<string> CreateRecipeAsync(IPage page, string title)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "2 cups plain flour, sifted\n200g butter\n1 pinch salt");
        await StepsUi.FillAsync(page, "Rub the butter into the flour.", "Bake.");
        await page.FillAsync("#tags", "baking, Sunday");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        return page.Url;
    }

    [Fact]
    public async Task A_parent_adds_a_recipe_and_scales_it()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = Unique("Shortcrust");

        var url = await CreateRecipeAsync(page, title);

        // With people in the household the page scales to who's eating; with nobody eating it shows the
        // recipe's own servings, so this test doesn't depend on which people other tests have added.
        await page.GotoAsync(url + "?eaters=" + RecipeEatersNobody);

        var ingredients = page.Locator("#ingredients li");
        await Expect(ingredients).ToHaveCountAsync(3);
        await Expect(ingredients.Nth(0)).ToContainTextAsync("2 cup");
        await Expect(ingredients.Nth(0)).ToContainTextAsync("plain flour");
        await Expect(page.Locator(".steps li")).ToHaveCountAsync(2);

        // htmx: changing servings swaps the ingredient list in place.
        await page.FillAsync("#servings", "8");
        await page.Locator("#servings").DispatchEventAsync("change");
        await Expect(ingredients.Nth(0)).ToContainTextAsync("4 cup");
        await Expect(ingredients.Nth(1)).ToContainTextAsync("400 g");
    }

    [Fact]
    public async Task Live_search_filters_without_a_page_load()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = Unique("Pavlova");
        await CreateRecipeAsync(page, title);

        await page.GotoAsync(fixture.BaseUrl + "/recipes");
        var urlBefore = page.Url;
        await page.FillAsync("input[name=q]", title);

        await Expect(page.Locator("#results .row")).ToHaveCountAsync(1);
        await Expect(page.Locator("#results .row .row__title")).ToHaveTextAsync(title);
        Assert.Equal(urlBefore, page.Url);
    }

    [Fact]
    public async Task The_core_flow_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false);
        var title = Unique("Damper");

        await CreateRecipeAsync(page, title);
        await page.FillAsync("#servings", "2");
        await page.ClickAsync("button:has-text('Scale')");
        await Expect(page.Locator("#ingredients li").Nth(1)).ToContainTextAsync("100 g");

        await page.GotoAsync(fixture.BaseUrl + "/recipes?q=" + Uri.EscapeDataString(title));
        await Expect(page.Locator("#results .row")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Ingredient_lines_preview_as_they_are_typed()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");

        await page.FillAsync("#ingredients", "1½ tbsp olive oil\nsalt, to taste");

        var rows = page.Locator("#ingredient-preview tbody tr");
        await Expect(rows).ToHaveCountAsync(2);
        await Expect(rows.Nth(0)).ToContainTextAsync("1½");
        await Expect(rows.Nth(0)).ToContainTextAsync("tbsp");
        await Expect(rows.Nth(1)).ToContainTextAsync("to taste");
    }

    [Fact]
    public async Task A_parent_edits_and_deletes_a_recipe()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = Unique("Scones");
        var url = await CreateRecipeAsync(page, title);

        await page.ClickAsync("a:has-text('Edit')");
        await Expect(page.Locator("#title")).ToBeVisibleAsync();
        await page.FillAsync("#title", title + " v2");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title + " v2");

        await page.ClickAsync("a:has-text('Edit')");
        await page.ClickAsync("button:has-text('Delete this recipe')");
        await page.WaitForURLAsync(fixture.BaseUrl + "/recipes");
        await page.GotoAsync(url);
        await Expect(page.Locator("h1")).ToHaveTextAsync("Recipe not found");
    }

    [Fact]
    public async Task A_child_can_read_but_cannot_add_or_edit()
    {
        var parent = await fixture.SignInAsync("ashley");
        var title = Unique("Fairy bread");
        var url = await CreateRecipeAsync(parent, title);

        var child = await fixture.SignInAsync("child-sam");
        await child.GotoAsync(url);
        await Expect(child.Locator("h1")).ToHaveTextAsync(title);
        await Expect(child.Locator("a:has-text('Edit')")).ToHaveCountAsync(0);

        await child.GotoAsync(fixture.BaseUrl + "/recipes");
        await Expect(child.Locator("a:has-text('Add recipe')")).ToHaveCountAsync(0);

        await child.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await Expect(child.Locator("h1")).ToHaveTextAsync("You can't do that");
    }
    private static string RecipeId(IPage page) => new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];

    [Fact]
    public async Task The_recipe_page_shows_timers_and_start_cooking()
    {
        var page = await fixture.SignInAsync("ashley-recipe-phone", width: 390, height: 844);
        var title = Unique("Soffritto");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await StepsUi.FillAsync(page, "Dice the onion.", "Soften it in the oil.");
        await StepsUi.Timer(page, 2).ClickAsync();
        await page.Locator("#steps-editor li.steps-editor__row:nth-child(2) .segmented--radios label", new() { HasTextString = "Fixed" }).ClickAsync();
        await page.FillAsync("#step-2-minutes", "8");
        await page.Locator("#steps-editor li.steps-editor__row:nth-child(2) [data-close-details]").ClickAsync();
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var id = RecipeId(page);

        var steps = page.Locator("ol.method > li.method__step");
        await Expect(steps).ToHaveCountAsync(2);
        await Expect(steps.Nth(0).Locator(".rule")).ToHaveCountAsync(0);
        await Expect(steps.Nth(1).Locator(".rule")).ToHaveTextAsync("8 min");
        await Expect(page.Locator(".method-section .only-phone")).ToHaveTextAsync("2 steps");

        var start = page.Locator(".actionbar a", new() { HasTextString = "Start cooking" });
        await Expect(start).ToBeVisibleAsync();
        await Expect(start).ToHaveAttributeAsync("href", $"/recipes/{id}/prep");
        await Expect(start).ToHaveAttributeAsync("hx-get", $"/recipes/{id}/_prep");
        await Expect(page.Locator(".actionbar a", new() { HasTextString = "Add to plan" })).ToBeVisibleAsync();
        await Expect(page.Locator("aside.recipe__aside")).ToBeHiddenAsync();

        // With JavaScript the start sheet opens over the recipe page.
        await start.ClickAsync();
        await Expect(page.Locator("dialog#start-panel[open]")).ToBeVisibleAsync();
        Assert.Equal($"/recipes/{id}", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task Add_to_plan_from_the_recipe_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-recipe-plan-nojs", javaScript: false);
        var title = Unique("Lasagne");
        await CreateRecipeAsync(page, title);
        var id = RecipeId(page);

        var today = PlanUi.Today();
        var tomorrow = DateOnly.Parse(today).AddDays(1).ToString("yyyy-MM-dd");
        var day = PlanUi.WeekOf(tomorrow) == PlanUi.WeekOf(today) ? tomorrow : today; // the card offers this week's days

        var card = page.Locator("aside.recipe__aside");
        await Expect(card.Locator("a", new() { HasTextString = "Start cooking" })).ToHaveAttributeAsync("href", $"/recipes/{id}/prep");
        await Expect(page.Locator(".actionbar")).ToBeHiddenAsync();
        await card.Locator("#add-plan-day").SelectOptionAsync(day);
        await Expect(card.Locator("#add-plan-meal")).ToHaveValueAsync("3");
        await card.GetByRole(AriaRole.Button, new() { Name = "Plan it" }).ClickAsync();

        var panel = PlanUi.Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        await Expect(panel.Locator($"input[name=pick][value='r:{id}']")).ToBeCheckedAsync();
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{PlanUi.WeekOf(day)}");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(day)}/day/{day}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry", new() { HasTextString = title })).ToHaveCountAsync(1);
        await PlanUi.RemoveAsync(page, fixture.BaseUrl, day, title);
    }
}
