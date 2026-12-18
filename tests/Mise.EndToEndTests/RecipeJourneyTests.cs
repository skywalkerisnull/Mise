using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class RecipeJourneyTests(E2eFixture fixture)
{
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

        await CreateRecipeAsync(page, title);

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
}
