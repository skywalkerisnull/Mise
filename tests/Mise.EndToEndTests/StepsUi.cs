using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>The recipe editor's step rows (#steps-editor): one text input per step, "Add a step" for the next.</summary>
internal static class StepsUi
{
    /// <summary>Fills the method one row at a time from a fresh editor (one blank row), adding rows as it goes.
    /// Works with or without JavaScript: "Add a step" either swaps the rows in place or posts the form.</summary>
    public static async Task FillAsync(IPage page, params string[] steps)
    {
        for (var i = 0; i < steps.Length; i++)
        {
            if (i > 0 && await page.Locator($"#step-{i + 1}").CountAsync() == 0)
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "Add a step" }).ClickAsync();
                await Expect(page.Locator($"#step-{i + 1}")).ToHaveCountAsync(1);
            }
            await page.FillAsync($"#step-{i + 1}", steps[i]);
        }
    }

    /// <summary>The timer summary of step <paramref name="n"/> (its aria-label starts "Step n timer").</summary>
    public static ILocator Timer(IPage page, int n) =>
        page.Locator($"#steps-editor li.steps-editor__row:nth-child({n}) details.rule-picker > summary");

    /// <summary>Gives step <paramref name="n"/> a fixed timer.</summary>
    public static async Task SetMinutesAsync(IPage page, int n, int minutes)
    {
        await Timer(page, n).ClickAsync();
        var picker = page.Locator($"#steps-editor li.steps-editor__row:nth-child({n}) details.rule-picker");
        await picker.Locator("label", new() { HasText = "Fixed" }).First.ClickAsync();
        await picker.Locator("input[name$='Minutes']").First.FillAsync(minutes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await picker.GetByRole(AriaRole.Button, new() { Name = "Set timer" }).ClickAsync();
    }
}
