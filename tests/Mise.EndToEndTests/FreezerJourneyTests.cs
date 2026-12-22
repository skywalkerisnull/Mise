using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

[Collection(E2eCollection.Name)]
public class FreezerJourneyTests(E2eFixture fixture)
{
    private async Task<(string Wanted, string Other)> RecipesAsync(IPage page)
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var titles = ($"Spaghetti bolognése {tag}", $"Chicken korma {tag}");
        foreach (var title in new[] { titles.Item1, titles.Item2 })
        {
            await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
            await page.FillAsync("#title", title);
            await page.FillAsync("#servings", "4");
            await page.FillAsync("#ingredients", "500 g beef mince");
            await page.ClickAsync("button:has-text('Save recipe')");
            await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        }

        return titles;
    }

    [Fact]
    public async Task The_recipe_drop_down_searches_and_picks()
    {
        var page = await fixture.SignInAsync("ashley");
        var (wanted, other) = await RecipesAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        var picker = page.Locator("#fz-recipe");
        ILocator Option(string title) => picker.Locator(".search-select__option", new() { HasText = title });

        await picker.Locator("summary").ClickAsync();
        var search = picker.GetByRole(AriaRole.Searchbox, new() { Name = "Search recipes" });
        await Expect(search).ToBeFocusedAsync();

        // Words in any order, accents ignored.
        await search.FillAsync($"{wanted[^6..]} bolognese");
        await Expect(Option(wanted)).ToBeVisibleAsync();
        await Expect(Option(other)).ToBeHiddenAsync();
        await search.FillAsync("nothing like this");
        await Expect(picker.Locator(".search-select__none")).ToBeVisibleAsync();

        // A tap picks and closes.
        await search.FillAsync(other);
        await Option(other).ClickAsync();
        await Expect(search).ToBeHiddenAsync();
        await Expect(picker.Locator("summary")).ToHaveTextAsync(other);

        // So does Enter, without posting the form.
        await picker.Locator("summary").ClickAsync();
        await search.FillAsync(wanted);
        await search.PressAsync("Enter");
        await Expect(picker.Locator("summary")).ToHaveTextAsync(wanted);
        Assert.EndsWith("/freezer", page.Url);

        // Typing in the same moment it opens isn't lost (the browser says it has opened a little later).
        await picker.EvaluateAsync("p => { p.open = true; const s = p.querySelector('input[type=search]'); s.value = 'typed at once'; s.dispatchEvent(new Event('input', { bubbles: true })); }");
        await Expect(search).ToBeFocusedAsync();
        await Expect(search).ToHaveValueAsync("typed at once");
        await search.PressAsync("Escape");

        // Escape closes and keeps the choice.
        await picker.Locator("summary").ClickAsync();
        await search.PressAsync("Escape");
        await Expect(search).ToBeHiddenAsync();

        await page.ClickAsync("button:has-text('Add to freezer')");
        await Expect(page.Locator(".freezer-item", new() { HasText = wanted })).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_batch_says_what_part_is_frozen_and_in_how_many_containers(bool javaScript)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript);
        var (title, _) = await RecipesAsync(page);
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await page.Locator("#fz-recipe summary").ClickAsync();
        await page.Locator("#fz-recipe .search-select__option", new() { HasText = title }).ClickAsync();
        if (!javaScript) await page.Locator("#fz-recipe summary").ClickAsync(); // closes the list over the fields below
        await page.FillAsync("#fz-part", "Just the ragu, no pasta");
        await page.FillAsync("#fz-containers", "3");
        await page.FillAsync("#fz-portions", "2");
        await page.ClickAsync("button:has-text('Add to freezer')");

        var row = page.Locator(".freezer-item", new() { HasText = title });
        await Expect(row.Locator(".item-amount")).ToHaveTextAsync("6 portions");
        await Expect(row.Locator(".freezer-item__containers")).ToHaveTextAsync("3 containers of 2");
        await Expect(row.Locator(".freezer-item__part")).ToHaveTextAsync("Just the ragu, no pasta");

        // "Edit" sits in the batch's text column, not on a line of its own under the icon.
        var editBox = await row.Locator("summary").BoundingBoxAsync();
        var nameBox = await row.Locator(".row__title").BoundingBoxAsync();
        Assert.InRange(editBox!.X - nameBox!.X, -1, 1);

        // Edit corrects it in place.
        await row.Locator("summary").ClickAsync();
        await row.GetByLabel("What part is frozen?").FillAsync("Ragu only");
        await row.GetByLabel("Portions left").FillAsync("5");
        await row.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
        await Expect(row.Locator(".freezer-item__part")).ToHaveTextAsync("Ragu only");
        await Expect(row.Locator(".freezer-item__containers")).ToHaveTextAsync("2 containers of 2 + 1 portion");
        Assert.EndsWith("/freezer", page.Url);
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(1280, 900)]
    public async Task The_open_drop_down_fits_the_page(int width, int height)
    {
        var page = await fixture.SignInAsync("ashley");
        await RecipesAsync(page);
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await page.Locator("#fz-recipe summary").ClickAsync();
        await Expect(page.Locator("#fz-recipe input[type=search]")).ToBeInViewportAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"freezer-{width}.png"), FullPage = true });
    }
}
