using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Cook mode (m-cook-step, m-cook-all, d-cook): claims, ticks, Next, step timers, free timers and all steps, each
/// with htmx (the page swaps #cook-live in place, keeping the address and the focus) and as plain form posts.</summary>
[Collection(E2eCollection.Name)]
public class CookModeJourneyTests(E2eFixture fixture)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Phone(IPage page) => page.Locator(".cook-phone");

    private static Task HtmxIdleAsync(IPage page) =>
        page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')");

    /// <summary>"Cook mode {tag}": three steps, the second with a 5 minute timer; started now by Ashley without
    /// JavaScript. Returns the session's address.</summary>
    private async Task<string> StartAsync()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Cook mode {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "500 g beef mince\n400 g spaghetti");
        await StepsUi.FillAsync(page, "Brown the mince.", "Simmer the sauce.", "Cook the spaghetti.");
        await StepsUi.Timer(page, 2).ClickAsync();
        await page.Locator("#steps-editor li.steps-editor__row:nth-child(2) .segmented--radios label", new() { HasTextString = "Fixed" }).ClickAsync();
        await page.FillAsync("#step-2-minutes", "5");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var id = new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];
        await page.Context.CloseAsync();

        var starter = await fixture.SignInAsync("ashley", javaScript: false);
        await starter.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now&start=1");
        await starter.Locator(".start-confirm").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        await starter.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(starter.Url).AbsolutePath;
        await starter.Context.CloseAsync();
        return session;
    }

    private async Task<IPage> OpenAsync(string session, string query, bool javaScript, string user = "ashley", bool desktop = false)
    {
        var page = await fixture.SignInAsync(user, javaScript: javaScript, width: desktop ? 1280 : 390, height: desktop ? 800 : 844);
        await page.GotoAsync(fixture.BaseUrl + session + query);
        return page;
    }

    /// <summary>With JavaScript the action swapped #cook-live in place: the address is the same and focus is back on the
    /// control that was pressed.</summary>
    private static async Task AssertSwappedAsync(IPage page, string url, string? focusId, bool javaScript)
    {
        if (!javaScript) return;
        await HtmxIdleAsync(page);
        Assert.Equal(url, page.Url);
        if (focusId is not null) await page.WaitForFunctionAsync("id => document.activeElement && document.activeElement.id === id", focusId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Claim_take_over_and_release(bool javaScript)
    {
        var session = await StartAsync();

        // Someone else claims step 1 first.
        var other = await OpenAsync(session, "?step=1", javaScript: false, user: javaScript ? "bailey-claims" : "casey-claims");
        await Phone(other).Locator("#claim-1").ClickAsync();
        await Expect(Phone(other).Locator(".step__claim")).ToContainTextAsync("You're on this");
        await other.Context.CloseAsync();

        var page = await OpenAsync(session, "?step=1", javaScript);
        var claim = Phone(page).Locator("#claim-1");
        await Expect(Phone(page).Locator(".step__claim")).ToContainTextAsync(new Regex(" is on this"));
        await Expect(claim).ToHaveTextAsync("Take over");
        var url = page.Url;

        await claim.ClickAsync();
        await Expect(Phone(page).Locator(".step__claim")).ToContainTextAsync("You're on this");
        await Expect(claim).ToHaveTextAsync("Release step 1");
        await AssertSwappedAsync(page, url, "claim-1", javaScript);

        await claim.ClickAsync();
        await Expect(claim).ToHaveTextAsync("Claim step 1");
        await Expect(Phone(page).Locator(".step__claim")).ToContainTextAsync("Nobody's on this");
        await AssertSwappedAsync(page, url, "claim-1", javaScript);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tick_an_ingredient(bool javaScript)
    {
        var session = await StartAsync();
        var page = await OpenAsync(session, "?step=1", javaScript);
        var url = page.Url;

        var tick = Phone(page).Locator("#tick-0");
        await Expect(Phone(page).Locator(".cook-step-ings h2")).ToHaveTextAsync("For this step");
        await Expect(tick.Locator(".row__title")).ToHaveTextAsync(new Regex(" beef mince$"));
        await Expect(tick).ToHaveAttributeAsync("aria-checked", "false");

        await tick.ClickAsync();
        await Expect(tick).ToHaveAttributeAsync("aria-checked", "true");
        await AssertSwappedAsync(page, url, "tick-0", javaScript);

        // Everyone sees it: the ingredients page counts it.
        await page.GotoAsync(fixture.BaseUrl + session + "/ingredients?step=1");
        await Expect(page.Locator(".cook-ingredients")).ToContainTextAsync("1 of 2 ticked · grouped by step");
        await page.Locator("#tick-0").ClickAsync();
        await Expect(page.Locator("#tick-0")).ToHaveAttributeAsync("aria-checked", "false");
        await Expect(page.Locator(".cook-ingredients")).ToContainTextAsync("0 of 2 ticked");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Next_completes_my_step_and_moves_on(bool javaScript)
    {
        var session = await StartAsync();
        var page = await OpenAsync(session, "", javaScript);
        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 1 of 3");

        await page.Locator("nav.cook-nav #next").ClickAsync();
        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 2 of 3");
        await page.WaitForURLAsync(u => u.EndsWith("?step=2", StringComparison.Ordinal));
        if (javaScript) await page.WaitForFunctionAsync("() => document.activeElement && document.activeElement.id === 'next'");
        await Expect(Phone(page).Locator(".progress span.is-done")).ToHaveCountAsync(1);

        await page.Locator("nav.cook-nav #prev").ClickAsync();
        await Expect(Phone(page).Locator(".step__claim")).ToContainTextAsync("Done by you");
        await Expect(page.Locator("nav.cook-nav a#next")).ToHaveAttributeAsync("href", new Regex(@"\?step=2$"));

        // Undo puts it back.
        await Phone(page).Locator("#claim-1").ClickAsync();
        await Expect(Phone(page).Locator(".step__claim")).ToContainTextAsync("Nobody's on this");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Start_pause_resume_and_reset_a_step_timer(bool javaScript)
    {
        var session = await StartAsync();
        var page = await OpenAsync(session, "?step=2", javaScript);
        var url = page.Url;
        var card = Phone(page).Locator(".cook-timer");
        var button = Phone(page).Locator("#timer-2");
        await Expect(card.Locator(".timer__time")).ToHaveTextAsync("5:00");
        await Expect(button).ToHaveTextAsync("Start");

        await button.ClickAsync();
        await Expect(button).ToHaveTextAsync("Pause");
        await Expect(card).ToHaveClassAsync(new Regex("timer--running"));
        await AssertSwappedAsync(page, url, "timer-2", javaScript);

        await button.ClickAsync();
        await Expect(button).ToHaveTextAsync("Resume");
        await Expect(card).ToHaveClassAsync(new Regex("timer--paused"));

        await button.ClickAsync();
        await Expect(button).ToHaveTextAsync("Pause");

        await Phone(page).Locator("#timer-2-reset").ClickAsync();
        await Expect(button).ToHaveTextAsync("Start");
        await Expect(card.Locator(".timer__time")).ToHaveTextAsync("5:00");
        await AssertSwappedAsync(page, url, null, javaScript);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_a_free_timer_on_desktop(bool javaScript)
    {
        var session = await StartAsync();
        var page = await OpenAsync(session, "", javaScript, desktop: true);
        await Expect(page.Locator(".cook-board > *")).ToHaveCountAsync(3);
        var aside = page.Locator(".cook-board__aside");

        await aside.Locator("#d-add-timer").ClickAsync();
        await aside.Locator("#d-timer-label").FillAsync("Garlic bread");
        await aside.Locator("#d-timer-minutes").FillAsync("12");
        await aside.Locator("#d-timer-add").ClickAsync();

        var timer = aside.Locator(".timer.timer--running", new() { HasTextString = "Garlic bread" });
        await Expect(timer).ToHaveCountAsync(1);
        await Expect(timer.Locator(".timer__time")).ToHaveTextAsync(new Regex("^(12:00|11:5\\d)$"));
        await timer.GetByRole(AriaRole.Button, new() { Name = "Pause Garlic bread" }).ClickAsync();
        await Expect(aside.Locator(".timer.timer--paused", new() { HasTextString = "Garlic bread" })).ToHaveCountAsync(1);

        // It is a kitchen timer, so the household sees it on the Cook tab too until it is dismissed.
        await aside.GetByRole(AriaRole.Button, new() { Name = "Dismiss Garlic bread" }).ClickAsync();
        await Expect(aside.Locator(".timer", new() { HasTextString = "Garlic bread" })).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task All_steps_and_back(bool javaScript)
    {
        var session = await StartAsync();
        var page = await OpenAsync(session, "", javaScript);

        await page.Locator("nav.cook-nav #all-steps").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == session + "/steps");
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync("All steps");
        await Expect(page.Locator("ol.steplist > li")).ToHaveCountAsync(3);
        await Expect(page.Locator("ol.steplist > li").Nth(0)).ToHaveClassAsync(new Regex("steplist__item--current"));

        // Claim step 3 from the list, then go back to step 1.
        await page.Locator("#claim-3").ClickAsync();
        await Expect(page.Locator("#claim-3")).ToHaveTextAsync("Release step 3");
        await page.Locator("#back-to-step").ClickAsync();
        await page.WaitForURLAsync(u => u.EndsWith(session + "?step=1", StringComparison.Ordinal));
        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 1 of 3");
        await Expect(Phone(page).Locator(".progress span.is-claimed")).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_bad_step_number_shows_an_alert(bool javaScript)
    {
        var session = await StartAsync();
        var page = await OpenAsync(session, "?step=1", javaScript);

        if (javaScript)
        {
            // Point the claim form at step 99, as a page from before the recipe lost steps would.
            await page.EvaluateAsync(@"() => {
                const form = document.querySelector('.cook-phone form[action$=""/steps/1/claim""]');
                const url = form.getAttribute('action').replace('/steps/1/', '/steps/99/');
                form.setAttribute('action', url); form.setAttribute('hx-post', url); htmx.process(form);
            }");
            var url = page.Url;
            await Phone(page).Locator("#claim-1").ClickAsync();
            await Expect(page.Locator("#cook-live > .alert--error")).ToHaveTextAsync("There is no step 99.");
            Assert.Equal(url, page.Url);
        }
        else
        {
            var token = await page.Locator(".cook-phone input[name=__RequestVerificationToken]").First.GetAttributeAsync("value");
            var response = await page.Context.APIRequest.PostAsync(fixture.BaseUrl + session + "/steps/99/claim", new()
            {
                Form = page.Context.APIRequest.CreateFormData().Set("__RequestVerificationToken", token!).Set("back", session + "?step=1"),
                MaxRedirects = 0,
            });
            Assert.Equal(303, response.Status);
            await page.GotoAsync(fixture.BaseUrl + response.Headers["location"]);
            await Expect(page.Locator("#cook-live > .alert--error")).ToHaveTextAsync("There is no step 99.");
        }

        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 1 of 3");
    }
}
