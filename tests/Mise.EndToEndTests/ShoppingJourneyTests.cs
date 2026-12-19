using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>"This week's meals" on the shopping page: a parent steps a meal's servings and the quantities follow.</summary>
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
        await page.FillAsync("#ingredients", $"400 g {mince}");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);

        var date = FreshWednesday();
        await PlanUi.PlanAsync(page, fixture.BaseUrl, date, "recipe", title, servings: "4");
        return (title, mince, date);
    }

    private static ILocator MealRow(IPage page, string title) => page.Locator(".shopping-meal", new() { HasText = title });

    private static ILocator ItemRow(IPage page, string mince) => page.Locator(".shopping-item", new() { HasText = mince });

    [Fact]
    public async Task A_parent_steps_a_meals_servings_and_the_list_updates_in_place()
    {
        var page = await fixture.SignInAsync("ashley");
        var (title, mince, date) = await PlanBologneseAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");

        var row = MealRow(page, title);
        await Expect(row.Locator(".stepper__value")).ToHaveTextAsync("4");
        await Expect(ItemRow(page, mince)).ToContainTextAsync("400 g");

        await row.GetByRole(AriaRole.Button, new() { Name = $"One more serving of {title}" }).ClickAsync();

        await Expect(MealRow(page, title).Locator(".stepper__value")).ToHaveTextAsync("5");
        await Expect(ItemRow(page, mince)).ToContainTextAsync("500 g");
        Assert.EndsWith($"/shopping/{PlanUi.WeekOf(date)}", page.Url); // swapped in place, no navigation

        // Typed servings (planned as 4): reset goes back to who's eating, and the link goes away.
        await MealRow(page, title).GetByRole(AriaRole.Button, new() { Name = "Reset to who's eating" }).ClickAsync();
        await Expect(MealRow(page, title).GetByRole(AriaRole.Button, new() { Name = "Reset to who's eating" })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Without_javascript_the_stepper_posts_and_comes_back_to_the_list()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        var (title, mince, date) = await PlanBologneseAsync(page);
        var week = PlanUi.WeekOf(date);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{week}");

        await MealRow(page, title).GetByRole(AriaRole.Button, new() { Name = $"One fewer serving of {title}" }).ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/shopping/{week}");
        await Expect(MealRow(page, title).Locator(".stepper__value")).ToHaveTextAsync("3");
        await Expect(ItemRow(page, mince)).ToContainTextAsync("300 g");
    }

    [Fact]
    public async Task On_a_phone_the_meals_come_first_with_44px_steppers()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var (title, _, date) = await PlanBologneseAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");

        var meals = await page.Locator(".shopping-meals").BoundingBoxAsync();
        var items = await page.Locator(".shopping-main").BoundingBoxAsync();
        Assert.True(meals!.Y < items!.Y, "This week's meals sit above the list on a phone");
        foreach (var button in await MealRow(page, title).Locator(".stepper button").AllAsync())
        {
            var box = await button.BoundingBoxAsync();
            Assert.True(box!.Width >= 44 && box.Height >= 44, $"Stepper button is {box.Width}×{box.Height}");
        }
    }

    [Fact]
    public async Task A_child_sees_the_servings_without_a_stepper()
    {
        var parent = await fixture.SignInAsync("ashley");
        var (title, _, date) = await PlanBologneseAsync(parent);
        var child = await fixture.SignInAsync("child-ella");
        await child.GotoAsync($"{fixture.BaseUrl}/shopping/{PlanUi.WeekOf(date)}");

        await Expect(MealRow(child, title).Locator(".shopping-meal__servings")).ToHaveTextAsync("4 servings");
        await Expect(MealRow(child, title).Locator(".stepper")).ToHaveCountAsync(0);
    }
}
