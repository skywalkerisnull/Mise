using Microsoft.Playwright;

namespace Mise.EndToEndTests.Stories;

/// <summary>
/// The key screens in the catalogue: built from SCREENS-SPEC's sample week at the fixed clock (5:30 pm Saturday
/// 19 December 2026, Brisbane), and checked at the viewport their name gives ("Phone …" at 390 px).
/// </summary>
[Collection(StoriesCollection.Name)]
public sealed class ScreenStoriesTests(StoriesFixture stories)
{
    [Fact]
    public async Task Tonight_is_rossos_pizza_in_both_themes()
    {
        var frame = await stories.OpenStoryAsync("Screens/Plan", "Phone parent", phone: true);

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var tonight = panes.Nth(i).Locator(".tonight");
            await Assertions.Expect(tonight.Locator(".tonight__label")).ToHaveTextAsync("Tonight · Saturday 19");
            await Assertions.Expect(tonight.Locator("h1")).ToHaveTextAsync("Rosso's Pizza");
        }
    }

    [Fact]
    public async Task Phone_plan_shows_tonight_and_desktop_plan_shows_the_board()
    {
        var phone = await stories.OpenStoryAsync("Screens/Plan", "Phone parent", phone: true);
        Assert.Equal(390, await phone.EvaluateAsync<int>("() => window.innerWidth")); // the story gets the whole phone
        var phonePanes = phone.Locator(".story-theme");
        for (var i = 0; i < 2; i++)
        {
            await Assertions.Expect(phonePanes.Nth(i).Locator(".plan-phone")).ToBeVisibleAsync();
            await Assertions.Expect(phonePanes.Nth(i).Locator(".only-desktop")).ToBeHiddenAsync();
        }

        var desk = await stories.OpenStoryAsync("Screens/Plan", "Desktop board");
        var deskPanes = desk.Locator(".story-theme");
        for (var i = 0; i < 2; i++)
        {
            var board = deskPanes.Nth(i).Locator(".only-desktop");
            await Assertions.Expect(board).ToBeVisibleAsync();
            await Assertions.Expect(board.Locator(".board__day")).ToHaveCountAsync(7);
            await Assertions.Expect(board.Locator(".board__day").Nth(1)).ToContainTextAsync("Sun");
            await Assertions.Expect(board.Locator("[role=gridcell][data-date='2026-12-20']", new() { HasText = "Rolled rib eye roast" }))
                .ToHaveCountAsync(1);
        }
    }

    [Fact]
    public async Task Screen_panes_stack_light_above_dark()
    {
        // At desktop width two side-by-side panes would fit, so this is where stacking shows.
        var frame = await stories.OpenStoryAsync("Screens/Plan", "Desktop board");

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        var light = await panes.Nth(0).BoundingBoxAsync();
        var dark = await panes.Nth(1).BoundingBoxAsync();
        Assert.NotNull(light);
        Assert.NotNull(dark);
        Assert.True(dark.Y >= light.Y + light.Height - 1, $"dark pane at y={dark.Y}, light pane ends at {light.Y + light.Height}");
        Assert.Equal(light.Width, dark.Width, 1);
    }

    [Fact]
    public async Task Child_plan_has_no_change_button()
    {
        var frame = await stories.OpenStoryAsync("Screens/Plan", "Phone child", phone: true);

        var panes = frame.Locator(".story-theme");
        for (var i = 0; i < 2; i++)
        {
            await Assertions.Expect(panes.Nth(i).Locator(".tonight")).ToHaveCountAsync(1);
            await Assertions.Expect(panes.Nth(i).Locator(".tonight a.btn", new() { HasTextString = "Change" })).ToHaveCountAsync(0);
        }
    }

    [Fact]
    public async Task Day_sheet_for_the_roast_names_its_guide()
    {
        var frame = await stories.OpenStoryAsync("Screens/Day", "Phone Sunday roast", phone: true);

        var panes = frame.Locator(".story-theme");
        for (var i = 0; i < 2; i++)
            await Assertions.Expect(panes.Nth(i)).ToContainTextAsync("Beef, rolled rib eye");
    }

    [Fact]
    public async Task Start_sheet_scales_the_bolognese()
    {
        // m-start-cooking: Mum cooks for 5 plus 4 to freeze. Mise scales the whole recipe (the render splits sauce and
        // spaghetti; the app's preview says "Ingredients scaled").
        var frame = await stories.OpenStoryAsync("Screens/StartCooking", "Phone bolognese", phone: true);

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var panel = panes.Nth(i).Locator("#start-panel");
            await Assertions.Expect(panel.Locator("h2").First).ToHaveTextAsync("Start cooking");
            var preview = panel.Locator("#prep-preview .alert");
            await Assertions.Expect(preview.Locator("b")).ToHaveTextAsync("Ingredients scaled ×2.25");
            await Assertions.Expect(preview).ToContainTextAsync("(5 + 4 to freeze)");
        }
    }

    [Fact]
    public async Task Roast_timeline_works_back_from_six_thirty()
    {
        var frame = await stories.OpenStoryAsync("Screens/RoastTimeline", "Phone rib eye", phone: true);

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
            foreach (var time in new[] { "3:53 pm", "4:53 pm", "6:10 pm", "6:30 pm" })
                await Assertions.Expect(panes.Nth(i).Locator("ol.cook-timeline")).ToContainTextAsync(time);
    }

    [Fact]
    public async Task Cook_step_matches_m_cook_step()
    {
        var frame = await stories.OpenStoryAsync("Screens/CookMode", "Phone step", phone: true);

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            await Assertions.Expect(panes.Nth(i).Locator("#cook-live")).ToContainTextAsync("Step 4 of 9");
            await Assertions.Expect(panes.Nth(i).Locator("#cook-live")).ToContainTextAsync("Dad is on this");
        }
    }

    [Fact]
    public async Task Timer_done_offers_stop_alarm()
    {
        var frame = await stories.OpenStoryAsync("Screens/CookMode", "Phone timer done", phone: true);

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
            await Assertions.Expect(panes.Nth(i).GetByRole(AriaRole.Button, new() { Name = "Stop alarm" })).ToHaveCountAsync(1);
    }
}
