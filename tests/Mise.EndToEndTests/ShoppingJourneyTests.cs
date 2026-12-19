using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// "This week's meals" on the shopping page: who each meal feeds (changed through who's eating), extra for the freezer as the
/// row's stepper, "Adjust serves…" for typed servings, and what it all buys for.
/// </summary>
[Collection(E2eCollection.Name)]
public class ShoppingJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static int weekOffset;

    // A far-future Wednesday of its own, so no other test's meals are on its list.
    private static string FreshWednesday() =>
        new DateOnly(2042, 1, 8).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private async Task<(string Title, string Mince, string Date)> PlanBologneseAsync(IPage page)
    {
        var tag = Tag();
        var title = $"Bolognese {tag}";
        var mince = $"mince{tag}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        // 40 g for 4, 10 g a serve: whatever the household, it stays in grams (a kilo or more would read "1.2 kg").
        await page.FillAsync("#ingredients", $"40 g {mince}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var date = FreshWednesday();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, date, "recipe", title);
        return (title, mince, date);
    }

    private static ILocator MealRow(IPage page, string title) => page.Locator(".shopping-meal", new() { HasText = title });

    /// <summary>Opens the dish's "Change serves or freezer".</summary>
    private static Task ChangeAsync(IPage page, string title) => MealRow(page, title).Locator("details.shopping-meal__more > summary").ClickAsync();

    private static ILocator ItemRow(IPage page, string mince) => page.Locator(".shopping-item", new() { HasText = mince });

    /// <summary>"Buying for 6 serves" → 6.</summary>
    private static async Task<int> BuyingForAsync(ILocator row)
    {
        var text = await row.Locator(".shopping-meal__buying strong").InnerTextAsync();
        return int.Parse(Regex.Match(text, @"\d+").Value);
    }

    [Fact]
    public async Task A_parent_adds_extra_for_the_freezer_and_the_list_updates_in_place()
    {
        var page = await fixture.SignInAsync("ashley");
        var (title, mince, date) = await PlanBologneseAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");

        var row = MealRow(page, title);
        await Expect(row.Locator(".shopping-meal__feeds")).ToContainTextAsync("Feeds ");
        await Expect(row.Locator(".stepper")).ToBeHiddenAsync();
        await ChangeAsync(page, title);
        await Expect(row.Locator("[data-freezer-value]")).ToHaveTextAsync("None");
        var feeds = await BuyingForAsync(row);
        await Expect(ItemRow(page, mince)).ToContainTextAsync($"{feeds * 10} g");

        await row.GetByRole(AriaRole.Button, new() { Name = $"One more portion to freeze of {title}" }).ClickAsync();
        await Expect(MealRow(page, title).Locator("[data-freezer-value]")).ToHaveTextAsync("+1 portion");
        await MealRow(page, title).GetByRole(AriaRole.Button, new() { Name = $"One more portion to freeze of {title}" }).ClickAsync();

        await Expect(MealRow(page, title).Locator("[data-freezer-value]")).ToHaveTextAsync("+2 portions");
        await Expect(MealRow(page, title).Locator(".shopping-meal__buying strong")).ToHaveTextAsync($"Buying for {feeds + 2} serves");
        await Expect(ItemRow(page, mince)).ToContainTextAsync($"{(feeds + 2) * 10} g");
        Assert.EndsWith($"/shopping/{PlanUi.WeekOf(date)}", page.Url); // swapped in place, no navigation
        await Expect(MealRow(page, title).Locator("[data-servings-changed]")).ToHaveCountAsync(0); // servings untouched
    }

    [Fact]
    public async Task Adjust_serves_types_servings_and_reset_goes_back_to_whos_eating()
    {
        var page = await fixture.SignInAsync("ashley");
        var (title, mince, date) = await PlanBologneseAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");
        var feeds = await BuyingForAsync(MealRow(page, title));

        // Typing what who's eating works out to changes nothing: it keeps following who's eating.
        await ChangeAsync(page, title);
        await MealRow(page, title).GetByLabel("Cook for").FillAsync(feeds.ToString());
        await MealRow(page, title).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Set ") }).ClickAsync();
        await Expect(MealRow(page, title).GetByLabel("Cook for")).ToHaveValueAsync(""); // the list swapped in, still open
        await Expect(MealRow(page, title).Locator("details.shopping-meal__more[open]")).ToHaveCountAsync(1);
        await Expect(MealRow(page, title).Locator("[data-servings-changed]")).ToHaveCountAsync(0);

        await MealRow(page, title).GetByLabel("Cook for").FillAsync((feeds + 2).ToString());
        await MealRow(page, title).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Set ") }).ClickAsync();

        var changed = MealRow(page, title).Locator("[data-servings-changed]");
        await Expect(changed).ToContainTextAsync($"Cooking {feeds + 2} serves (you changed this)");
        await Expect(ItemRow(page, mince)).ToContainTextAsync($"{(feeds + 2) * 10} g");
        await Expect(MealRow(page, title).Locator(".shopping-meal__adjust-form")).ToHaveCountAsync(0);

        await changed.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Reset ") }).ClickAsync();
        await Expect(MealRow(page, title).Locator("[data-servings-changed]")).ToHaveCountAsync(0);
        await Expect(ItemRow(page, mince)).ToContainTextAsync($"{feeds * 10} g");
    }

    [Fact]
    public async Task Without_javascript_the_freezer_stepper_posts_and_comes_back_to_the_list()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        var (title, mince, date) = await PlanBologneseAsync(page);
        var week = PlanUi.WeekOf(date);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        var feeds = await BuyingForAsync(MealRow(page, title));

        await ChangeAsync(page, title);
        await MealRow(page, title).GetByRole(AriaRole.Button, new() { Name = $"One more portion to freeze of {title}" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(MealRow(page, title).Locator("[data-freezer-value]")).ToHaveTextAsync("+1 portion");
        await Expect(ItemRow(page, mince)).ToContainTextAsync($"{(feeds + 1) * 10} g");
    }

    [Fact]
    public async Task On_a_phone_the_freezer_stepper_has_its_own_line_under_a_full_width_title()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var (title, _, date) = await PlanBologneseAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");

        var meals = await page.Locator(".shopping-meals").BoundingBoxAsync();
        var items = await page.Locator(".shopping-main").BoundingBoxAsync();
        Assert.True(meals!.Y < items!.Y, "This week's meals sit above the list on a phone");
        var row = MealRow(page, title);
        await ChangeAsync(page, title);
        var body = await row.Locator(".row__body").BoundingBoxAsync();
        var freezer = await row.Locator(".shopping-meal__freezer").BoundingBoxAsync();
        Assert.True(freezer!.Y >= body!.Y + body.Height - 1, $"The stepper ({freezer.Y}) is under the title and meta (ending {body.Y + body.Height})");
        Assert.True(body.Width > 280, $"The title gets the row's width ({body.Width})");
        foreach (var button in await row.Locator(".stepper button").AllAsync())
        {
            var box = await button.BoundingBoxAsync();
            Assert.True(box!.Width >= 44 && box.Height >= 44, $"Stepper button is {box.Width}×{box.Height}");
        }
    }

    [Fact]
    public async Task A_dish_cooked_twice_is_one_row_with_both_days()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var (title, mince, date) = await PlanBologneseAsync(page);
        var friday = DateOnly.Parse(date).AddDays(2).ToString("yyyy-MM-dd");
        await PlanUi.PlanAsync(page, fixture.BaseUrl, friday, "recipe", title);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}?view=meal");

        var row = MealRow(page, title);
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row.Locator(".shopping-meal__badges .chip")).ToHaveTextAsync([new Regex(@"^Wed \d+$"), new Regex(@"^Fri \d+$")]);
        await Expect(row.Locator(".shopping-meal__day").First).ToBeHiddenAsync();
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } closed)
            await page.ScreenshotAsync(new() { Path = Path.Combine(closed, "shopping-closed-390.png"), FullPage = true });
        await Expect(page.Locator(".shopping-group", new() { HasText = title })).ToHaveCountAsync(1);
        var total = await BuyingForAsync(row);

        // Friday alone gets extra for the freezer; the total follows and the dish stays open.
        await ChangeAsync(page, title);
        await Expect(row.Locator(".shopping-meal__day")).ToHaveCountAsync(2);
        await row.Locator(".shopping-meal__day").Nth(1).GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^One more portion") }).ClickAsync();
        await Expect(row.Locator("[data-freezer-value]").Nth(1)).ToHaveTextAsync("+1 portion");
        await Expect(row.Locator("[data-freezer-value]").First).ToHaveTextAsync("None");
        await Expect(row.Locator(".shopping-meal__buying")).ToContainTextAsync($"Buying for {total + 1} serves, 1 for the freezer");
        await Expect(ItemRow(page, mince)).ToContainTextAsync($"{(total + 1) * 10} g");
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "shopping-390.png"), FullPage = true });
    }

    [Fact]
    public async Task Feeds_opens_whos_eating_and_saving_comes_back_to_the_list()
    {
        await AddPersonAsync($"Wren {Tag()}");
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var (title, _, date) = await PlanBologneseAsync(page);
        var week = PlanUi.WeekOf(date);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");

        await ChangeAsync(page, title);
        await MealRow(page, title).Locator(".shopping-meal__feeds a").ClickAsync();
        var panel = PlanUi.Panel(page);
        await Expect(panel).ToContainTextAsync($"Who's eating {title}?");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        await Expect(PlanUi.Panel(page)).ToHaveCountAsync(0);
        await Expect(MealRow(page, title)).ToHaveCountAsync(1);
        Assert.Equal($"/shopping/{week}", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task A_child_sees_who_a_meal_feeds_without_steppers()
    {
        var parent = await fixture.SignInAsync("ashley");
        var (title, _, date) = await PlanBologneseAsync(parent);
        var child = await fixture.SignInAsync("child-ella");
        await child.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");

        await Expect(MealRow(child, title).Locator(".shopping-meal__feeds")).ToContainTextAsync("Feeds ");
        await Expect(MealRow(child, title).Locator(".shopping-meal__feeds a")).ToHaveCountAsync(0);
        await Expect(MealRow(child, title).Locator(".stepper")).ToHaveCountAsync(0);
        await Expect(MealRow(child, title).Locator("form")).ToHaveCountAsync(0);
        await Expect(MealRow(child, title).Locator("summary")).ToContainTextAsync("Details");
    }

    [Fact]
    public async Task A_parent_plans_a_bulk_cook_just_for_the_freezer()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var tag = Tag();
        var title = $"Lasagne {tag}";
        var mince = $"mince{tag}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"400 g {mince}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var date = FreshWednesday();
        var week = PlanUi.WeekOf(date);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/add?date={date}&slot=3&kind=recipe&q={Uri.EscapeDataString(title)}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = title }).First.ClickAsync();
        await panel.GetByText("Just for the freezer").ClickAsync();
        await Expect(panel.Locator("#add-freezer-portions")).ToHaveValueAsync("8");
        await Expect(panel.Locator("#add-servings")).ToBeHiddenAsync();
        await Expect(panel.Locator("button[name=mode][value=vote]")).ToBeHiddenAsync();
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");
        var tile = PlanUi.Tile(page, date);
        await Expect(tile.Locator(".tile__sub")).ToContainTextAsync("Freezer cook · 8 portions");
        await Expect(tile.Locator(".dayblock.k-freezer")).ToHaveCountAsync(1);

        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");
        var row = MealRow(page, title);
        await Expect(row.Locator(".shopping-meal__feeds")).ToHaveTextAsync("Freezer cook · 8 portions");
        await Expect(row.Locator(".shopping-meal__buying strong")).ToHaveTextAsync("Buying for 8 serves");
        await Expect(ItemRow(page, mince)).ToContainTextAsync("800 g");
    }

    /// <summary>Adds a parent with a portion of 1 through the no-JS People page.</summary>
    private async Task AddPersonAsync(string name)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/people/new");
        var panel = PlanUi.Panel(page);
        await panel.Locator("#p-name").FillAsync(name);
        await panel.Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Parent$") }).ClickAsync();
        await panel.Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^1$") }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await page.WaitForURLAsync(fixture.BaseUrl + "/people");
        await page.Context.CloseAsync();
    }
}
