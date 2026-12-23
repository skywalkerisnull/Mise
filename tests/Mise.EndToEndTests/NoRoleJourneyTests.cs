using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Someone the provider signs in without a parent or child role: told so, on a page that is laid out properly, with a way out.</summary>
[Collection(E2eCollection.Name)]
public class NoRoleJourneyTests(E2eFixture fixture)
{
    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task Signing_in_without_a_role_says_so_and_can_sign_out(int width)
    {
        await using var context = await fixture.Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = 800 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await page.FillAsync("input[name=username]", "norole-visitor");
        await page.ClickAsync("input[type=submit]");

        await Expect(page.Locator("h1")).ToHaveTextAsync("You're not set up yet");
        // Another page would only come back here.
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Back to the plan" })).ToHaveCountAsync(0);

        // The wordmark sits above the message, not beside it.
        var header = (await page.Locator(".app > .m-header").BoundingBoxAsync())!;
        var main = (await page.Locator("#main").BoundingBoxAsync())!;
        Assert.True(header.Y < 5 && header.Y + header.Height <= main.Y + 1, $"header {header.Y}+{header.Height}, main {main.Y}");
        Assert.True(main.X < 5 && main.Width > width - 20, $"main {main.X} wide {main.Width}");

        await page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await page.WaitForURLAsync(url => !url.StartsWith(fixture.BaseUrl, StringComparison.Ordinal));
        Assert.DoesNotContain(await context.CookiesAsync([fixture.BaseUrl]), c => c.Name == "mise.auth");
    }
}
