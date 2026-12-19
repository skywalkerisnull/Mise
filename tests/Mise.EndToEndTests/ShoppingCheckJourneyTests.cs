using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// "Check you have these" at the top of the shopping list: what the pantry list has and the usual staples, each answered
/// "Have it" or "Need to buy"; a staple we have can be remembered in the pantry. With htmx and as plain form posts.
/// </summary>
[Collection(E2eCollection.Name)]
public class ShoppingCheckJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static int weekOffset;

    // A far-future Wednesday of its own, so no other test's meals are on its list.
    private static string FreshWednesday() =>
        new DateOnly(2045, 1, 4).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    /// <summary>"passata {tag}" in the pantry; a stew using it, "salt {tag}" (a staple) and "beef {tag}", planned on its own week.</summary>
    private async Task<(string Passata, string Salt, string Beef, string Week)> PlanStewAsync(IPage page)
    {
        var tag = Tag();
        var (passata, salt, beef) = ($"passata {tag}", $"salt {tag}", $"beef {tag}");
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        await page.FillAsync("#pt-name", passata);
        await page.ClickAsync("form button:has-text('Add')");
        await Expect(page.Locator(".pantry-item", new() { HasText = passata })).ToHaveCountAsync(1);

        var title = $"Stew {tag}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        // 10 g a serve: it stays in grams whatever household the other tests have made.
        await page.FillAsync("#ingredients", $"40 g {passata}\n1 tsp {salt}\n500 g {beef}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var date = FreshWednesday();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, date, "recipe", title);
        return (passata, salt, beef, PlanUi.WeekOf(date));
    }

    private static ILocator Check(IPage page) => page.Locator("#shopping-check");

    private static ILocator CheckRow(IPage page, string name) => Check(page).Locator(".shopping-check__item", new() { HasText = name });

    private static ILocator ToBuy(IPage page, string name) => page.Locator(".shopping-items:not(.have) .shopping-item", new() { HasText = name });

    private static ILocator Have(IPage page, string name) => page.Locator(".shopping-items.have .shopping-item", new() { HasText = name });

    [Fact]
    public async Task On_a_phone_we_answer_each_check_in_place_and_it_folds_away()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var (passata, salt, beef, week) = await PlanStewAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        var url = page.Url;

        await Expect(Check(page).Locator("h2")).ToHaveTextAsync("Check you have these");
        await Expect(Check(page).Locator(".shopping-check__count")).ToHaveTextAsync("2 to check");
        await Expect(CheckRow(page, passata).Locator(".shopping-check__where")).ToHaveTextAsync("Pantry");
        await Expect(CheckRow(page, salt).Locator(".shopping-check__where")).ToHaveTextAsync("Usually in the pantry");
        var buying = await page.Locator(".shopping-meal__buying strong").InnerTextAsync(); // "Buying for 4 serves"
        var serves = int.Parse(new string([.. buying.Where(char.IsDigit)]));
        await Expect(CheckRow(page, passata).Locator(".item-amount")).ToHaveTextAsync($"{serves * 10} g");
        await Expect(ToBuy(page, beef)).ToHaveCountAsync(1);
        await Expect(page.Locator(".shopping-item", new() { HasText = salt })).ToHaveCountAsync(0); // asked about, not listed yet

        // The answers fit a phone: two 44px buttons side by side, nothing wider than the screen.
        var have = CheckRow(page, salt).GetByRole(AriaRole.Button, new() { Name = $"Have it: {salt}" });
        var box = await have.BoundingBoxAsync();
        Assert.True(box is { Height: >= 44 } && box.X + box.Width <= 390, $"{box?.X}+{box?.Width}, {box?.Height}");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= 390"));

        // "Have it" on the salt: answered in place, and offered to the pantry list.
        await have.ClickAsync();
        await Expect(have).ToHaveAttributeAsync("aria-pressed", "true");
        Assert.Equal(url, page.Url);
        await Expect(Check(page).Locator(".shopping-check__count")).ToHaveTextAsync("1 to check");
        await Expect(Have(page, salt)).ToHaveCountAsync(1);
        await CheckRow(page, salt).GetByRole(AriaRole.Button, new() { Name = "Remember it's in the pantry" }).ClickAsync();
        await Expect(CheckRow(page, salt).Locator(".shopping-check__where")).ToHaveTextAsync("Pantry");
        await Expect(CheckRow(page, salt).GetByRole(AriaRole.Button, new() { Name = "Remember it's in the pantry" })).ToHaveCountAsync(0);

        // "Need to buy" on the passata: it goes on the list to buy, and with everything answered the check folds away.
        await CheckRow(page, passata).GetByRole(AriaRole.Button, new() { Name = $"Need to buy: {passata}" }).ClickAsync();
        await Expect(ToBuy(page, passata)).ToHaveCountAsync(1);
        await Expect(Check(page).Locator("summary")).ToContainTextAsync("All checked ✓");
        await Expect(CheckRow(page, passata)).ToBeHiddenAsync();
        await Check(page).Locator("summary").ClickAsync(); // Edit
        await Expect(CheckRow(page, passata).GetByRole(AriaRole.Button, new() { Name = $"Need to buy: {passata}" })).ToHaveAttributeAsync("aria-pressed", "true");

        // Kept on reload: the answers are stored for the week.
        await page.ReloadAsync();
        await Expect(Check(page).Locator("summary")).ToContainTextAsync("All checked ✓");
        await Expect(ToBuy(page, passata)).ToHaveCountAsync(1);
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        await Expect(page.Locator(".pantry-item", new() { HasText = salt })).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task One_tap_answers_for_everything(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);
        var (passata, salt, _, week) = await PlanStewAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "check-390.png"), FullPage = true });

        await Check(page).GetByRole(AriaRole.Button, new() { Name = "Have them all" }).ClickAsync();
        await Expect(Check(page).Locator("summary")).ToContainTextAsync("All checked ✓");
        await Expect(Have(page, passata)).ToHaveCountAsync(1);
        await Expect(Have(page, salt)).ToHaveCountAsync(1);

        // A change of mind, from Edit.
        await Check(page).Locator("summary").ClickAsync();
        await Check(page).GetByRole(AriaRole.Button, new() { Name = "Need to buy all" }).ClickAsync();
        await Expect(ToBuy(page, passata)).ToHaveCountAsync(1);
        await Expect(ToBuy(page, salt)).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Without_javascript_the_answers_post_and_come_back_to_the_list()
    {
        var page = await fixture.SignInAsync("ashley-nojs", javaScript: false, width: 390, height: 844);
        var (passata, salt, _, week) = await PlanStewAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");

        await CheckRow(page, salt).GetByRole(AriaRole.Button, new() { Name = $"Have it: {salt}" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(Check(page).Locator(".shopping-check__count")).ToHaveTextAsync("1 to check");
        await CheckRow(page, salt).GetByRole(AriaRole.Button, new() { Name = "Remember it's in the pantry" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(CheckRow(page, salt).Locator(".shopping-check__where")).ToHaveTextAsync("Pantry");

        await CheckRow(page, passata).GetByRole(AriaRole.Button, new() { Name = $"Need to buy: {passata}" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(ToBuy(page, passata)).ToHaveCountAsync(1);
        await Expect(Check(page).Locator("summary")).ToContainTextAsync("All checked ✓");
        // Edit opens without JS (a details), and an answer can be changed.
        await Check(page).Locator("summary").ClickAsync();
        await CheckRow(page, passata).GetByRole(AriaRole.Button, new() { Name = $"Have it: {passata}" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(Have(page, passata)).ToHaveCountAsync(1);
    }
}
