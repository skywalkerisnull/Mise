using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// A frozen ragu that still needs spaghetti cooking: link the finishing recipe on the freezer page, plan the batch, see
/// "Still needs" on the plan and the spaghetti on the shopping list, and start cooking it from the day sheet.
/// </summary>
[Collection(E2eCollection.Name)]
public class FreezerFinishJourneyTests(E2eFixture fixture)
{
    private static int weekOffset;

    // A Tuesday in its own far-future week, clear of the other journeys' weeks.
    private static string FreshTuesday() =>
        new DateOnly(2087, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset) + 3).ToString("yyyy-MM-dd");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_that_still_needs_a_recipe_is_bought_for_and_cooked_from_the_plan(bool javaScript)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var finish = $"Cook spaghetti {tag}";
        var pasta = $"spaghetti{tag}";
        var ragu = $"Ragu {tag}";
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript);

        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", finish);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"400 g {pasta}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(finish);

        // The freezer page: what's frozen, and the recipe that finishes it.
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await page.FillAsync("#fz-name", ragu);
        await page.FillAsync("#fz-part", "Just the ragu, no pasta");
        await page.Locator("#fz-finish summary").ClickAsync();
        await page.Locator("#fz-finish .search-select__option", new() { HasText = finish }).ClickAsync();
        if (!javaScript) await page.Locator("#fz-finish summary").ClickAsync(); // closes the list over the fields below
        await page.FillAsync("#fz-containers", "1");
        await page.FillAsync("#fz-portions", "6");
        await page.ClickAsync("button:has-text('Add to freezer')");
        var row = page.Locator(".freezer-item", new() { HasText = ragu });
        await Expect(row.Locator(".still-needs")).ToHaveTextAsync($"Still needs: {finish}");

        // Planned for 4: the plan says what it still needs, and the shopping list buys it for 4.
        var date = FreshTuesday();
        var week = PlanUi.WeekOf(date);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, date, "freezer", ragu, servings: "4");
        await Expect(PlanUi.Tile(page, date).Locator(".still-needs")).ToHaveTextAsync($"Still needs: {finish}");

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        await Expect(page.Locator(".shopping-item", new() { HasText = pasta })).ToContainTextAsync("400 g");
        await Expect(page.Locator(".shopping-meal", new() { HasText = ragu })).ToContainTextAsync($"Still needs: {finish}");

        // The day sheet links the recipe and starts cooking it, with the ragu from the freezer.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        var entry = PlanUi.DayPanel(page).Locator(".entry", new() { HasText = ragu });
        await Expect(entry.Locator(".still-needs a")).ToHaveTextAsync(finish);
        await entry.GetByRole(AriaRole.Link, new() { Name = "Start cooking" }).ClickAsync();
        var sheet = page.Locator("dialog#start-panel[open]");
        await Expect(sheet.Locator(".start-sheet__freezer")).ToHaveTextAsync($"With the {ragu} (Just the ragu, no pasta) from the freezer");
        await Expect(sheet.Locator("#servings")).ToHaveAttributeAsync("placeholder", "4");

        await sheet.Locator("button[name=start][value='1']").ClickAsync();
        if (!javaScript)
        {
            await Expect(page.Locator(".start-confirm h2")).ToHaveTextAsync("Ready to start");
            await page.Locator(".start-confirm button", new() { HasTextString = "Start cooking" }).ClickAsync();
        }

        await page.WaitForURLAsync(u => u.Contains("/cook/sessions/"));
        await Expect(page.Locator(".cook-freezer")).ToContainTextAsync($"With the {ragu} (Just the ragu, no pasta) from the freezer");

        // Edit, then "Change what it still needs": nothing more takes it off.
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        row = page.Locator(".freezer-item", new() { HasText = ragu });
        await row.Locator("summary").ClickAsync();
        await row.GetByRole(AriaRole.Link, new() { Name = "Change what it still needs" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.EndsWith("/finish", StringComparison.Ordinal));
        await Expect(page.Locator("#fz-finish summary")).ToHaveTextAsync(finish);
        await page.Locator("#fz-finish summary").ClickAsync();
        await page.Locator("#fz-finish .search-select__option", new() { HasText = "Nothing more" }).ClickAsync();
        if (!javaScript) await page.Locator("#fz-finish summary").ClickAsync(); // closes the list over the button
        await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/freezer");
        await Expect(page.Locator(".freezer-item", new() { HasText = ragu }).Locator(".still-needs")).ToHaveCountAsync(0);
        await page.Context.CloseAsync();
    }
}
