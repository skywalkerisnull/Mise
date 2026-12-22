using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// A planned roast keeps its meat weight: set on the day sheet (under htmx, and as a plain form post), the start sheet opens with
/// it, starting with a changed weight saves it back to the plan, and the Cook tab says when to start tonight's roast.
/// </summary>
[Collection(E2eCollection.Name)]
public class RoastWeightJourneyTests(E2eFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly TimeZoneInfo Brisbane = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
    private static int weekOffset;

    // A far-future Wednesday of its own, so no other test's meals are on it.
    private static string FreshWednesday() =>
        new DateOnly(2082, 1, 6).AddDays(7 * Interlocked.Increment(ref weekOffset)).ToString("yyyy-MM-dd");

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, text);
        return JsonNode.Parse(text)!;
    }

    /// <summary>"Rib eye {tag}" on the seeded rolled rib eye guide (rare, medium, well done), planned for dinner on <paramref name="date"/>.</summary>
    private async Task<(string Title, string RecipeId, string EntryId)> PlanRibEyeAsync(string date)
    {
        var title = $"Rib eye {Guid.NewGuid().ToString("N")[..6]}";
        using var api = await fixture.ApiClientAsync("parent");
        var profiles = (await ReadAsync(await api.GetAsync("v1/roast-profiles", Ct)))["profiles"]!.AsArray();
        var guide = profiles.First(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye"))!["id"]!.GetValue<string>();
        var recipe = await ReadAsync(await api.PostAsJsonAsync("v1/recipes", new
        {
            title,
            servings = 6,
            roastProfileId = guide,
            ingredients = new object[] { new { name = "rolled rib eye", quantity = 2.0, unit = "kg" } },
            method = new object[]
            {
                new { text = "Out of the fridge", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_BENCH" } },
                new { text = "Into the oven", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_OVEN" } },
                new { text = "Carve and serve" },
            },
        }, Ct));
        var recipeId = recipe["id"]!.GetValue<string>();
        var entry = await ReadAsync(await api.PostAsJsonAsync("v1/meal-entries", new { date, slot = "MEAL_SLOT_DINNER", recipeId, servings = 6 }, Ct));
        return (title, recipeId, entry["id"]!.GetValue<string>());
    }

    private async Task<JsonNode> EntryAsync(string date, string id)
    {
        using var api = await fixture.ApiClientAsync("parent");
        return (await ReadAsync(await api.GetAsync($"v1/weeks/{date}", Ct)))["entries"]!.AsArray().Single(e => e!["id"]!.GetValue<string>() == id)!;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Set_on_the_day_sheet_the_start_sheet_opens_with_it_and_starting_saves_a_change_back(bool javaScript)
    {
        var date = FreshWednesday();
        var week = PlanUi.WeekOf(date);
        var (title, _, entryId) = await PlanRibEyeAsync(date);
        var page = await fixture.SignInAsync("ashley", javaScript: javaScript, width: 390, height: 844);

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        var meal = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title });
        await meal.Locator(".roast-weight input[name=kg]").FillAsync("2,9");
        // The guide's donenesses only, its default (medium: it has no medium rare) chosen to start with.
        await Expect(meal.Locator(".roast-weight select[name=doneness] option")).ToHaveTextAsync(["Rare", "Medium", "Well done"]);
        await Expect(meal.Locator(".roast-weight select[name=doneness]")).ToHaveValueAsync("Medium");
        await meal.Locator(".roast-weight select[name=doneness]").SelectOptionAsync("Rare");
        await meal.GetByRole(AriaRole.Button, new() { Name = $"Save meat weight for {title}" }).ClickAsync();

        // htmx swapped the plan (closing the sheet); without JavaScript the post came back to the week.
        await Expect(PlanUi.DayPanel(page)).ToHaveCountAsync(0);
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");
        var kept = await EntryAsync(date, entryId);
        Assert.Equal((2900, "DONENESS_RARE"), (kept["weightGrams"]!.GetValue<int>(), kept["doneness"]!.GetValue<string>()));

        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/day/{date}");
        meal = PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasText = title });
        await Expect(meal.Locator(".meta .meal-roast")).ToHaveTextAsync("2.9 kg · rare");
        await Expect(meal.Locator(".roast-weight input[name=kg]")).ToHaveValueAsync("2.9");

        // The start sheet opens with the weight and doneness the plan keeps.
        var prep = await meal.Locator("a.btn", new() { HasText = "Start cooking" }).GetAttributeAsync("href");
        await page.GotoAsync(fixture.BaseUrl + prep);
        var sheet = page.Locator("form.start-sheet");
        await Expect(sheet.Locator("#kg")).ToHaveValueAsync("2.9");
        await Expect(sheet.Locator("input[name=doneness][value=Rare]")).ToBeCheckedAsync();
        await Expect(sheet.Locator("#prep-preview")).ToContainTextAsync("× 2.9 kg");

        // Weighed again on the day: starting with 3.1 kg keeps that on the plan.
        await sheet.Locator("#kg").FillAsync("3.1");
        if (javaScript)
        {
            await Expect(sheet.Locator("#prep-preview")).ToContainTextAsync("× 3.1 kg");
            await page.Locator("form.start-sheet").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        }
        else
        {
            await sheet.GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();
            await page.WaitForURLAsync(u => u.Contains("kg=3.1"));
            await page.Locator("form.start-sheet button[name=start][value='1']").ClickAsync();
            await Expect(page.Locator(".start-confirm h2")).ToHaveTextAsync("Ready to start");
            await page.Locator(".start-confirm__actions").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        }

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(page.Url).AbsolutePath["/cook/sessions/".Length..].Split('/')[0];
        kept = await EntryAsync(date, entryId);
        Assert.Equal((3100, "DONENESS_RARE"), (kept["weightGrams"]!.GetValue<int>(), kept["doneness"]!.GetValue<string>()));
        await page.Context.CloseAsync();

        // Finished, so the Cook tab doesn't list it as cooking now for other tests.
        using var api = await fixture.ApiClientAsync("parent");
        await ReadAsync(await api.PostAsJsonAsync($"v1/cook-sessions/{session}:finish", new { }, Ct));
    }

    [Fact]
    public async Task The_cook_tab_says_when_to_start_tonights_roast_once_it_is_weighed()
    {
        // Served two hours from now (by 11:59 pm); 40 minutes a kilo, so 1.5 kg starts an hour before.
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Brisbane);
        var today = DateOnly.FromDateTime(local.DateTime);
        var serve = local.Date == local.AddHours(2).Date ? TimeOnly.FromDateTime(local.AddHours(2).DateTime) : new TimeOnly(23, 59);
        serve = new TimeOnly(serve.Hour, serve.Minute);
        var title = $"Roast pork {Guid.NewGuid().ToString("N")[..6]}";
        using var api = await fixture.ApiClientAsync("parent");
        var recipeId = (await ReadAsync(await api.PostAsJsonAsync("v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new object[] { new { name = "pork shoulder", quantity = 1.5, unit = "kg" } },
            method = new object[] { new { text = "Roast it.", timing = new { kind = "STEP_TIMING_KIND_PER_KG", minutesPerKg = 40 } } },
        }, Ct)))["id"]!.GetValue<string>();
        var entryId = (await ReadAsync(await api.PostAsJsonAsync("v1/meal-entries", new
        {
            date = today.ToString("yyyy-MM-dd"), slot = "MEAL_SLOT_DINNER", recipeId, servings = 4, serveTime = serve.ToString("HH:mm", CultureInfo.InvariantCulture),
        }, Ct)))["id"]!.GetValue<string>();
        try
        {
            var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
            await page.GotoAsync(fixture.BaseUrl + "/cook");
            static string Clock(TimeOnly t) => t.ToString("h:mm tt", CultureInfo.GetCultureInfo("en-AU")).ToLowerInvariant();
            await Expect(page.Locator(".tonight [data-start-by]", new() { HasText = $"Serve {Clock(serve)} · set the weight to see when to start" })).ToHaveCountAsync(1);

            await ReadAsync(await api.PostAsJsonAsync($"v1/meal-entries/{entryId}:roast", new { weightGrams = 1500 }, Ct));
            var start = serve.AddMinutes(-60);
            var late = today.ToDateTime(start) < TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Brisbane).DateTime.AddMinutes(-1);
            await page.GotoAsync(fixture.BaseUrl + "/cook");
            await Expect(page.Locator(".tonight [data-start-by]", new() { HasText = late ? $"Should have started at {Clock(start)}" : $"Start by {Clock(start)} · Roast it." }))
                .ToHaveCountAsync(1);
            await page.Context.CloseAsync();
        }
        finally
        {
            // Taken off again: left on tonight's dinner it would take everyone home from other tests' dinners tonight.
            (await api.DeleteAsync($"v1/meal-entries/{entryId}", Ct)).EnsureSuccessStatusCode();
        }
    }
}
