using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class KitchenJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private async Task CreateRecipeAsync(IPage page, string title, string ingredients, string? roastGuide = null)
    {
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "6");
        await page.FillAsync("#ingredients", ingredients);
        if (roastGuide is not null) await page.Locator("#roast").SelectOptionAsync(new SelectOptionValue { Label = roastGuide });
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
    }

    [Fact]
    public async Task Garden_zucchinis_find_recipes_and_come_off_the_shopping_list()
    {
        var page = await fixture.SignInAsync("ashley");
        var tag = Tag();
        var veg = $"zuc{tag}";
        await CreateRecipeAsync(page, $"Fritters {tag}", $"3 {veg}s, grated\n100 g feta{tag}");
        await CreateRecipeAsync(page, $"Stew {tag}", $"1 kg beef{tag}");

        await Nav.MainNav(page, "Pantry").ClickAsync();
        await page.FillAsync("#pt-name", $"{veg}s");
        await page.Locator("#pt-where").SelectOptionAsync("3");
        await page.ClickAsync("form button:has-text('Add')");
        await Expect(page.Locator(".pantry-item", new() { HasText = $"{veg}s" })).ToContainTextAsync("Ready to pick");

        // What can we make: what's ready in the garden is pre-ticked.
        await Nav.MainNav(page, "What can we make").ClickAsync();
        await Expect(page.Locator(".chip", new() { HasText = $"{veg}s" }).Locator("input")).ToBeCheckedAsync();
        await page.ClickAsync("button:has-text('Find recipes')");
        var match = page.Locator(".match", new() { HasText = $"Fritters {tag}" });
        await Expect(match).ToContainTextAsync($"feta{tag}"); // what's missing
        await Expect(page.Locator(".match", new() { HasText = $"Stew {tag}" })).ToHaveCountAsync(0);

        // Plan it for tonight, and the zucchinis are already ticked on the shopping list.
        await match.Locator("button:has-text('Plan for tonight')").ClickAsync();
        await Expect(page.Locator(".tonight", new() { HasText = $"Fritters {tag}" })).ToHaveCountAsync(1);
        await page.GotoAsync(fixture.BaseUrl + "/shopping");
        await Expect(page.Locator(".shopping-items.have .shopping-item", new() { HasText = veg })).ToContainTextAsync("in the garden");
        await Expect(page.Locator(".shopping-items:not(.have) .shopping-item", new() { HasText = $"feta{tag}" })).ToHaveCountAsync(1);

        // Remove the plan again so other tests' shopping lists for this week are unaffected.
        await PlanUi.RemoveAsync(page, fixture.BaseUrl, PlanUi.Today(), $"Fritters {tag}");
    }

    [Fact]
    public async Task Start_prepping_a_3kg_rib_eye_lays_out_the_whole_timeline()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Rib eye {Tag()}";
        await CreateRecipeAsync(page, title, "3 kg rolled rib eye", roastGuide: "Beef: rolled rib eye / scotch fillet roast");

        // The start sheet (no JS needed); Task 6 rewrites the timeline it opens.
        await page.GotoAsync(page.Url.TrimEnd('/') + "/prep");
        var sheet = page.Locator("dialog#start-panel[open]");
        await sheet.Locator("#kg").FillAsync("3");
        await sheet.Locator(".segmented--radios label", new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^Rare$") }).ClickAsync();
        await sheet.Locator(".segmented--radios label", new() { HasTextString = "Eat at a set time" }).ClickAsync();
        await sheet.Locator("#serve").FillAsync("18:30");
        await sheet.Locator("button[name=start][value='1']").ClickAsync();

        await Expect(page.Locator(".roast-summary")).ToContainTextAsync("1 h 30 min"); // 30 min/kg × 3 kg
        await Expect(page.Locator(".roast-summary")).ToContainTextAsync("60°C");
        var steps = page.Locator(".timeline li");
        await Expect(steps).ToHaveCountAsync(5);
        await Expect(steps.Nth(0)).ToContainTextAsync("Out of the fridge onto the bench");
        await Expect(steps.Nth(0).Locator(".time")).ToHaveTextAsync("4:20 pm"); // 6:30 pm − 20 rest − 90 oven − 20 bench
        await Expect(steps.Nth(2)).ToContainTextAsync("Into the oven at 200°C");
        await Expect(steps.Nth(2).Locator(".time")).ToHaveTextAsync("4:40 pm");
        await Expect(steps.Nth(3)).ToContainTextAsync("probe reads 60°C");
        await Expect(steps.Nth(4).Locator(".time")).ToHaveTextAsync("6:30 pm");
        await Expect(steps.Nth(0)).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("upcoming|current|done")); // the countdown script is running
        await Expect(page.Locator("[data-status]")).Not.ToBeEmptyAsync();

        // A 2 kg joint is quicker.
        await page.GotoAsync(page.Url.Replace("kg=3", "kg=2"));
        await Expect(page.Locator(".roast-summary")).ToContainTextAsync("1 h");
        await Expect(page.Locator(".timeline li").Nth(2).Locator(".time")).ToHaveTextAsync("5:10 pm");
    }

    [Fact]
    public async Task A_parent_tunes_a_roasting_guide_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false);
        var name = $"Our oven lamb {Tag()}";

        await page.GotoAsync(fixture.BaseUrl + "/roasts/new");
        await page.FillAsync("#name", name);
        await page.FillAsync("#oven", "170");
        await page.FillAsync("#bench", "30");
        await page.FillAsync("#rest", "15");
        await page.FillAsync("input[name='MinutesPerKg[1]']", "45");
        await page.FillAsync("input[name='TargetCoreC[1]']", "60");
        await page.ClickAsync("button:has-text('Save guide')");

        var card = page.Locator(".match", new() { HasText = name });
        await Expect(card).ToContainTextAsync("170°C");
        await Expect(card).ToContainTextAsync("bench 30 min");
        await Expect(card.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(card.Locator("tbody tr")).ToContainTextAsync("Medium rare");


    }
}
