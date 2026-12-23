using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// "Cook with…" on the start sheet opened from a recipe (no planned meal): choose a saved meal with this roast in it, untick one of
/// its vegetables, add a side, see one merged timeline, start, and cook every dish's steps in cook mode. Nothing is planned.
/// Under htmx and as plain GET forms.
/// </summary>
[Collection(E2eCollection.Name)]
public class CookWithJourneyTests(E2eFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_roast_from_its_recipe_is_cooked_with_a_saved_meals_dishes_and_a_side(bool javaScript)
    {
        var ct = TestContext.Current.CancellationToken;
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (roast, veg, gravy, side, dinner) = ($"Rib eye {tag}", $"Roast vegetables {tag}", $"Gravy {tag}", $"Yorkshire puddings {tag}", $"Roast rib eye dinner {tag}");
        string roastId;
        using var api = await fixture.ApiClientAsync("parent");
        async Task<JsonNode> PostAsync(string url, object body)
        {
            var r = await api.PostAsJsonAsync(url, body, ct);
            var text = await r.Content.ReadAsStringAsync(ct);
            Assert.True(r.IsSuccessStatusCode, text);
            return JsonNode.Parse(text)!;
        }

        var profiles = JsonNode.Parse(await api.GetStringAsync("v1/roast-profiles", ct))!["profiles"]!.AsArray();
        var ribEye = profiles.First(p => p!["name"]!.GetValue<string>().StartsWith("Beef: rolled rib eye"))!["id"]!.GetValue<string>();
        roastId = (await PostAsync("v1/recipes", new
        {
            title = roast, servings = 6, roastProfileId = ribEye,
            ingredients = new object[] { new { name = $"rib eye{tag}", quantity = 2.0, unit = "kg" } },
            method = new object[]
            {
                new { text = $"Out of the fridge {tag}", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_BENCH" } },
                new { text = $"Into the oven {tag}", timing = new { kind = "STEP_TIMING_KIND_ROAST_GUIDE", roastStage = "ROAST_STAGE_OVEN" } },
                new { text = $"Carve {tag}" },
            },
        }))["id"]!.GetValue<string>();
        var vegId = (await PostAsync("v1/recipes", new
        {
            title = veg, servings = 6,
            ingredients = new object[]
            {
                new { name = $"oil{tag}", quantity = 2.0, unit = "tbsp" },
                new { name = $"pumpkin{tag}", quantity = 500.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
                new { name = $"parsnip{tag}", quantity = 300.0, unit = "g", pickGroup = "Vegetables", pickedByDefault = true },
            },
            method = new object[] { new { text = $"Roast the vegetables {tag}", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 45 } } },
        }))["id"]!.GetValue<string>();
        var gravyId = (await PostAsync("v1/recipes", new
        {
            title = gravy, servings = 6, ingredients = new[] { new { name = $"stock{tag}", quantity = 500.0, unit = "ml" } },
            method = new object[] { new { text = $"Simmer the gravy {tag}", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 10 } } },
        }))["id"]!.GetValue<string>();
        await PostAsync("v1/recipes", new
        {
            title = side, servings = 6, ingredients = new[] { new { name = $"batter{tag}", quantity = 300.0, unit = "ml" } },
            method = new object[] { new { text = $"Bake the puddings {tag}", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = 20 } } },
        });
        await PostAsync("v1/saved-meals", new
        {
            name = dinner,
            dishes = new object[] { new { recipeId = roastId, course = "COURSE_MAIN" }, new { recipeId = vegId, course = "COURSE_SIDE" }, new { recipeId = gravyId, course = "COURSE_SIDE" } },
        });

        var page = await fixture.SignInAsync($"ashley-with-{(javaScript ? "htmx" : "nojs")}", javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{roastId}");
        await page.Locator("aside.recipe__aside a, .actionbar a", new() { HasTextString = "Start cooking" }).First.ClickAsync();
        var sheet = page.Locator("form.start-sheet");
        await Expect(sheet).ToBeVisibleAsync();
        await HtmxIdleAsync(page, javaScript);
        if (!javaScript) Assert.Equal($"/recipes/{roastId}/prep", new Uri(page.Url).AbsolutePath);

        // Each change re-renders the sheet under htmx; without it a submit reloads the page with every choice kept.
        async Task ChangeAsync(Func<Task> act, bool submits = false)
        {
            if (javaScript) await page.RunAndWaitForResponseAsync(act, r => r.Url.Contains("/_prep-sheet", StringComparison.Ordinal));
            else
            {
                await act();
                if (submits) await page.WaitForLoadStateAsync(LoadState.Load);
            }
            await HtmxIdleAsync(page, javaScript);
        }

        await sheet.Locator("#kg").FillAsync("2");
        await ChangeAsync(() => sheet.Locator(".start-sheet__with-saved button", new() { HasTextString = dinner }).ClickAsync(), submits: true);
        var dishes = sheet.Locator(".start-sheet__with-dish");
        await Expect(dishes).ToHaveCountAsync(2);
        await Expect(dishes.Nth(0)).ToContainTextAsync(veg);
        await Expect(dishes.Nth(1)).ToContainTextAsync(gravy);
        await Expect(sheet.Locator(".start-sheet__with-saved button", new() { HasTextString = dinner })).ToHaveAttributeAsync("aria-pressed", "true");
        await Expect(sheet.Locator("#kg")).ToHaveValueAsync("2");

        // Untick the pumpkin: the vegetables' own pick group, ticked from the recipe's defaults.
        var vegDish = dishes.Filter(new() { HasTextString = veg });
        await Expect(vegDish.Locator($"input[value$=':pumpkin{tag}']")).ToBeCheckedAsync();
        await ChangeAsync(() => vegDish.Locator("label.check-line", new() { HasTextString = $"pumpkin{tag}" }).ClickAsync());

        // Add a side from the recipe picker.
        var picker = sheet.Locator("#with-add");
        await picker.Locator("summary").ClickAsync();
        if (javaScript)
        {
            await picker.Locator("input[type=search]").FillAsync(side);
            await ChangeAsync(() => picker.Locator("label.search-select__option", new() { HasTextString = side }).ClickAsync());
        }
        else
        {
            await picker.Locator("label.search-select__option", new() { HasTextString = side }).ClickAsync();
            await ChangeAsync(() => sheet.Locator("#with-add-go").ClickAsync(), submits: true);
        }

        await Expect(dishes).ToHaveCountAsync(3);
        await Expect(dishes.Nth(2)).ToContainTextAsync(side);
        await Expect(dishes.Filter(new() { HasTextString = veg }).Locator($"input[value$=':pumpkin{tag}']")).Not.ToBeCheckedAsync();
        if (!javaScript) await ChangeAsync(() => sheet.GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync(), submits: true);

        var preview = sheet.Locator("#prep-preview");
        await Expect(preview).ToContainTextAsync("4 dishes, ready together");
        await Expect(preview.Locator(".start-needs h4")).ToHaveCountAsync(4);
        if (javaScript && Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await preview.Locator(".start-needs").ScreenshotAsync(new() { Path = Path.Combine(shots, "start-needs.png") });
        await Expect(preview.Locator(".cook-timeline")).ToContainTextAsync($"Bake the puddings {tag}");
        await Expect(preview.Locator(".cook-timeline")).ToContainTextAsync($"Roast the vegetables {tag}");
        await Expect(sheet.Locator("[role=alert]")).ToHaveCountAsync(0);

        // Removing a dish takes it out again.
        await ChangeAsync(() => dishes.Filter(new() { HasTextString = gravy }).GetByRole(AriaRole.Button, new() { Name = $"Remove {gravy}" }).ClickAsync(), submits: true);
        await Expect(dishes).ToHaveCountAsync(2);
        await Expect(preview).ToContainTextAsync("3 dishes, ready together");

        await sheet.GetByRole(AriaRole.Button, new() { Name = "Start cooking", Exact = true }).ClickAsync();
        if (!javaScript)
        {
            await Expect(page.Locator(".start-confirm h2")).ToHaveTextAsync("Ready to start");
            await Expect(page.Locator(".start-confirm")).ToContainTextAsync(side);
            await page.Locator(".start-confirm button", new() { HasTextString = "Start cooking" }).ClickAsync();
        }

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(page.Url).AbsolutePath;
        await page.GotoAsync(fixture.BaseUrl + session + "/steps");
        var main = page.Locator("main");
        await Expect(main).ToContainTextAsync($"Into the oven {tag}");
        await Expect(main).ToContainTextAsync($"Roast the vegetables {tag}");
        await Expect(main).ToContainTextAsync($"Bake the puddings {tag}");
        await Expect(main).Not.ToContainTextAsync($"Simmer the gravy {tag}");
        await page.GotoAsync(fixture.BaseUrl + session + "/ingredients");
        await Expect(main).ToContainTextAsync($"parsnip{tag}");
        await Expect(main).Not.ToContainTextAsync($"pumpkin{tag}");

        // Nothing was planned, and the cook is finished so it leaves no one "cooking now".
        var sessionId = session["/cook/sessions/".Length..];
        await PostAsync($"v1/cook-sessions/{sessionId}:join", new { });
        await PostAsync($"v1/cook-sessions/{sessionId}:finish", new { });
        await page.Context.CloseAsync();
    }

    private static Task HtmxIdleAsync(IPage page, bool javaScript) => javaScript
        ? page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')")
        : Task.CompletedTask;
}
