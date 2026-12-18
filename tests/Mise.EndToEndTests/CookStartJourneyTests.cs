using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Starting a cook session (m-start-cooking, d-start-cooking, m-cook): from the start sheet with htmx, through
/// "Ready to start" without JavaScript, from tonight's dinner on the Cook tab, and joining one from "Cooking now".</summary>
[Collection(E2eCollection.Name)]
public class CookStartJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Sheet(IPage page) => page.Locator("dialog#start-panel[open]");

    private static string RecipeId(IPage page) => new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];

    private static Task HtmxIdleAsync(IPage page) =>
        page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')");

    /// <summary>"Cook bolognese {tag}", serves 4, with two steps. Returns its id and title.</summary>
    private async Task<(string Id, string Title)> CreateRecipeAsync()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Cook bolognese {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "500 g beef mince\n400 g spaghetti");
        await StepsUi.FillAsync(page, "Brown the mince.", "Cook the spaghetti.");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync(title);
        var id = RecipeId(page);
        await page.Context.CloseAsync();
        return (id, title);
    }

    /// <summary>A parent "Helper {tag}" in the household. Returns the name.</summary>
    private async Task<string> CreatePersonAsync()
    {
        var name = $"Helper {Tag()}";
        var admin = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await admin.GotoAsync(fixture.BaseUrl + "/people/new");
        var panel = admin.Locator("dialog[open].panel-dialog");
        await panel.Locator("#p-name").FillAsync(name);
        await panel.Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Parent$") }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await admin.WaitForURLAsync(fixture.BaseUrl + "/people");
        await admin.Context.CloseAsync();
        return name;
    }

    /// <summary>Starts a session on the recipe as <paramref name="page"/>'s person, without JavaScript. Returns its address.</summary>
    private async Task<string> StartWithoutJavaScriptAsync(IPage page, string id)
    {
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now&start=1");
        var confirm = page.Locator(".start-confirm");
        await Expect(confirm.Locator("h2")).ToHaveTextAsync("Ready to start");
        await confirm.GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        return new Uri(page.Url).AbsolutePath;
    }

    private static ILocator CookingNow(IPage page, string title) => page.Locator(".cook-now", new() { HasTextString = title });

    [Fact]
    public async Task Starting_from_the_sheet_opens_the_session()
    {
        var (id, title) = await CreateRecipeAsync();
        var helper = await CreatePersonAsync();
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");
        await page.Locator("aside.recipe__aside a", new() { HasTextString = "Start cooking" }).ClickAsync();
        await Expect(Sheet(page)).ToBeVisibleAsync();
        await HtmxIdleAsync(page);

        // You are cooking already; tick a second cook.
        await Expect(Sheet(page).Locator("input[name=cook]:checked")).ToHaveCountAsync(1);
        var helperBox = Sheet(page).Locator("label.person-check:has(input[name=cook])", new() { HasTextString = helper });
        await helperBox.ClickAsync();
        await Expect(helperBox.Locator("input")).ToBeCheckedAsync();
        await HtmxIdleAsync(page);

        await Sheet(page).Locator("button[name=start][value='1']").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync(title);

        // On the Cook tab it is live with both cooks, and you are already in it.
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        var card = CookingNow(page, title);
        await Expect(card.Locator(".live")).ToContainTextAsync("Live · 2 cooking");
        await Expect(card.Locator(".live")).ToHaveAttributeAsync("aria-label", new Regex(Regex.Escape(helper)));
        await Expect(card.GetByRole(AriaRole.Link, new() { Name = "Back to it" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Starting_without_javascript_confirms_first()
    {
        var (id, title) = await CreateRecipeAsync();
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep");
        await Sheet(page).Locator("#extra").FillAsync("2");
        await Sheet(page).Locator("button[name=start][value='1']").ClickAsync();

        var confirm = page.Locator(".start-confirm");
        await Expect(confirm.Locator("h2")).ToHaveTextAsync("Ready to start");
        await Expect(confirm).ToContainTextAsync("+ 2 to freeze");
        await Expect(confirm.GetByRole(AriaRole.Link, new() { Name = "Change" })).ToHaveAttributeAsync("href", new Regex("extra=2"));
        await confirm.GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync(title);
    }

    [Fact]
    public async Task Tonights_dinner_starts_from_the_cook_tab_with_its_servings()
    {
        var (id, title) = await CreateRecipeAsync();
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        var today = PlanUi.Today();
        var week = PlanUi.WeekOf(today);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/add?date={today}&slot=3&kind=recipe&q={Uri.EscapeDataString(title)}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = title }).First.ClickAsync();
        await panel.Locator("#add-servings").FillAsync("5");
        await panel.Locator("#add-extra").FillAsync("4");
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");

        try
        {
            await page.GotoAsync(fixture.BaseUrl + "/cook");
            var start = page.Locator($".tonight a[href^='/recipes/{id}/prep?entry=']");
            await Expect(start).ToHaveTextAsync("Start cooking");
            await start.ClickAsync();

            await Expect(Sheet(page).Locator("#servings")).ToHaveAttributeAsync("placeholder", "5");
            await Expect(Sheet(page).Locator("#extra")).ToHaveValueAsync("4");
            await Expect(Sheet(page).Locator("#prep-preview")).ToContainTextAsync("(5 + 4 to freeze)");
        }
        finally
        {
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, today, title);
        }
    }

    [Fact]
    public async Task A_meal_someone_is_cooking_offers_to_join_them()
    {
        var (id, title) = await CreateRecipeAsync();
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        var today = PlanUi.Today();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, today, "recipe", title);
        try
        {
            // Ashley starts tonight's dinner from the Cook tab, without JavaScript.
            await page.GotoAsync(fixture.BaseUrl + "/cook");
            var href = await page.Locator($".tonight a[href^='/recipes/{id}/prep?entry=']").GetAttributeAsync("href");
            await page.GotoAsync(fixture.BaseUrl + href + "&when=now&start=1");
            await page.Locator(".start-confirm").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
            await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
            var session = new Uri(page.Url).AbsolutePath;

            // Someone else opening the same meal's sheet is offered to join instead of starting a second session.
            var other = await fixture.SignInAsync("dana-join");
            await other.GotoAsync(fixture.BaseUrl + "/cook");
            await Expect(other.Locator(".tonight form[action$='/join'] button")).ToHaveTextAsync(new Regex("^Join ", RegexOptions.IgnoreCase));
            await other.GotoAsync(fixture.BaseUrl + href);
            await Expect(Sheet(other).Locator(".start-sheet__actions .alert")).ToContainTextAsync("is already cooking this.");
            await Expect(Sheet(other).Locator("button[name=start]")).ToHaveCountAsync(0);
            await HtmxIdleAsync(other);
            await Sheet(other).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Join ", RegexOptions.IgnoreCase) }).ClickAsync();
            await other.WaitForURLAsync(u => new Uri(u).AbsolutePath == session);
            await Expect(other.Locator("h1:visible")).ToHaveTextAsync(title);
        }
        finally
        {
            await PlanUi.RemoveAsync(page, fixture.BaseUrl, today, title);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_person_joins_from_cooking_now(bool javaScript)
    {
        var (id, title) = await CreateRecipeAsync();
        var starter = await fixture.SignInAsync("ashley", javaScript: false);
        var session = await StartWithoutJavaScriptAsync(starter, id);

        var other = await fixture.SignInAsync(javaScript ? "bailey-join" : "casey-join", javaScript: javaScript);
        await other.GotoAsync(fixture.BaseUrl + "/cook");
        var card = CookingNow(other, title);
        await Expect(card).ToContainTextAsync("Started by");
        await Expect(card).ToContainTextAsync("Step 1 of 2");
        var join = card.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Join ", RegexOptions.IgnoreCase) });
        await Expect(join).ToHaveTextAsync(new Regex("ashley", RegexOptions.IgnoreCase));
        await join.ClickAsync();

        await other.WaitForURLAsync(u => new Uri(u).AbsolutePath == session);
        await Expect(other.Locator("h1:visible")).ToHaveTextAsync(title);
        await other.GotoAsync(fixture.BaseUrl + "/cook");
        await Expect(CookingNow(other, title).Locator(".live")).ToContainTextAsync("Live · 2 cooking");
        await Expect(CookingNow(other, title).GetByRole(AriaRole.Link, new() { Name = "Back to it" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task The_old_cook_address_finds_what_can_we_make()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        await page.GotoAsync(fixture.BaseUrl + "/cook?with=eggs&go=1");

        Assert.Equal("/what-can-we-make", new Uri(page.Url).AbsolutePath);
        Assert.Contains("with=eggs", new Uri(page.Url).Query);
        await Expect(page.Locator("h1")).ToHaveTextAsync("What can we make?");
        await Expect(page.Locator("h2", new() { HasTextString = "Using eggs" })).ToBeVisibleAsync();
    }
}
