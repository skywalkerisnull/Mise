using System.Net;
using Microsoft.Playwright;
using Mise.Server.Web.Components.Ui;

namespace Mise.EndToEndTests.Stories;

/// <summary>The catalogue host: the app's real stylesheet, the explorer, the theme panes and the click guard.</summary>
[Collection(StoriesCollection.Name)]
public sealed class StoriesHostTests(StoriesFixture stories)
{
    [Fact]
    public async Task Mise_stylesheet_and_font_are_served()
    {
        using var http = new HttpClient();

        var css = await http.GetAsync(stories.BaseUrl + "/mise-assets/css/mise.css", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, css.StatusCode);
        Assert.Equal("text/css", css.Content.Headers.ContentType?.MediaType);
        Assert.Contains(".mise[data-theme=\"dark\"]", await css.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        var font = await http.GetAsync(stories.BaseUrl + "/mise-assets/fonts/rubik-latin-wght-normal.woff2", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, font.StatusCode);
        Assert.Equal("font/woff2", font.Content.Headers.ContentType?.MediaType);

        // Nothing on disk is reachable through the asset routes. BlazingStory's catch-all answers every unknown path
        // with the explorer page, so a miss is either not 200 or that HTML; never the file.
        var escape = await http.GetAsync(stories.BaseUrl + "/mise-assets/%2e%2e/appsettings.json", TestContext.Current.CancellationToken);
        Assert.True(
            escape.StatusCode != HttpStatusCode.OK || escape.Content.Headers.ContentType?.MediaType == "text/html",
            $"Got {(int)escape.StatusCode} {escape.Content.Headers.ContentType}");
    }

    [Fact]
    public async Task Explorer_lists_the_button_stories()
    {
        var page = await stories.NewPageAsync();
        await page.GotoAsync(stories.BaseUrl + "/");

        var button = page.GetByText("Button", new() { Exact = true });
        await Assertions.Expect(button.First).ToBeVisibleAsync();
        await button.First.ClickAsync();
        await Assertions.Expect(page.GetByText("Primary", new() { Exact = true }).First).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Button_story_renders_in_light_and_dark()
    {
        var frame = await stories.OpenStoryAsync("Ui/Button", "Primary");

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        Assert.Equal("light", await panes.Nth(0).GetAttributeAsync("data-theme"));
        Assert.Equal("dark", await panes.Nth(1).GetAttributeAsync("data-theme"));

        for (var i = 0; i < 2; i++)
        {
            var save = panes.Nth(i).Locator("button.btn.btn--primary");
            await Assertions.Expect(save).ToHaveCountAsync(1);
            await Assertions.Expect(save).ToHaveTextAsync("Save");
        }

        var light = await panes.Nth(0).EvaluateAsync<string>("p => getComputedStyle(p).backgroundColor");
        var dark = await panes.Nth(1).EvaluateAsync<string>("p => getComputedStyle(p).backgroundColor");
        Assert.NotEqual(light, dark);
        Assert.Contains("Rubik", await panes.Nth(0).EvaluateAsync<string>("p => getComputedStyle(p).fontFamily"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_click_or_submit_in_a_story_goes_nowhere()
    {
        var frame = await stories.OpenStoryAsync("Ui/Button", "In a form");
        var messages = new List<string>();
        frame.Page.Console += (_, m) => messages.Add(m.Text);
        var before = frame.Url;

        var light = frame.Locator(".story-theme[data-theme=light]");
        await light.Locator("button[type=submit]").ClickAsync();
        var recipe = light.GetByRole(AriaRole.Link, new() { Name = "Recipe" });
        Assert.Equal("/recipes/r-bolognese", await recipe.GetAttributeAsync("href"));
        await recipe.ClickAsync();

        // Give a navigation, had one started, time to land before checking it didn't.
        await frame.Page.WaitForTimeoutAsync(500);
        Assert.Equal(before, frame.Url);
        Assert.Contains(messages, m => m.StartsWith("Story: would go to", StringComparison.Ordinal));
        Assert.Equal(2, messages.Count(m => m.StartsWith("Story: would go to", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Icon_gallery_shows_every_icon()
    {
        var frame = await stories.OpenStoryAsync("Ui/Icon", "All icons");
        var names = Enum.GetValues<IconName>().Select(n => n.ToString()).ToArray();

        var panes = frame.Locator(".story-theme");
        for (var i = 0; i < 2; i++)
        {
            var pane = panes.Nth(i);
            await Assertions.Expect(pane.Locator("svg")).ToHaveCountAsync(names.Length);

            // Each icon sits in its own tile with its name beside it.
            var tiles = await pane.Locator(".story-icon").EvaluateAllAsync<string[]>(
                "tiles => tiles.map(t => t.querySelectorAll('svg').length === 1 ? t.textContent.trim() : '')");
            Assert.Equal(names, tiles);
        }
    }

    [Fact]
    public async Task Field_error_state_is_described()
    {
        var frame = await stories.OpenStoryAsync("Ui/TextField", "With error");

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var pane = panes.Nth(i);
            var input = pane.Locator("input");
            await Assertions.Expect(input).ToHaveCountAsync(1);
            Assert.Equal("true", await input.GetAttributeAsync("aria-invalid"));

            // Ids repeat once per pane, so the description is looked up inside this pane only.
            var describedBy = await input.GetAttributeAsync("aria-describedby");
            Assert.False(string.IsNullOrWhiteSpace(describedBy));
            var texts = await pane.EvaluateAsync<string[]>(
                "(p, ids) => ids.split(' ').filter(id => id).map(id => p.querySelector('#' + CSS.escape(id))?.textContent.trim() ?? '')",
                describedBy);
            Assert.Contains("Give the recipe a name", texts);
        }
    }

    [Fact]
    public async Task Switch_on_and_off_states()
    {
        var frame = await stories.OpenStoryAsync("Ui/Switch", "On and off");

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var switches = panes.Nth(i).Locator("input[type=checkbox][role=switch]");
            await Assertions.Expect(switches).ToHaveCountAsync(2);
            var states = await switches.EvaluateAllAsync<bool[]>("s => s.map(x => x.checked)");
            Assert.Equal(1, states.Count(s => s));
            Assert.Equal(1, states.Count(s => !s));
        }
    }

    [Fact]
    public async Task Open_overlays_stay_inside_their_own_theme_pane()
    {
        var frame = await stories.OpenStoryAsync("Ui/Dialog", "Open");

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var pane = panes.Nth(i);
            var dialog = pane.Locator(".dialog");
            await Assertions.Expect(dialog).ToHaveCountAsync(1);
            await Assertions.Expect(dialog).ToBeVisibleAsync();

            var outer = await pane.BoundingBoxAsync() ?? throw new InvalidOperationException("The pane has no box.");
            var inner = await dialog.BoundingBoxAsync() ?? throw new InvalidOperationException("The dialog has no box.");
            const float slack = 0.5f;
            Assert.True(
                inner.X >= outer.X - slack && inner.Y >= outer.Y - slack
                && inner.X + inner.Width <= outer.X + outer.Width + slack
                && inner.Y + inner.Height <= outer.Y + outer.Height + slack,
                $"Pane {i}: dialog ({inner.X}, {inner.Y}, {inner.Width} x {inner.Height}) is outside its pane ({outer.X}, {outer.Y}, {outer.Width} x {outer.Height})");
        }
    }

    [Fact]
    public async Task Menu_lists_its_items()
    {
        var frame = await stories.OpenStoryAsync("Ui/Menu", "Meal actions");

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var details = panes.Nth(i).Locator("details.menu-wrap");
            await Assertions.Expect(details).ToHaveCountAsync(1);
            await details.Locator("summary").ClickAsync();
            Assert.True(await details.EvaluateAsync<bool>("d => d.open"));

            var items = details.Locator(".menu .menu__item");
            await Assertions.Expect(items).ToHaveTextAsync(["Move to another night", "Didn't happen", "Remove"]);
            await Assertions.Expect(items.Nth(2)).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bmenu__item--danger\b"));
            await Assertions.Expect(items.Nth(0)).ToBeVisibleAsync();
        }
    }
}
