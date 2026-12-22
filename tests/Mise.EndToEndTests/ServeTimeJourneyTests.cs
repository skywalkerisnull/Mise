using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// "Serve at" on a planned meal: set on the day sheet (under htmx, and as a plain form post), the start sheet then eats at that
/// time and works back to when to start; the Cook tab says when to start tonight's.
/// </summary>
[Collection(E2eCollection.Name)]
public class ServeTimeJourneyTests(E2eFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly TimeZoneInfo Brisbane = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
    private static int weekOffset;

    // A far-future Wednesday of its own, so no other test's meals are on it.
    private static string FreshWednesday() =>
        new DateOnly(2078, 1, 5).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonNode.Parse(text)!;
    }

    /// <summary>"Slow beef {tag}": brown it, then a fixed <paramref name="minutes"/> in the slow cooker. Planned for dinner on <paramref name="date"/>.</summary>
    private async Task<(string Title, string RecipeId, string EntryId)> PlanSlowCookAsync(string date, int minutes, string? serveTime = null)
    {
        var title = $"Slow beef {Guid.NewGuid().ToString("N")[..6]}";
        using var api = await fixture.ApiClientAsync("parent");
        var recipe = await ReadAsync(await api.PostAsJsonAsync("v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new object[] { new { name = "beef chuck", quantity = 1.0, unit = "kg" } },
            method = new object[]
            {
                new { text = "Brown the beef." },
                new { text = "Slow cook.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes } },
            },
        }, Ct));
        var recipeId = recipe["id"]!.GetValue<string>();
        var entry = await ReadAsync(await api.PostAsJsonAsync("v1/meal-entries",
            new { date, slot = "MEAL_SLOT_DINNER", recipeId, servings = 4, serveTime }, Ct));
        return (title, recipeId, entry["id"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Set_on_the_day_sheet_the_start_sheet_works_back_from_the_serve_time(bool javaScript)
    {
        var date = FreshWednesday();
        var week = PlanUi.WeekOf(date);
        var (title, _, _) = await PlanSlowCookAsync(date, 240);
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        var meal = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title });
        await meal.Locator("input[name=serve]").FillAsync("18:00");
        await meal.GetByRole(AriaRole.Button, new() { Name = $"Save serve time for {title}" }).ClickAsync();

        // htmx swapped the plan (closing the sheet); without JavaScript the post came back to the week.
        await Expect(PlanUi.DayPanel(page)).ToHaveCountAsync(0);
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");
        await Expect(page.Locator(".tile", new() { HasText = title })).ToContainTextAsync("serve 6:00 pm");

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        meal = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title });
        await Expect(meal.Locator(".meta")).ToContainTextAsync("Serve 6:00 pm");
        await Expect(meal.Locator("input[name=serve]")).ToHaveValueAsync("18:00");

        // The start sheet eats at 6 pm that day: four hours in the slow cooker means starting at 2.
        var prep = await meal.Locator("a.btn", new() { HasText = "Start cooking" }).GetAttributeAsync("href");
        await page.GotoAsync(fixture.BaseUrl + prep);
        await Expect(page.Locator("#when-at")).ToBeCheckedAsync();
        await Expect(page.Locator("#serve")).ToHaveValueAsync("18:00");
        await Expect(page.Locator("#prep-preview")).ToContainTextAsync("Start 2:00 pm · eat 6:00 pm");

        // Cleared, the sheet goes back to its usual time.
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        meal = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title });
        await meal.GetByRole(AriaRole.Button, new() { Name = $"Clear serve time for {title}" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title }).Locator(".meta")).Not.ToContainTextAsync("Serve");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task The_cook_tab_says_when_to_start_tonights_meal()
    {
        // Served two hours from now (by 11:59 pm), after 30 minutes in the slow cooker.
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Brisbane);
        var today = DateOnly.FromDateTime(local.DateTime);
        var serve = local.Date == local.AddHours(2).Date ? TimeOnly.FromDateTime(local.AddHours(2).DateTime) : new TimeOnly(23, 59);
        serve = new TimeOnly(serve.Hour, serve.Minute);
        var (title, _, entryId) = await PlanSlowCookAsync(today.ToString("yyyy-MM-dd"), 30, serve.ToString("HH:mm", CultureInfo.InvariantCulture));
        var start = serve.AddMinutes(-30);
        static string Clock(TimeOnly t) => t.ToString("h:mm tt", CultureInfo.GetCultureInfo("en-AU")).ToLowerInvariant();
        var late = today.ToDateTime(start) < local.DateTime.AddMinutes(-1);

        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        await Expect(page.Locator(".tonight [data-start-by]", new() { HasText = late ? $"Should have started at {Clock(start)}" : $"Start by {Clock(start)} · Brown the beef." }))
            .ToHaveCountAsync(1);
        await page.Context.CloseAsync();

        // Taken off again: left on tonight's dinner it would take everyone home from other tests' dinners tonight.
        using var api = await fixture.ApiClientAsync("parent");
        (await api.DeleteAsync($"v1/meal-entries/{entryId}", Ct)).EnsureSuccessStatusCode();
    }
}
