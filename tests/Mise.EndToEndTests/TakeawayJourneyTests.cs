using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Takeaway places: the list, and the add/edit panel as a sheet (JS) and as a page (no JS).</summary>
[Collection(E2eCollection.Name)]
public class TakeawayJourneyTests(E2eFixture fixture)
{
    private static string Unique(string name) => $"{name} {Guid.NewGuid().ToString("N")[..6]}";

    private static ILocator Place(IPage page, string name) =>
        page.Locator("#places li.takeaway-place", new() { Has = page.Locator(".row__title", new() { HasTextString = name }) });

    [Fact]
    public async Task A_parent_adds_edits_and_deletes_a_place_in_the_sheet()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/takeaway");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Takeaway places");
        var name = Unique("Rosso's Pizza");

        await page.GetByRole(AriaRole.Link, new() { Name = "Add place" }).ClickAsync();
        var panel = page.Locator("dialog[open].panel-dialog");
        await Expect(panel).ToBeVisibleAsync();
        await Expect(panel.Locator("h2")).ToHaveTextAsync("Add place");
        Assert.Equal(fixture.BaseUrl + "/takeaway", page.Url);
        await panel.Locator("#t-name").FillAsync(name);
        await panel.Locator("#t-note").FillAsync("Two large, one garlic bread");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();

        await Expect(page.Locator("dialog.panel-dialog")).ToHaveCountAsync(0);
        var row = Place(page, name);
        await Expect(row.Locator(".row__sub")).ToHaveTextAsync("Not ordered yet, no menu link");
        await Expect(row).ToContainTextAsync("Usual order: Two large, one garlic bread");

        await row.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();
        await Expect(panel.Locator("h2")).ToHaveTextAsync("Edit place");
        await panel.Locator("#t-menu").FillAsync("https://www.rossospizza.com.au/menu");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();
        await Expect(page.Locator("dialog.panel-dialog")).ToHaveCountAsync(0);
        var menu = row.GetByRole(AriaRole.Link, new() { Name = $"Open {name} menu" });
        await Expect(menu).ToHaveAttributeAsync("href", "https://www.rossospizza.com.au/menu");
        await Expect(menu).ToHaveAttributeAsync("rel", "noopener noreferrer");
        await Expect(row.Locator(".row__sub")).ToHaveTextAsync("Not ordered yet");

        await row.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Delete {name}" }).ClickAsync();
        await Expect(page.Locator("dialog.panel-dialog")).ToHaveCountAsync(0);
        await Expect(Place(page, name)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Places_can_be_managed_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var name = Unique("Thai Orchid");

        await page.GotoAsync(fixture.BaseUrl + "/takeaway");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add place" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/takeaway/new");
        var panel = page.Locator("dialog[open].panel-dialog");
        await Expect(panel).ToBeVisibleAsync();
        await panel.Locator("#t-name").FillAsync(name);
        await panel.Locator("#t-menu").FillAsync("https://www.thaiorchid.com.au/menu");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/takeaway");
        var row = Place(page, name);
        await Expect(row.Locator(".row__sub")).ToHaveTextAsync("Not ordered yet");

        await row.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/edit", StringComparison.Ordinal));
        await Expect(panel.Locator("#t-name")).ToHaveValueAsync(name);
        await panel.Locator("#t-note").FillAsync("Green curry");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/takeaway");
        await Expect(row).ToContainTextAsync("Usual order: Green curry");

        await row.GetByRole(AriaRole.Link, new() { Name = name, Exact = true }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/edit", StringComparison.Ordinal));
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Delete {name}" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/takeaway");
        await Expect(Place(page, name)).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bad_menu_link_is_explained(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        var name = Unique("Dodgy");
        await page.GotoAsync(fixture.BaseUrl + "/takeaway");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add place" }).ClickAsync();
        var panel = page.Locator("dialog[open].panel-dialog");
        await panel.Locator("#t-name").FillAsync(name);
        // type=url would stop the browser submitting; the server is the gate being tested.
        await panel.Locator("#t-menu").EvaluateAsync("e => e.type = 'text'");
        await panel.Locator("#t-menu").FillAsync("javascript:alert(1)");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save place" }).ClickAsync();

        await Expect(page.Locator("dialog[open].panel-dialog #t-menu-error")).ToHaveTextAsync("Give a web link starting https:// or http://.");
        await Expect(page.Locator("dialog[open].panel-dialog #t-name")).ToHaveValueAsync(name);
        await page.GotoAsync(fixture.BaseUrl + "/takeaway");
        await Expect(Place(page, name)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Children_see_places_but_no_controls()
    {
        var parent = await fixture.SignInAsync("ashley", javaScript: false);
        var name = Unique("Fish and chips");
        await parent.GotoAsync(fixture.BaseUrl + "/takeaway/new");
        await parent.FillAsync("#t-name", name);
        await parent.ClickAsync("button:has-text('Save place')");
        await parent.WaitForURLAsync(fixture.BaseUrl + "/takeaway");

        var page = await fixture.SignInAsync("child-ella", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/takeaway");
        await Expect(Place(page, name)).ToHaveCountAsync(1);
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Add place" })).ToHaveCountAsync(0);
        await Expect(page.Locator("#places .row__title a")).ToHaveCountAsync(0);

        await page.GotoAsync(fixture.BaseUrl + "/takeaway/new");
        await Expect(page.Locator("h1")).ToHaveTextAsync("You can't do that");
    }
}
