using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>The recipe editor's steps as rows with a timer each (m-recipe-edit, d-recipe-edit), with and without JavaScript.</summary>
[Collection(E2eCollection.Name)]
public class StepEditorJourneyTests(E2eFixture fixture)
{
    private static string Unique(string title) => $"{title} {Guid.NewGuid().ToString("N")[..6]}";

    private static ILocator Row(IPage page, int n) => page.Locator($"#steps-editor li.steps-editor__row:nth-child({n})");

    /// <summary>Opens step <paramref name="n"/>'s timer and sets a fixed timer of <paramref name="minutes"/> ("" leaves it blank).</summary>
    private static async Task SetFixedAsync(IPage page, int n, string minutes)
    {
        await StepsUi.Timer(page, n).ClickAsync();
        await Row(page, n).Locator(".segmented--radios label", new() { HasTextString = "Fixed" }).ClickAsync();
        await page.FillAsync($"#step-{n}-minutes", minutes);
    }

    private static string RecipeId(IPage page) => new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];

    [Fact]
    public async Task Timers_are_set_and_saved_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-steps-nojs", javaScript: false);
        var title = Unique("Soffritto");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#step-1", "Soften the onion");
        await Expect(StepsUi.Timer(page, 1)).ToHaveAttributeAsync("aria-label", "Step 1 timer: none");
        await SetFixedAsync(page, 1, "8");

        await page.GetByRole(AriaRole.Button, new() { Name = "Add a step" }).ClickAsync();
        Assert.Equal(fixture.BaseUrl + "/recipes/new", page.Url);
        await Expect(page.Locator("#step-1")).ToHaveValueAsync("Soften the onion");
        await Expect(page.Locator("#title")).ToHaveValueAsync(title);
        await Expect(StepsUi.Timer(page, 1)).ToHaveAttributeAsync("aria-label", "Step 1 timer: 8 min");
        await page.FillAsync("#step-2", "Simmer");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        // The recipe page's pills arrive with Task 4; the editor reads the stored rule back.
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{RecipeId(page)}/edit");
        await Expect(StepsUi.Timer(page, 1).Locator(".rule")).ToHaveTextAsync("8 min");
        await Expect(StepsUi.Timer(page, 2)).ToHaveAttributeAsync("aria-label", "Step 2 timer: none");
        await Expect(page.Locator("#step-2")).ToHaveValueAsync("Simmer");
        await Expect(page.Locator("#step-3")).ToHaveValueAsync("");
    }

    [Fact]
    public async Task Add_and_move_swap_in_place_with_htmx()
    {
        var page = await fixture.SignInAsync("ashley-steps");
        var title = Unique("Ragu");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await StepsUi.FillAsync(page, "Brown the mince", "Simmer the sauce");
        await SetFixedAsync(page, 2, "45");
        await Row(page, 2).GetByRole(AriaRole.Button, new() { Name = "Set timer" }).ClickAsync();
        await Expect(Row(page, 2).Locator("details.rule-picker")).Not.ToHaveAttributeAsync("open", "");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var id = RecipeId(page);

        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/edit");
        // A stored recipe opens with its rows plus one blank row.
        await Expect(page.Locator("#steps-editor li.steps-editor__row")).ToHaveCountAsync(3);
        await page.FillAsync("#title", "Typed, not saved");
        var before = page.Url;

        await page.GetByRole(AriaRole.Button, new() { Name = "Add a step" }).ClickAsync();
        await Expect(page.Locator("#steps-editor li.steps-editor__row")).ToHaveCountAsync(4);
        await Expect(page.Locator("#title")).ToHaveValueAsync("Typed, not saved");
        Assert.Equal(before, page.Url);

        await page.GetByRole(AriaRole.Button, new() { Name = "Move step 2 up" }).ClickAsync();
        await Expect(page.Locator("#step-1")).ToHaveValueAsync("Simmer the sauce");
        await Expect(page.Locator("#step-2")).ToHaveValueAsync("Brown the mince");
        await Expect(StepsUi.Timer(page, 1).Locator(".rule")).ToHaveTextAsync("45 min");
        await Expect(StepsUi.Timer(page, 2)).ToHaveAttributeAsync("aria-label", "Step 2 timer: none");
        await Expect(page.Locator("#title")).ToHaveValueAsync("Typed, not saved");

        await page.GetByRole(AriaRole.Button, new() { Name = "Delete step 1" }).ClickAsync();
        await Expect(page.Locator("#step-1")).ToHaveValueAsync("Brown the mince");
        await Expect(page.Locator("#steps-editor li.steps-editor__row")).ToHaveCountAsync(3);
    }

    [Fact]
    public async Task A_timer_without_minutes_is_refused_and_the_rows_are_kept()
    {
        var page = await fixture.SignInAsync("ashley-steps-refused", javaScript: false);
        var title = Unique("Minestrone");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await StepsUi.FillAsync(page, "Chop the vegetables", "Soften them", "Simmer");
        await SetFixedAsync(page, 3, "");

        await page.ClickAsync("button:has-text('Save recipe')");

        await Expect(page.Locator("#steps-editor .alert--error")).ToHaveTextAsync("Step 3: give the timer 1 to 1440 minutes.");
        await Expect(page.Locator("#title")).ToHaveValueAsync(title);
        await Expect(page.Locator("#step-1")).ToHaveValueAsync("Chop the vegetables");
        await Expect(page.Locator("#step-2")).ToHaveValueAsync("Soften them");
        await Expect(page.Locator("#step-3")).ToHaveValueAsync("Simmer");
        await Expect(Row(page, 3).Locator("input[type=radio][value=Fixed]")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task A_child_cannot_open_the_editor()
    {
        var parent = await fixture.SignInAsync("ashley-steps-owner");
        var title = Unique("Scones");
        await parent.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await parent.FillAsync("#title", title);
        await StepsUi.FillAsync(parent, "Rub in the butter");
        await parent.ClickAsync("button:has-text('Save recipe')");
        await Expect(parent.Locator("h1")).ToHaveTextAsync(title);
        var id = RecipeId(parent);

        var child = await fixture.SignInAsync("child-steps");
        await child.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/edit");
        await Expect(child.Locator("h1")).ToHaveTextAsync("You can't do that");
        await Expect(child.Locator("#steps-editor")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Enter_in_a_field_saves_the_recipe(bool javaScript)
    {
        var page = await fixture.SignInAsync($"ashley-steps-enter-{(javaScript ? "js" : "nojs")}", javaScript: javaScript);
        var title = Unique("Shakshuka");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await StepsUi.FillAsync(page, "Soften the capsicum", "Crack in the eggs");
        await page.FillAsync("#title", title);

        // Enter submits with the form's default button: Save, not "Move step 1 down" or "Delete step 1".
        await page.Locator("#title").PressAsync("Enter");

        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{RecipeId(page)}/edit");
        await Expect(page.Locator("#step-1")).ToHaveValueAsync("Soften the capsicum");
        await Expect(page.Locator("#step-2")).ToHaveValueAsync("Crack in the eggs");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_step_says_it_cooks_in_the_oven_at_200(bool javaScript)
    {
        var page = await fixture.SignInAsync($"ashley-steps-heat-{(javaScript ? "js" : "nojs")}", javaScript: javaScript);
        var title = Unique("Roast potatoes");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#step-1", "Roast until golden");
        await StepsUi.SetHeatAsync(page, 1, "Oven", 200);
        if (javaScript) await Row(page, 1).GetByRole(AriaRole.Button, new() { Name = "Set timer" }).ClickAsync();

        // Adding a step re-posts the form (swapped in place with htmx, a full page without): the row keeps its appliance.
        await page.GetByRole(AriaRole.Button, new() { Name = "Add a step" }).ClickAsync();
        await Expect(page.Locator("#step-2")).ToHaveCountAsync(1);
        await Expect(StepsUi.Timer(page, 1).Locator(".rule--heat")).ToHaveTextAsync("Oven 200 °C");
        await Expect(StepsUi.Timer(page, 1)).ToHaveAttributeAsync("aria-label", "Step 1 timer: none, cooks in the oven at 200 °C");
        await page.FillAsync("#step-2", "Salt and serve");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var steps = page.Locator("ol.method > li.method__step");
        await Expect(steps.Nth(0).Locator(".rule--heat")).ToHaveTextAsync("Oven 200 °C");
        await Expect(steps.Nth(1).Locator(".rule")).ToHaveCountAsync(0);

        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{RecipeId(page)}/edit");
        await Expect(Row(page, 1).Locator("input[name='Form.Steps[0].Appliance'][value=Oven]")).ToBeCheckedAsync();
        await Expect(page.Locator("#step-1-celsius")).ToHaveValueAsync("200");
        await Expect(Row(page, 2).Locator("input[name='Form.Steps[1].Appliance'][value=Unspecified]")).ToBeCheckedAsync();
    }
}
