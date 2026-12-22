using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class RoastGuideJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_guide_comes_back_as_typed_with_each_error_beside_its_field(bool javaScript)
    {
        var page = await fixture.SignInAsync(javaScript ? "ashley-roast" : "ashley-roast-nojs", javaScript);
        var name = $"Pork shoulder {Tag()}";

        await page.GotoAsync(fixture.BaseUrl + "/roasts/new");
        await page.FillAsync("#name", name);
        await page.FillAsync("#oven", "");          // blank: the API refuses an oven of 0 °C
        await page.FillAsync("#bench", "30");
        await page.FillAsync("#rest", "20");
        await page.FillAsync("#initial", "25");
        await page.FillAsync("#initialNote", "240°C for the crackling");
        await page.FillAsync("#mpk-2", "55.5");     // Medium, but no core temperature: no complete doneness row
        await page.FillAsync("#notes", "Score the rind first.");
        await page.ClickAsync("button:has-text('Save guide')");

        // Still the form, holding every value typed.
        await Expect(page.Locator("#name")).ToHaveValueAsync(name);
        await Expect(page.Locator("#oven")).ToHaveValueAsync("");
        await Expect(page.Locator("#bench")).ToHaveValueAsync("30");
        await Expect(page.Locator("#rest")).ToHaveValueAsync("20");
        await Expect(page.Locator("#initial")).ToHaveValueAsync("25");
        await Expect(page.Locator("#initialNote")).ToHaveValueAsync("240°C for the crackling");
        await Expect(page.Locator("#mpk-2")).ToHaveValueAsync("55.5");
        await Expect(page.Locator("#core-2")).ToHaveValueAsync("");
        await Expect(page.Locator("#notes")).ToHaveValueAsync("Score the rind first.");

        // Each error beside its field.
        await Expect(page.Locator("#oven-error")).ToContainTextAsync("Oven temperature");
        await Expect(page.Locator("#oven")).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(page.Locator("#timings-error")).ToContainTextAsync("at least one doneness");

        // Fixed, it saves.
        await page.FillAsync("#oven", "220");
        await page.FillAsync("#core-2", "70");
        await page.ClickAsync("button:has-text('Save guide')");
        var card = page.Locator(".match", new() { HasText = name });
        await Expect(card).ToContainTextAsync("220°C");
        await Expect(card).ToContainTextAsync("bench 30 min");
        await Expect(card.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(card.Locator("tbody tr")).ToContainTextAsync("Medium");
    }

    [Fact]
    public async Task A_refused_edit_keeps_what_was_typed_not_what_was_stored()
    {
        var page = await fixture.SignInAsync("ashley-roast-edit", javaScript: false);
        var name = $"Lamb leg {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/roasts/new");
        await page.FillAsync("#name", name);
        await page.FillAsync("#mpk-1", "40");
        await page.FillAsync("#core-1", "60");
        await page.ClickAsync("button:has-text('Save guide')");
        await page.Locator(".match", new() { HasText = name }).GetByRole(AriaRole.Link, new() { Name = "Edit" }).ClickAsync();

        await page.FillAsync("#name", name + " (slow)");
        await page.FillAsync("#oven", "");
        await page.FillAsync("#mpk-1", "50");
        await page.ClickAsync("button:has-text('Save guide')");

        await Expect(page.Locator("#oven-error")).ToContainTextAsync("Oven temperature");
        await Expect(page.Locator("#name")).ToHaveValueAsync(name + " (slow)");
        await Expect(page.Locator("#mpk-1")).ToHaveValueAsync("50");
        await Expect(page.Locator("#core-1")).ToHaveValueAsync("60");
    }
}
