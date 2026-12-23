using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>The start sheet (m-start-cooking, m-start-roast, d-start-cooking): over the recipe page with htmx, and as
/// the /recipes/{id}/prep page without JavaScript.</summary>
[Collection(E2eCollection.Name)]
public class StartCookingJourneyTests(E2eFixture fixture)
{
    private const string SeededRibEye = "Beef: rolled rib eye / scotch fillet roast";

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Sheet(IPage page) => page.Locator("dialog#start-panel[open]");

    private static string RecipeId(IPage page) => new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];

    private static async Task SetRuleAsync(IPage page, int step, string rule, string? stage = null, int? minutes = null)
    {
        var row = page.Locator($"#steps-editor li.steps-editor__row:nth-child({step})");
        await StepsUi.Timer(page, step).ClickAsync();
        await row.Locator(".segmented--radios label", new() { HasTextRegex = new Regex($"^{rule}$") }).ClickAsync();
        if (stage is not null) await page.Locator($"#step-{step}-stage").SelectOptionAsync(new SelectOptionValue { Label = stage });
        if (minutes is { } m) await page.FillAsync($"#step-{step}-minutes", m.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await row.Locator("[data-close-details]").ClickAsync();
    }

    /// <summary>"Roast {tag}" on the seeded rib eye guide: bench / season / oven / rest. Returns its id.</summary>
    private async Task<(string Id, string Title)> CreateRoastAsync()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Roast {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "6");
        await page.Locator("#roast").SelectOptionAsync(new SelectOptionValue { Label = SeededRibEye });
        await StepsUi.FillAsync(page, "Out of the fridge.", "Season it all over.", "Into the oven.", "Out to rest.");
        await SetRuleAsync(page, 1, "Roast guide", stage: "Bench");
        await SetRuleAsync(page, 3, "Roast guide", stage: "In the oven");
        await SetRuleAsync(page, 4, "Roast guide", stage: "Resting");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var id = RecipeId(page);
        await page.Context.CloseAsync();
        return (id, title);
    }

    /// <summary>"Bolognese {tag}", serves 4, with fixed 8 and 45 minute steps.</summary>
    private async Task<string> CreateBologneseAsync()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", $"Bolognese {Tag()}");
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "500 g beef mince\n400 g spaghetti");
        await StepsUi.FillAsync(page, "Dice the onion.", "Soften the vegetables.", "Simmer.");
        await SetRuleAsync(page, 2, "Fixed", minutes: 8);
        await SetRuleAsync(page, 3, "Fixed", minutes: 45);
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator(".method")).ToBeVisibleAsync();
        var id = RecipeId(page);
        await page.Context.CloseAsync();
        return id;
    }

    /// <summary>A parent "Cook {tag}" who eats one portion. Returns the name.</summary>
    private async Task<string> CreatePersonAsync()
    {
        var name = $"Cook {Tag()}";
        var admin = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await admin.GotoAsync(fixture.BaseUrl + "/people/new");
        var panel = admin.Locator("dialog[open].panel-dialog");
        await panel.Locator("#p-name").FillAsync(name);
        await panel.Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Parent$") }).ClickAsync();
        await panel.Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^1$") }).ClickAsync();
        await panel.GetByRole(AriaRole.Button, new() { Name = "Save person" }).ClickAsync();
        await admin.WaitForURLAsync(fixture.BaseUrl + "/people");
        await admin.Context.CloseAsync();
        return name;
    }

    /// <summary>Presses a key in the start sheet and waits until htmx has swapped the form for its re-render.</summary>
    private static async Task PressAndAwaitSwapAsync(IPage page, string key)
    {
        await page.EvaluateAsync("() => document.querySelector('dialog#start-panel form.start-sheet').dataset.stale = '1'");
        await page.Keyboard.PressAsync(key);
        await Expect(Sheet(page).Locator("form.start-sheet:not([data-stale])")).ToHaveCountAsync(1);
        await HtmxIdleAsync(page);
    }

    /// <summary>
    /// Waits until htmx has no request out and has settled its last swap. htmx wires the triggers of swapped-in
    /// content as a settle task, so a key or click that lands before then changes the field but sends nothing.
    /// </summary>
    private static Task HtmxIdleAsync(IPage page) =>
        page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')");

    [Fact]
    public async Task The_sheet_opens_over_the_recipe_and_retimes_with_htmx()
    {
        var (id, _) = await CreateRoastAsync();
        var page = await fixture.SignInAsync("ashley-start-htmx");
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");

        await page.Locator("aside.recipe__aside a", new() { HasTextString = "Start cooking" }).ClickAsync();
        await Expect(Sheet(page)).ToBeVisibleAsync();
        await HtmxIdleAsync(page);
        Assert.Equal($"/recipes/{id}", new Uri(page.Url).AbsolutePath);
        await Expect(Sheet(page).Locator("#prep-preview")).ToContainTextAsync("Enter the weight to see the timeline and what you'll need.");

        await Sheet(page).Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Rare$") }).ClickAsync();
        await Sheet(page).Locator("#kg").FillAsync("3");
        var preview = Sheet(page).Locator("#prep-preview");
        await Expect(preview).ToContainTextAsync("Into the oven at 200 °C");
        await Expect(preview).ToContainTextAsync("1 h 30 min (30 min per kg × 3 kg)");
        await Expect(preview).ToContainTextAsync("Probe 60 °C in the centre");
        Assert.Equal($"/recipes/{id}", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task The_sheet_works_without_javascript()
    {
        var (id, title) = await CreateRoastAsync();
        var page = await fixture.SignInAsync("ashley-start-nojs", javaScript: false);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep");

        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var sheet = Sheet(page);
        await Expect(sheet.Locator("h2")).ToHaveTextAsync("Start cooking");
        await sheet.Locator("#kg").FillAsync("2,6");
        await sheet.Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Rare$") }).ClickAsync();
        await sheet.Locator(".segmented--radios label", new() { HasTextString = "Eat at a set time" }).ClickAsync();
        await sheet.Locator("#serve").FillAsync("18:30");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();

        await page.WaitForURLAsync(u => u.Contains("kg=2%2C6") || u.Contains("kg=2,6"));
        await Expect(Sheet(page).Locator("#kg")).ToHaveValueAsync("2,6");
        await Expect(Sheet(page).Locator("input[name=doneness][value=Rare]")).ToBeCheckedAsync();
        await Expect(Sheet(page).Locator("#prep-preview")).ToContainTextAsync("Your timeline");
        await Expect(Sheet(page).Locator("#prep-preview .cook-timeline li").Last).ToContainTextAsync("6:30 pm");

        // Without JavaScript "Start cooking" confirms first ("Ready to start" posts the session).
        await Sheet(page).Locator("button[name=start][value='1']").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).Query.Contains("start=1"));
        await Expect(page.Locator(".start-confirm h2")).ToHaveTextAsync("Ready to start");
        await Expect(page.Locator(".start-confirm")).ToContainTextAsync("eat 6:30 pm");
    }

    [Fact]
    public async Task Who_is_eating_scales_the_ingredients()
    {
        var id = await CreateBologneseAsync();
        var name = await CreatePersonAsync();

        var page = await fixture.SignInAsync("ashley-start-eaters", javaScript: false);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now&makes=eaters");
        var sheet = Sheet(page);
        var keep = page.Locator("span:not(.avatar)", new() { HasTextRegex = new Regex($"^{Regex.Escape(name)}$") });
        var others = sheet.Locator("label.person-check:has(input[name=eater]:checked)").Filter(new() { HasNot = keep });
        for (var left = await others.CountAsync(); left > 0; left--) await others.First.ClickAsync();
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();
        await Expect(Sheet(page).Locator("#prep-preview .alert b")).ToHaveTextAsync("Ingredients scaled ×0.25");

        await Sheet(page).Locator("#servings").FillAsync("5");
        await Sheet(page).GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();
        await Expect(Sheet(page).Locator("#prep-preview .alert b")).ToHaveTextAsync("Ingredients scaled ×1.25");
        await Expect(Sheet(page).Locator(".start-needs .ing").First).ToHaveTextAsync("625 gbeef mince"); // before starting, at the amount being cooked
        await Expect(Sheet(page)).ToContainTextAsync("You changed it to 5.");
    }

    [Fact]
    public async Task A_bad_weight_is_shown_on_the_field()
    {
        var (id, _) = await CreateRoastAsync();
        var page = await fixture.SignInAsync("ashley-start-badkg", javaScript: false);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep");

        await Sheet(page).Locator("#kg").FillAsync("40");
        await Sheet(page).GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();

        await Expect(Sheet(page).Locator("#kg-error")).ToHaveTextAsync("Weigh it between 0.1 and 15 kg.");
        await Expect(Sheet(page).Locator("#kg")).ToHaveValueAsync("40");
        await Expect(Sheet(page)).Not.ToContainTextAsync("Your timeline");
    }

    [Fact]
    public async Task With_htmx_a_bad_weight_and_the_hints_update_on_the_sheet()
    {
        var (id, _) = await CreateRoastAsync();
        var page = await fixture.SignInAsync("ashley-start-badkg-htmx");
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");
        await page.Locator("aside.recipe__aside a", new() { HasTextString = "Start cooking" }).ClickAsync();
        await Expect(Sheet(page)).ToBeVisibleAsync();
        await HtmxIdleAsync(page);

        // The doneness hint sits outside the preview: it changes with the choice.
        await Expect(Sheet(page).Locator(".field__hint", new() { HasTextString = "for rare" })).ToHaveCountAsync(0);
        await Sheet(page).Locator(".segmented--radios label", new() { HasTextRegex = new Regex("^Rare$") }).ClickAsync();
        await Expect(Sheet(page).Locator(".field__hint", new() { HasTextString = "for rare" })).ToBeVisibleAsync();
        await HtmxIdleAsync(page);

        await Sheet(page).Locator("#kg").FillAsync("40");
        await Expect(Sheet(page).Locator("#kg-error")).ToHaveTextAsync("Weigh it between 0.1 and 15 kg.");
        await Expect(Sheet(page).Locator("#kg")).ToHaveValueAsync("40");
        await Expect(Sheet(page).Locator("#kg")).ToBeFocusedAsync();
        await Expect(Sheet(page)).Not.ToContainTextAsync("Your timeline");
        await HtmxIdleAsync(page);

        await Sheet(page).Locator("#kg").FillAsync("3");
        await Expect(Sheet(page).Locator("#prep-preview")).ToContainTextAsync("Your timeline");
        await Expect(Sheet(page).Locator("#kg-error")).ToHaveCountAsync(0);
        await HtmxIdleAsync(page);

        await Sheet(page).Locator("#servings").FillAsync("9");
        await Sheet(page).Locator("#servings").DispatchEventAsync("change");
        await Expect(Sheet(page)).ToContainTextAsync("You changed it to 9.");
        await Expect(Sheet(page).Locator("a.btn--ghost", new() { HasTextRegex = new Regex("^Reset to \\d+$") })).ToBeVisibleAsync();
        Assert.Equal($"/recipes/{id}", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task Starting_now_pins_the_start_and_survives_a_reload()
    {
        var (id, title) = await CreateRoastAsync();
        var page = await fixture.SignInAsync("ashley-start-now", javaScript: false);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep");

        await Sheet(page).Locator("#kg").FillAsync("3");
        await Sheet(page).Locator(".segmented--radios label", new() { HasTextString = "Start now" }).ClickAsync();
        await Sheet(page).Locator("button[name=start][value='1']").ClickAsync();

        await page.WaitForURLAsync(u => new Uri(u).Query.Contains("started="));
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var confirm = page.Locator(".start-confirm");
        await Expect(confirm.Locator("h2")).ToHaveTextAsync("Ready to start");
        var first = await confirm.Locator("ol.cook-timeline > li .cook-timeline__time").First.TextContentAsync();
        var pinned = page.Url;
        Assert.Equal(1, await confirm.Locator("input[type=hidden][name=started]").CountAsync());

        await page.ReloadAsync();
        Assert.Equal(pinned, page.Url);
        await Expect(page.Locator(".start-confirm ol.cook-timeline > li .cook-timeline__time").First).ToHaveTextAsync(first!.Trim());
    }

    [Fact]
    public async Task With_htmx_focus_stays_on_the_choice_changed_from_the_keyboard()
    {
        // Each change swaps the whole form: the checkbox or radio that changed must keep focus, or the next arrow key
        // or Tab inside the modal dialog starts over from the top.
        var (id, _) = await CreateRoastAsync();
        var name = await CreatePersonAsync();
        var page = await fixture.SignInAsync("ashley-start-focus");
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");
        await page.Locator("aside.recipe__aside a", new() { HasTextString = "Start cooking" }).ClickAsync();
        await Expect(Sheet(page)).ToBeVisibleAsync();
        await HtmxIdleAsync(page);

        // Arrow keys move through the group from the checked radio, wrapping round, and check where they land.
        async Task ArrowThroughAsync(string field)
        {
            var group = Sheet(page).Locator($"input[name={field}]");
            var values = await group.EvaluateAllAsync<string[]>("els => els.map(e => e.value)");
            var at = Array.IndexOf(values, await Sheet(page).Locator($"input[name={field}]:checked").GetAttributeAsync("value"));
            await Sheet(page).Locator($"input[name={field}]:checked").FocusAsync();
            for (var step = 1; step <= Math.Min(2, values.Length - 1); step++)
            {
                var next = Sheet(page).Locator($"input[name={field}][value='{values[(at + step) % values.Length]}']");
                await PressAndAwaitSwapAsync(page, "ArrowRight");
                await Expect(next).ToBeCheckedAsync();
                await Expect(next).ToBeFocusedAsync();
            }
        }
        Assert.True(await Sheet(page).Locator("input[name=doneness]").CountAsync() >= 3);
        await ArrowThroughAsync("doneness");
        await ArrowThroughAsync("when");
        await ArrowThroughAsync("makes"); // to "For who's eating", which shows who's eating

        var personId = await Sheet(page).Locator("label.person-check:has(input[name=eater])", new() { Has = page.Locator("span:not(.avatar)", new() { HasTextRegex = new Regex($"^{Regex.Escape(name)}$") }) })
            .Locator("input[type=checkbox]").GetAttributeAsync("value");
        var box = Sheet(page).Locator($"input[name=eater][value='{personId}']");
        var wasChecked = await box.IsCheckedAsync();
        await box.FocusAsync();
        await PressAndAwaitSwapAsync(page, "Space");
        if (wasChecked) await Expect(box).Not.ToBeCheckedAsync(); else await Expect(box).ToBeCheckedAsync();
        await Expect(box).ToBeFocusedAsync();
    }

    [Fact]
    public async Task The_timeline_says_when_to_turn_the_oven_on_and_off()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", $"Bake {Tag()}");
        await page.FillAsync("#servings", "4");
        await StepsUi.FillAsync(page, "Mix it.", "Bake.");
        await SetRuleAsync(page, 2, "Fixed", minutes: 40);
        await StepsUi.SetHeatAsync(page, 2, "Oven", 180);
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator(".method")).ToContainTextAsync("Oven 180 °C");
        var id = RecipeId(page);

        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=at&serve=23:30");
        var timeline = Sheet(page).Locator(".start-sheet__timeline");
        await Expect(timeline).ToContainTextAsync("10:30 pm");
        await Expect(timeline).ToContainTextAsync("Turn the oven on to 180 °C");
        await Expect(timeline).ToContainTextAsync("Turn the oven off");
        await page.Context.CloseAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_sheet_offers_the_pick_from_these_group_and_cooks_only_whats_ticked(bool javaScript)
    {
        var setup = await fixture.SignInAsync("ashley");
        await setup.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await setup.FillAsync("#title", $"Veg {Tag()}");
        await setup.FillAsync("#servings", "6");
        await setup.FillAsync("textarea#ingredients", "2 tbsp olive oil\n\nPick from Vegetables:\n800 g pumpkin\n? 3 carrots");
        await StepsUi.FillAsync(setup, "Toss.", "Roast.");
        await setup.ClickAsync("button:has-text('Save recipe')");
        await Expect(setup.Locator(".method")).ToBeVisibleAsync();
        var id = RecipeId(setup);
        await setup.Context.CloseAsync();

        var page = await fixture.SignInAsync("ashley-start-picks", javaScript: javaScript);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now");
        var sheet = Sheet(page);
        await Expect(sheet.Locator("fieldset.start-sheet__picks")).ToContainTextAsync("Vegetables");
        await Expect(sheet.Locator("[aria-labelledby=start-eating]")).ToBeHiddenAsync(); // the recipe's amount: who's eating isn't asked
        await Expect(sheet.GetByLabel("Pumpkin", new() { Exact = true })).ToBeCheckedAsync();
        await Expect(sheet.GetByLabel("Carrots", new() { Exact = true })).Not.ToBeCheckedAsync();

        await sheet.GetByLabel("Pumpkin", new() { Exact = true }).UncheckAsync();
        await sheet.GetByLabel("Carrots", new() { Exact = true }).CheckAsync();
        if (javaScript) await HtmxIdleAsync(page);
        else await sheet.GetByRole(AriaRole.Button, new() { Name = "Update the times" }).ClickAsync();
        await Expect(Sheet(page).GetByLabel("Carrots", new() { Exact = true })).ToBeCheckedAsync();
        await Expect(Sheet(page).GetByLabel("Pumpkin", new() { Exact = true })).Not.ToBeCheckedAsync();

        await Sheet(page).Locator("button[name=start][value='1']").ClickAsync();
        if (!javaScript)
        {
            await Expect(page.Locator(".start-confirm h2")).ToHaveTextAsync("Ready to start");
            await page.Locator(".start-confirm button", new() { HasTextString = "Start cooking" }).ClickAsync();
        }

        await page.WaitForURLAsync(u => u.Contains("/cook/sessions/"));
        var session = new Uri(page.Url).AbsolutePath.Split('/')[3];
        await page.GotoAsync($"{fixture.BaseUrl}/cook/sessions/{session}/ingredients");
        await Expect(page.Locator("main, .cook-body").First).ToContainTextAsync("carrots");
        await Expect(page.Locator("main, .cook-body").First).Not.ToContainTextAsync("pumpkin");
        await page.Context.CloseAsync();
    }
}
