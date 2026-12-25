using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>A "Pick from" group typed into the recipe editor, saved, shown on the recipe page and written back unchanged.</summary>
[Collection(E2eCollection.Name)]
public class RecipePickGroupJourneyTests(E2eFixture fixture)
{
    private const string Lines = "1 kg lamb leg\nPick from Vegetables:\n500g pumpkin\n2 sweet potatoes\n? 2 carrots, chopped\n\nsalt, to taste";
    private const string WrittenBack = "1 kg lamb leg\n\nPick from Vegetables:\n500g pumpkin\n2 sweet potatoes\n? 2 carrots, chopped\n\nsalt, to taste";

    private async Task TypeGroupSaveAndSeeItAsync(IPage page, bool javaScript)
    {
        var title = $"Roast lamb {Guid.NewGuid().ToString("N")[..6]}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#ingredients", Lines);
        await Expect(page.Locator("#ingredients-hint")).ToContainTextAsync("Pick from Vegetables:");
        if (javaScript)
        {
            // htmx: the preview says which group each line is in.
            var rows = page.Locator("#ingredient-preview tbody tr");
            await Expect(rows).ToHaveCountAsync(5);
            await Expect(rows.Nth(3)).ToContainTextAsync("Vegetables (optional)");
        }

        await StepsUi.FillAsync(page, "Roast it all.");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var group = page.Locator("#ingredients .ing-group");
        await Expect(group.Locator("h3")).ToHaveTextAsync("Vegetables · pick some");
        await Expect(group.Locator("li.ing")).ToHaveCountAsync(3);
        await Expect(group.Locator("li.ing").Nth(2)).ToContainTextAsync("carrots");
        await Expect(group.Locator("li.ing").Nth(2).Locator(".ing__optional")).ToHaveTextAsync("optional");
        await Expect(group.Locator(".ing__optional")).ToHaveCountAsync(1);
        await Expect(page.Locator("#ingredients li.ing")).ToHaveCountAsync(5);

        // The edit form writes the group back in the same syntax, and saving it unchanged keeps it.
        await page.ClickAsync("a:has-text('Edit')");
        await Expect(page.Locator("textarea#ingredients")).ToHaveValueAsync(WrittenBack);
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        await Expect(page.Locator("#ingredients .ing-group li.ing")).ToHaveCountAsync(3);
        await page.ClickAsync("a:has-text('Edit')");
        await Expect(page.Locator("textarea#ingredients")).ToHaveValueAsync(WrittenBack);
    }

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, name + ".png"), FullPage = true });
    }

    private async Task MakeAChoiceSaveAndSwapItAsync(IPage page, bool javaScript)
    {
        const string line = "750 g chicken thighs or breast, diced";
        const string choice = "1 onion\n\nPick one from Chicken thighs or chicken breast:\n750 g chicken thighs, diced\n? 750 g chicken breast, diced\n\nsalt";
        var title = $"Basil curry {Guid.NewGuid().ToString("N")[..6]}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await StepsUi.FillAsync(page, "Cook the chicken.");
        await page.FillAsync("#ingredients", $"1 onion\n{line}\nsalt");
        if (!javaScript)
        {
            // Without the preview it's offered once the recipe is opened again.
            await page.ClickAsync("button:has-text('Save recipe')");
            await page.ClickAsync("a:has-text('Edit')");
        }

        var offer = page.Locator(".ingredient-choice");
        await Expect(offer).ToContainTextAsync("Chicken thighs or chicken breast");
        await ShotAsync(page, $"choice-offer{(javaScript ? "" : "-nojs")}");
        await offer.GetByRole(AriaRole.Button).ClickAsync();
        await Expect(page.Locator("textarea#ingredients")).ToHaveValueAsync(choice);
        await Expect(offer).ToHaveCountAsync(0);
        await Expect(page.Locator("#title")).ToHaveValueAsync(title);
        await page.ClickAsync("button:has-text('Save recipe')");

        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var group = page.Locator("#ingredients .ing-group");
        await Expect(group.Locator("h3")).ToHaveTextAsync("Chicken thighs or chicken breast · pick one");
        await Expect(group.Locator(".ing__optional")).ToHaveTextAsync("instead");

        // The start sheet: thighs ticked; ticking the breast swaps it, and one is always ticked.
        await page.GotoAsync(page.Url.Split('#', '?')[0] + "/prep");
        var thighs = page.GetByRole(AriaRole.Checkbox, new() { Name = "Chicken thighs" });
        var breast = page.GetByRole(AriaRole.Checkbox, new() { Name = "Chicken breast" });
        await Expect(thighs).ToBeCheckedAsync();
        await Expect(breast).Not.ToBeCheckedAsync();
        if (!javaScript) return;
        await breast.ClickAsync();
        await Expect(breast).ToBeCheckedAsync();
        await Expect(thighs).Not.ToBeCheckedAsync();
        var needs = page.Locator(".start-needs");
        await Expect(needs).ToContainTextAsync("chicken breast");
        await Expect(needs).Not.ToContainTextAsync("chicken thighs");
        await breast.ClickAsync();
        await Expect(breast).ToBeCheckedAsync();
        await ShotAsync(page, "choice-start");
    }

    [Fact]
    public async Task Chicken_thighs_or_breast_becomes_a_choice_in_one_tap_and_swaps_on_the_start_sheet()
    {
        var page = await fixture.SignInAsync("ashley-choice-phone", width: 390, height: 844);
        await MakeAChoiceSaveAndSwapItAsync(page, javaScript: true);
    }

    [Fact]
    public async Task Making_a_choice_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-choice-nojs", javaScript: false);
        await MakeAChoiceSaveAndSwapItAsync(page, javaScript: false);
    }

    [Fact]
    public async Task A_parent_types_a_pick_from_group_on_a_phone_and_sees_it_on_the_recipe()
    {
        var page = await fixture.SignInAsync("ashley-pick-phone", width: 390, height: 844);
        await TypeGroupSaveAndSeeItAsync(page, javaScript: true);
    }

    [Fact]
    public async Task A_pick_from_group_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-pick-nojs", javaScript: false);
        await TypeGroupSaveAndSeeItAsync(page, javaScript: false);
    }
}
