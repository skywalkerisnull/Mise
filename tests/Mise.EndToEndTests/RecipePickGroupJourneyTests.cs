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
