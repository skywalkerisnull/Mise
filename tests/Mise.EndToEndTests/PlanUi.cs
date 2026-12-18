using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Shared steps for the plan screens.</summary>
public static class PlanUi
{
    /// <summary>Today in Brisbane, as yyyy-MM-dd (the app's configured zone).</summary>
    public static string Today()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime).ToString("yyyy-MM-dd");
    }

    /// <summary>The Saturday that starts the week holding <paramref name="date"/>, as yyyy-MM-dd.</summary>
    public static string WeekOf(string date)
    {
        var d = DateOnly.Parse(date);
        return d.AddDays(-(((int)d.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7)).ToString("yyyy-MM-dd");
    }

    /// <summary>The add-meal panel, open on the page.</summary>
    public static ILocator Panel(IPage page) => page.Locator("dialog[open].panel-dialog");

    /// <summary>
    /// Plans <paramref name="title"/> through the add panel's page: opens /plan/{week}/add for the day, slot and kind
    /// (searching for a recipe by its title), chooses the row, sets the servings and presses Plan or the vote button.
    /// </summary>
    public static async Task PlanAsync(IPage page, string baseUrl, string date, string kind, string title, int slot = 3,
        string? servings = null, string mode = "plan")
    {
        var week = WeekOf(date);
        var url = $"{baseUrl}/plan/{week}/add?date={date}&slot={slot}&kind={kind}";
        if (kind == "recipe") url += "&q=" + Uri.EscapeDataString(title);
        await page.GotoAsync(url);
        var panel = Panel(page);
        await Expect(panel).ToBeVisibleAsync();
        await panel.Locator("label.row", new() { HasText = title }).First.ClickAsync();
        if (servings is not null) await panel.Locator("#add-servings").FillAsync(servings);
        await panel.Locator($"button[name=mode][value={mode}]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");
    }
}
