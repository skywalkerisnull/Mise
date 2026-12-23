using Microsoft.Playwright;

namespace Mise.EndToEndTests.Stories;

/// <summary>
/// Every story in the catalogue opens and renders in both theme panes, with no Blazor error and nothing logged as an
/// error. New stories join the sweep by themselves: the rows come from the stories files.
/// </summary>
[Collection(StoriesCollection.Name)]
public sealed class StoriesSweepTests(StoriesFixture stories)
{
    public static TheoryData<string, string, bool> Stories()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var row in StoryCatalogue.All()) data.Add(row.Title, row.Name, row.Phone);
        return data;
    }

    [Theory]
    [MemberData(nameof(Stories))]
    public async Task Every_story_renders_in_both_themes(string title, string name, bool phone)
    {
        for (var attempt = 1; ; attempt++)
        {
            var errors = new List<string>();
            try
            {
                await RendersAsync(title, name, phone, errors);
                return;
            }
            catch (Exception) when (attempt < 3 && OnlyNetworkChanged(errors))
            {
                // Open it again: the machine's network changed under the browser, which says nothing about the story.
            }
        }
    }

    /// <summary>
    /// The browser is on the host's network, and Chromium drops requests in flight whenever an interface comes or goes: any
    /// container starting or stopping on this machine. Only that exact error, and nothing else, is worth another try.
    /// </summary>
    private static bool OnlyNetworkChanged(List<string> errors)
    {
        lock (errors) return errors.Count > 0 && errors.TrueForAll(e => e.Contains("net::ERR_NETWORK_CHANGED", StringComparison.Ordinal));
    }

    private async Task RendersAsync(string title, string name, bool phone, List<string> errors)
    {
        var frame = await stories.OpenStoryAsync(title, name, phone, errors);

        var panes = frame.Locator(".story-theme");
        await Assertions.Expect(panes).ToHaveCountAsync(2);
        for (var i = 0; i < 2; i++)
        {
            var pane = panes.Nth(i);
            // textContent, not innerText: the explorer may still be revealing the preview, and innerText skips text
            // that is not rendered yet. The question here is whether the story rendered any content.
            var text = await pane.EvaluateAsync<string>("p => p.textContent.trim()");
            var svgs = await pane.Locator("svg").CountAsync();
            if (text.Length == 0 && svgs == 0)
            {
                var html = await pane.EvaluateAsync<string>("p => p.innerHTML");
                Assert.Fail($"{title} / {name}: pane {i} is empty at {frame.Url}: {html}");
            }
        }

        await Assertions.Expect(frame.Page.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();
        await Assertions.Expect(frame.Locator("#blazor-error-ui")).Not.ToBeVisibleAsync();

        // Let a late render error surface before reading the log.
        await frame.Page.WaitForTimeoutAsync(250);
        lock (errors) Assert.True(errors.Count == 0, string.Join("\n", errors));
    }
}
