using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>"Done with this?" on the Cook tab: a cook finished another way, or given up, ends without going through its
/// steps. With htmx and as a plain form post.</summary>
[Collection(E2eCollection.Name)]
public class CookEndJourneyTests(E2eFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cook_left_part_way_is_stopped_from_the_cook_tab(bool javaScript)
    {
        var title = "Half cooked " + Guid.NewGuid().ToString("N")[..6];
        using var api = await fixture.ApiClientAsync("parent");
        var made = await api.PostAsJsonAsync("v1/recipes", new { title, servings = 2, ingredients = new[] { new { quantity = 1, unit = "", name = "egg" } }, steps = new[] { "Crack.", "Fry." } }, Ct);
        var id = JsonDocument.Parse(await made.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("id").GetString();
        var started = await api.PostAsJsonAsync("v1/cook-sessions", new { recipeId = id, servings = 2 }, Ct);
        Assert.True(started.IsSuccessStatusCode, await started.Content.ReadAsStringAsync(Ct));

        var page = await fixture.SignInAsync("ashley", javaScript: javaScript);
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        var card = page.Locator(".cook-now", new() { HasTextString = title });
        await Expect(card).ToBeVisibleAsync();
        await card.Locator("summary", new() { HasTextString = "Done with this?" }).ClickAsync();
        await Expect(card.GetByRole(AriaRole.Button, new() { Name = "We ate it: mark it cooked" })).ToHaveCountAsync(0); // no planned meal
        await card.GetByRole(AriaRole.Button, new() { Name = "Stop cooking it" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/cook");
        await Expect(page.Locator(".cook-now", new() { HasTextString = title })).ToHaveCountAsync(0);
        await page.Context.CloseAsync();
    }
}
