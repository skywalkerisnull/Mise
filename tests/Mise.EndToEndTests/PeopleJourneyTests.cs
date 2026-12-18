using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>People: the list, the add/edit panel as a sheet (JS) and as a page (no JS), and sign-in linking.</summary>
[Collection(E2eCollection.Name)]
public class PeopleJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Panel(IPage page) => page.Locator("dialog[open].panel-dialog");

    /// <summary>A person's phone row (the list shown below 64rem).</summary>
    private static ILocator Row(IPage page, string name) =>
        page.Locator("#people section.list .row", new() { Has = page.Locator(".row__title", new() { HasTextRegex = new Regex($"^{Regex.Escape(name)}$") }) });

    private static ILocator Choice(ILocator panel, string text) =>
        panel.Locator(".segmented--radios label").Filter(new() { HasTextRegex = new Regex($"^{Regex.Escape(text)}$") });

    private static async Task FillAsync(ILocator panel, string name, string role, string portion, string allergies = "")
    {
        await panel.Locator("#p-name").FillAsync(name);
        await Choice(panel, role).ClickAsync();
        await Choice(panel, portion).ClickAsync();
        await panel.Locator("#p-allergies").FillAsync(allergies);
    }

    /// <summary>Adds a person through the no-JS page.</summary>
    private async Task AddAsync(string name, string role = "Child", string portion = "¾")
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people/new");
        await FillAsync(Panel(page), name, role, portion);
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_parent_adds_a_person_with_an_allergy_in_the_panel()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people");
        await Expect(page.Locator("h1")).ToHaveTextAsync("People");
        var name = "Ivo" + Tag();

        await page.GetByRole(AriaRole.Link, new() { Name = "Add person" }).ClickAsync();
        var panel = Panel(page);
        await Expect(panel.Locator("h2")).ToHaveTextAsync("Add person");
        Assert.Equal(fixture.BaseUrl + "/people", page.Url);
        await FillAsync(panel, name, "Child", "¾", "peanuts");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();

        await Expect(page.Locator("dialog.panel-dialog")).ToHaveCountAsync(0);
        var row = Row(page, name);
        await Expect(row.Locator(".row__sub")).ToHaveTextAsync("Child, ¾ portion");
        await Expect(row.Locator(".chip--danger")).ToHaveTextAsync("Allergic to peanuts");

        await row.ClickAsync();
        await Expect(panel.Locator("h2")).ToHaveTextAsync($"Edit {name}");
        await Expect(panel.Locator("#p-allergies")).ToHaveValueAsync("peanuts");
        await panel.Locator("#p-dislikes").FillAsync("mushrooms, olives");
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Save {name}" }).ClickAsync();
        await Expect(page.Locator("dialog.panel-dialog")).ToHaveCountAsync(0);
        await Expect(row.Locator(".chip:not(.chip--danger)")).ToHaveTextAsync(["Doesn't like mushrooms", "Doesn't like olives"]);
    }

    [Fact]
    public async Task Adding_a_person_works_without_javascript()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        var name = "Ivo" + Tag();
        await page.GotoAsync(fixture.BaseUrl + "/people");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add person" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people/new");
        var panel = Panel(page);
        await FillAsync(panel, name, "Parent", "1½", "sesame");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people");

        var row = Row(page, name);
        await Expect(row.Locator(".row__sub")).ToHaveTextAsync("Parent, 1½ portions");
        await Expect(row.Locator(".chip--danger")).ToHaveTextAsync("Allergic to sesame");

        await row.ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/edit", StringComparison.Ordinal));
        await panel.GetByRole(AriaRole.Button, new() { Name = $"Remove {name}" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people");
        await Expect(Row(page, name)).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bad_portion_or_duplicate_name_shows_the_message(bool javaScript)
    {
        var name = "Ivo" + Tag();
        await AddAsync(name);

        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people");
        await page.GetByRole(AriaRole.Link, new() { Name = "Add person" }).ClickAsync();
        var panel = Panel(page);
        await FillAsync(panel, name.ToLowerInvariant(), "Child", "½", "peanuts");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await Expect(Panel(page).Locator("#p-name-error")).ToHaveTextAsync($"Someone in the household is already called {name.ToLowerInvariant()}.");
        await Expect(Panel(page).Locator("#p-name")).ToHaveValueAsync(name.ToLowerInvariant());
        await Expect(Panel(page).Locator("#p-allergies")).ToHaveValueAsync("peanuts");
        await Expect(Panel(page).Locator("input[name=portion][value='0.5']")).ToBeCheckedAsync();

        // The radios only offer the four portions; the server is the gate being tested.
        var other = "Una" + Tag();
        await Panel(page).Locator("#p-name").FillAsync(other);
        await Panel(page).Locator("input[name=portion][value='0.5']").EvaluateAsync("e => e.value = '0.6'");
        await Panel(page).GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await Expect(Panel(page).Locator("#p-portion-error")).ToHaveTextAsync("Choose a portion: ½, ¾, 1 or 1½.");
        await Expect(Panel(page).Locator("#p-name")).ToHaveValueAsync(other);

        await page.GotoAsync(fixture.BaseUrl + "/people");
        await Expect(Row(page, other)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Signing_in_claims_the_person_with_that_first_name()
    {
        var name = "Zed" + Tag();
        await AddAsync(name, "Parent", "1");

        var zed = await fixture.SignInAsync($"{name} Smith", javaScript: false);
        await zed.Context.CloseAsync();

        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people");
        await Row(page, name).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/edit", StringComparison.Ordinal));
        var signIn = Panel(page).Locator(".person-sign-in");
        await Expect(signIn).ToContainTextAsync($"Signed in as {name} Smith");

        await signIn.GetByRole(AriaRole.Button, new() { Name = "Unlink sign-in" }).ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith("/edit", StringComparison.Ordinal));
        await Expect(Panel(page).Locator(".person-sign-in")).ToContainTextAsync("Not linked");
        await Expect(Panel(page).Locator(".person-sign-in")).Not.ToContainTextAsync("Signed in as");
    }

    [Fact]
    public async Task Children_see_people_but_cannot_edit()
    {
        var name = "Ivo" + Tag();
        await AddAsync(name);

        var page = await fixture.SignInAsync("kid-" + Tag(), width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people");
        await Expect(Row(page, name).Locator(".row__sub")).ToHaveTextAsync("Child, ¾ portion");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Add person" })).ToHaveCountAsync(0);
        await Expect(page.Locator("#people a[href^='/people/']")).ToHaveCountAsync(0);

        await page.GotoAsync(fixture.BaseUrl + "/people/new");
        await Expect(page.Locator("h1")).ToHaveTextAsync("You can't do that");
    }
}
