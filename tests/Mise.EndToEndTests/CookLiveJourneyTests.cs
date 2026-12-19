using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Live cook mode (ADR-0004, flow-cook-together): two signed-in screens on one session. A change on one reaches
/// the other through the hub and an htmx re-fetch of #cook-live, without a reload; timers count down from the server's end
/// times on both; dismissing an alarm silences every screen; a phone that was offline catches up; the screen is kept awake.</summary>
[Collection(E2eCollection.Name)]
public class CookLiveJourneyTests(E2eFixture fixture)
{
    private const float Live = 3_000;

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Phone(IPage page) => page.Locator(".cook-phone");

    private static Task HtmxIdleAsync(IPage page) =>
        page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')");

    /// <summary>"Live cook {tag}": five steps, the second with a 5 minute timer; started now by Ashley without
    /// JavaScript. Returns the recipe id and the session's address.</summary>
    private async Task<(string RecipeId, string Session)> StartAsync()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Live cook {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "500 g beef mince\n400 g spaghetti");
        await StepsUi.FillAsync(page, "Brown the mince.", "Simmer the sauce.", "Stir in the basil.", "Taste and season.", "Cook the spaghetti.");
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
        return (id, session);
    }

    /// <summary>Opens the session with JavaScript and waits until the page is watching it (cook-live.js marks
    /// #cook-live data-watching once the hub has accepted Watch).</summary>
    private async Task<IPage> OpenAsync(string session, string query, string user, bool desktop = false)
    {
        var page = await fixture.SignInAsync(user, width: desktop ? 1280 : 390, height: desktop ? 800 : 844);
        await page.GotoAsync(fixture.BaseUrl + session + query);
        await WatchingAsync(page);
        return page;
    }

    private static Task WatchingAsync(IPage page) =>
        page.WaitForFunctionAsync("() => document.documentElement.dataset.cookWatching === 'true'", null, new() { Timeout = 10_000 });

    /// <summary>Sets a marker on the page's window; it survives an htmx swap and is lost on a reload.</summary>
    private static Task MarkAsync(IPage page) => page.EvaluateAsync("() => { window.__marker = 'still here'; }");

    private static async Task AssertNotReloadedAsync(IPage page, string url)
    {
        Assert.Equal(url, page.Url);
        Assert.Equal("still here", await page.EvaluateAsync<string?>("() => window.__marker ?? null"));
    }

    [Fact]
    public async Task A_claim_shows_on_the_other_phone_without_a_reload()
    {
        var (_, session) = await StartAsync();
        var a = await OpenAsync(session, "/steps", "ashley");
        var b = await OpenAsync(session, "?step=5", "bailey-live");
        var url = a.Url;
        await MarkAsync(a);

        await Phone(b).Locator("#claim-5").ClickAsync();
        await Expect(Phone(b).Locator(".step__claim")).ToContainTextAsync("You're on this");

        var item = a.Locator("ol.steplist > li").Nth(4);
        await Expect(item).ToContainTextAsync(new Regex(" is on this"), new() { Timeout = Live });
        await AssertNotReloadedAsync(a, url);
    }

    [Fact]
    public async Task A_tick_and_a_completed_step_reach_the_desktop()
    {
        var (_, session) = await StartAsync();
        var desk = await OpenAsync(session, "?step=1", "ashley", desktop: true);
        var phone = await OpenAsync(session, "?step=1", "bailey-live");
        var url = desk.Url;
        await MarkAsync(desk);
        await Expect(desk.Locator("#d-tick-0")).ToHaveAttributeAsync("aria-checked", "false");

        await Phone(phone).Locator("#tick-0").ClickAsync();
        await Expect(desk.Locator("#d-tick-0")).ToHaveAttributeAsync("aria-checked", "true", new() { Timeout = Live });

        await phone.Locator("nav.cook-nav #next").ClickAsync();
        await Expect(Phone(phone).Locator(".step__count")).ToHaveTextAsync("Step 2 of 5");
        await Expect(desk.Locator(".cook-board__steps .progress span.is-done")).ToHaveCountAsync(1, new() { Timeout = Live });
        await Expect(desk.Locator(".cook-current .step__claim")).ToContainTextAsync("Done by ");
        await AssertNotReloadedAsync(desk, url);
    }

    [Fact]
    public async Task A_timer_counts_down_on_both_screens()
    {
        var (_, session) = await StartAsync();
        var a = await OpenAsync(session, "?step=2", "ashley");
        var b = await OpenAsync(session, "?step=2", "bailey-live");

        await Phone(a).Locator("#timer-2").ClickAsync();
        await Expect(Phone(a).Locator("#timer-2")).ToHaveTextAsync("Pause");

        var time = Phone(b).Locator(".cook-timer .timer__time");
        await Expect(Phone(b).Locator(".cook-timer")).ToHaveClassAsync(new Regex("timer--running"), new() { Timeout = Live });
        var first = await time.TextContentAsync();
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        var second = await time.TextContentAsync();
        Assert.Matches(@"^[45]:\d\d$", second!);
        Assert.NotEqual(first, second);

        // The label is read out in step with it.
        await Expect(Phone(b).Locator(".cook-timer")).ToHaveAttributeAsync("aria-label", new Regex(@"^Simmer the sauce, 4 minutes( \d+ seconds?)? left$"));
    }

    [Fact]
    public async Task Stop_alarm_silences_every_screen()
    {
        var (_, session) = await StartAsync();
        var a = await OpenAsync(session, "", "ashley", desktop: true);
        var b = await OpenAsync(session, "", "bailey-live", desktop: true);

        var aside = a.Locator(".cook-board__aside");
        await aside.Locator("#d-add-timer").ClickAsync();
        await aside.Locator("#d-timer-label").FillAsync("Garlic bread");
        await aside.Locator("#d-timer-minutes").FillAsync("1");
        await aside.Locator("#d-timer-add").ClickAsync();
        await Expect(b.Locator(".cook-board__aside .timer--running", new() { HasTextString = "Garlic bread" })).ToHaveCountAsync(1, new() { Timeout = Live });

        // It runs out on both screens by itself.
        var long_ = new LocatorAssertionsToHaveCountOptions { Timeout = 75_000 };
        await Expect(a.Locator(".cook-board__aside .timer--done", new() { HasTextString = "Garlic bread" })).ToHaveCountAsync(1, long_);
        await Expect(b.Locator(".cook-board__aside .timer--done", new() { HasTextString = "Garlic bread" })).ToHaveCountAsync(1, long_);
        await HtmxIdleAsync(a);

        // "Add a timer" makes a kitchen timer: its alarm is dismissed.
        await aside.GetByRole(AriaRole.Button, new() { Name = "Dismiss Garlic bread" }).ClickAsync();
        await Expect(a.Locator(".timer--done")).ToHaveCountAsync(0);
        await Expect(b.Locator(".timer--done")).ToHaveCountAsync(0, new() { Timeout = Live });
    }

    [Fact]
    public async Task A_phone_that_was_offline_catches_up_when_it_reconnects()
    {
        var (_, session) = await StartAsync();
        var a = await OpenAsync(session, "?step=1", "ashley");
        var b = await OpenAsync(session, "/steps", "bailey-live");
        var url = b.Url;
        await MarkAsync(b);

        await b.Context.SetOfflineAsync(true);
        await a.Locator("nav.cook-nav #next").ClickAsync();
        await Expect(Phone(a).Locator(".step__count")).ToHaveTextAsync("Step 2 of 5");
        await b.Context.SetOfflineAsync(false);

        await Expect(b.Locator("ol.steplist > li").Nth(0)).ToHaveClassAsync(new Regex("steplist__item--done"), new() { Timeout = 35_000 });
        await AssertNotReloadedAsync(b, url);
    }

    [Fact]
    public async Task The_live_chip_counts_the_cooks()
    {
        var (_, session) = await StartAsync();
        var desk = await OpenAsync(session, "", "ashley", desktop: true);
        await Expect(desk.Locator(".cook-toolbar .live")).ToContainTextAsync("Live · 1 cooking");

        // Claiming a step joins Bailey (Call 5), and the desk counts two without a reload.
        var phone = await OpenAsync(session, "?step=3", "bailey-live");
        await Phone(phone).Locator("#claim-3").ClickAsync();
        await Expect(desk.Locator(".cook-toolbar .live")).ToContainTextAsync("Live · 2 cooking", new() { Timeout = Live });
    }

    [Fact]
    public async Task Wake_lock_is_requested()
    {
        var (_, session) = await StartAsync();
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.Context.AddInitScriptAsync(@"(() => {
            window.__wakeLocks = 0;
            Object.defineProperty(navigator, 'wakeLock', { configurable: true, value: { request: function (type) {
                window.__wakeLocks++; window.__wakeLockType = type;
                return Promise.resolve({ addEventListener: function () {}, release: function () { return Promise.resolve(); } });
            } } });
        })()");

        await page.GotoAsync(fixture.BaseUrl + session);

        await page.WaitForFunctionAsync("() => window.__wakeLocks > 0");
        Assert.Equal("screen", await page.EvaluateAsync<string>("() => window.__wakeLockType"));
    }

    [Fact]
    public async Task Roast_timeline_still_chimes()
    {
        var (id, _) = await StartAsync();
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        var errors = new List<string>();
        page.PageError += (_, e) => errors.Add(e);

        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now");

        await page.WaitForFunctionAsync("() => window.miseCook && typeof window.miseCook.chime === 'function' && typeof window.miseCook.keepAwake === 'function'");
        Assert.Empty(errors);
    }
}
