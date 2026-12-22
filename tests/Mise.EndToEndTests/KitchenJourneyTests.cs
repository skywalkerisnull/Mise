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
        // "Ready to pick" is only for the garden.
        var season = page.Locator("form.pantry-add .pantry-add__season");
        await Expect(season).ToBeHiddenAsync();
        await page.Locator("#pt-where").SelectOptionAsync("2");
        await Expect(season).ToBeHiddenAsync();
        await page.Locator("#pt-where").SelectOptionAsync("3");
        await Expect(season).ToBeVisibleAsync();
        await page.ClickAsync("form button:has-text('Add')");
        await Expect(page.Locator(".pantry-item", new() { HasText = $"{veg}s" })).ToContainTextAsync("Ready to pick");

        // What can we make: what's ready in the garden is pre-ticked.
        await Nav.MainNav(page, "What can we make").ClickAsync();
        await Expect(page.Locator(".chip", new() { HasText = $"{veg}s" }).Locator("input")).ToBeCheckedAsync();
        await page.ClickAsync("button:has-text('Find recipes')");
        var match = page.Locator(".match", new() { HasText = $"Fritters {tag}" });
        await Expect(match).ToContainTextAsync($"Feta{tag}"); // what's missing, in sentence case like the others
        await Expect(page.Locator(".match", new() { HasText = $"Stew {tag}" })).ToHaveCountAsync(0);

        // Plan it for tonight, and the shopping list asks us to check the garden for the zucchinis rather than buy them.
        await match.Locator("button:has-text('Plan for tonight')").ClickAsync();
        await Expect(page.Locator(".tonight", new() { HasText = $"Fritters {tag}" })).ToHaveCountAsync(1);
        await page.GotoAsync(fixture.BaseUrl + "/shopping");
        await Expect(page.Locator("#shopping-check .shopping-check__item", new() { HasText = veg })).ToContainTextAsync("Garden · in season");
        await Expect(page.Locator(".shopping-items .shopping-item", new() { HasText = veg })).ToHaveCountAsync(0);
        await Expect(page.Locator(".shopping-items:not(.have) .shopping-item", new() { HasText = $"feta{tag}" })).ToHaveCountAsync(1);

        // Remove the plan again so other tests' shopping lists for this week are unaffected.
        await PlanUi.RemoveAsync(page, fixture.BaseUrl, PlanUi.Today(), $"Fritters {tag}");
    }

    [Fact]
    public async Task Starting_a_3kg_rib_eye_lays_out_the_whole_timeline()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Rib eye {Tag()}";
        await CreateRecipeAsync(page, title, "3 kg rolled rib eye", roastGuide: "Beef: rolled rib eye / scotch fillet roast");

        // The start sheet without JavaScript, then "Ready to start" with the timeline it will cook to.
        var recipeUrl = page.Url.TrimEnd('/');
        page = await fixture.SignInAsync("ashley", javaScript: false);
        await page.GotoAsync(recipeUrl + "/prep");
        var sheet = page.Locator("dialog#start-panel[open]");
        await sheet.Locator("#kg").FillAsync("3");
        await sheet.Locator(".segmented--radios label", new() { HasTextRegex = new System.Text.RegularExpressions.Regex("^Rare$") }).ClickAsync();
        await sheet.Locator(".segmented--radios label", new() { HasTextString = "Eat at a set time" }).ClickAsync();
        await sheet.Locator("#serve").FillAsync("18:30");
        await sheet.Locator("button[name=start][value='1']").ClickAsync();

        await Expect(page).ToHaveTitleAsync($"Ready to start {title} · Mise");
        var rows = page.Locator(".start-confirm ol.cook-timeline > li");
        ILocator Row(string text) => rows.Filter(new() { Has = page.Locator(".row__title", new() { HasTextString = text }) });
        await Expect(Row("Out of the fridge")).ToHaveCountAsync(1);
        await Expect(Row("Out of the fridge").Locator(".cook-timeline__time")).ToHaveTextAsync("4:20 pm"); // 6:30 pm − 20 rest − 90 oven − 20 bench
        await Expect(Row("Into the oven at 200 °C")).ToContainTextAsync("1 h 30 min (30 min per kg × 3 kg)");
        await Expect(Row("Into the oven at 200 °C").Locator(".cook-timeline__time")).ToHaveTextAsync("4:40 pm");
        await Expect(Row("Out to rest")).ToContainTextAsync("Probe 60 °C in the centre");
        await Expect(Row("Carve and serve").Locator(".cook-timeline__time")).ToHaveTextAsync("6:30 pm");
        await Expect(page.Locator(".start-confirm")).ToContainTextAsync("3 kg · rare · probe 60 °C");

        // A 2 kg joint is quicker.
        await page.GotoAsync(page.Url.Replace("kg=3", "kg=2"));
        await Expect(Row("Into the oven at 200 °C").Locator(".cook-timeline__time")).ToHaveTextAsync("5:10 pm");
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
        await page.FillAsync("#mpk-1", "45");
        await page.FillAsync("#core-1", "60");
        await page.ClickAsync("button:has-text('Save guide')");

        var card = page.Locator(".match", new() { HasText = name });
        await Expect(card).ToContainTextAsync("170°C");
        await Expect(card).ToContainTextAsync("bench 30 min");
        await Expect(card.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(card.Locator("tbody tr")).ToContainTextAsync("Medium rare");


    }
}
