using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class PantryFreezerJourneyTests(E2eFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Frozen_peas_go_in_the_freezer_section_of_the_pantry(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript);
        var peas = $"Frozen peas {Guid.NewGuid().ToString("N")[..6]}";

        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        await page.FillAsync("#pt-name", peas);
        await page.Locator("#pt-where").SelectOptionAsync(new Microsoft.Playwright.SelectOptionValue { Label = "Freezer" });
        await page.ClickAsync("form button:has-text('Add')");

        var section = page.Locator("#pantry-list section", new() { Has = page.Locator("h2.section-title", new() { HasTextString = "Freezer" }) });
        var row = section.Locator(".pantry-item", new() { HasText = peas });
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row.Locator("[role=switch]")).ToHaveCountAsync(0);

        // Tidy up: we've run out.
        await row.Locator($"button[aria-label=\"We've run out of {peas}\"]").ClickAsync();
        await Expect(page.Locator(".pantry-item", new() { HasText = peas })).ToHaveCountAsync(0);
    }
}
