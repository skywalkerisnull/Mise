using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Kitchen timers ("Pasta, 10 minutes"): on the Cook tab and in cook mode. The server keeps when each ends, so a
/// timer keeps counting through a reload and on every screen; the hub tells the other screens; a timer that runs out
/// rings with "Pasta is done", Dismiss and +1 min; and without JavaScript every button is a form post. The timers are
/// the household's and other tests make them too, so each test names its own with a tag and dismisses it.</summary>
[Collection(E2eCollection.Name)]
public class KitchenTimerJourneyTests(E2eFixture fixture)
{
    private const float Live = 3_000;

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Timers(IPage page) => page.Locator("#kitchen-timers");

    private static ILocator Row(IPage page, string label) => Timers(page).Locator(".kt-timer", new() { HasTextString = label });

    private static Task HtmxIdleAsync(IPage page) =>
        page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')");

    /// <summary>The Cook tab, waiting until kitchen-timers.js is watching the hub.</summary>
    private async Task<IPage> CookTabAsync(string user, bool phone = false)
    {
        var page = await fixture.SignInAsync(user, width: phone ? 390 : 1280, height: phone ? 844 : 800);
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        await page.WaitForFunctionAsync("() => document.documentElement.dataset.kitchenWatching === 'true'", null, new() { Timeout = 10_000 });
        return page;
    }

    /// <summary>Opens "Add a timer" on the Cook tab and names the timer.</summary>
    private static async Task NameAsync(IPage page, string label)
    {
        await Timers(page).Locator("#add-timer").ClickAsync();
        await Timers(page).Locator("#timer-label").FillAsync(label);
    }

    private static async Task DismissAsync(IPage page, string label)
    {
        await HtmxIdleAsync(page);
        await Timers(page).GetByRole(AriaRole.Button, new() { Name = $"Dismiss {label}" }).ClickAsync();
        await Expect(Timers(page).Locator("[data-kt-id]", new() { HasTextString = label })).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Pasta_for_ten_minutes_counts_down_and_keeps_counting_after_a_reload()
    {
        var page = await CookTabAsync("ashley", phone: true);
        var pasta = $"Pasta {Tag()}";

        await NameAsync(page, pasta);
        await Timers(page).Locator("#timer-preset-10").ClickAsync();

        var row = Row(page, pasta);
        await Expect(row).ToHaveClassAsync(new Regex("timer--running"));
        var time = row.Locator(".timer__time");
        await Expect(time).ToHaveTextAsync(new Regex(@"^(10:00|9:5\d)$"));
        await Expect(row.Locator(".kt-when")).ToHaveTextAsync(new Regex(@"^Ends \d{1,2}:\d\d [ap]m$"));
        var first = await time.TextContentAsync();
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Assert.NotEqual(first, await time.TextContentAsync());
        await Expect(row).ToHaveAttributeAsync("aria-label", new Regex($@"^{pasta}, 9 minutes( \d+ seconds?)? left$"));
        Assert.Matches(@"^9:5\d " + pasta + " · ", await page.TitleAsync());

        // The Cook tab in the tab bar says a timer is running.
        await Expect(page.Locator("nav.tabbar a[href='/cook'] .count--timer")).ToBeVisibleAsync();

        await page.ReloadAsync();
        await Expect(Row(page, pasta).Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^9:[45]\d$"));
        await Expect(Row(page, pasta)).ToHaveClassAsync(new Regex("timer--running"));
        await Expect(page.Locator("nav.tabbar a[href='/cook'] .count--timer")).ToBeVisibleAsync();

        await DismissAsync(page, pasta);
    }

    [Fact]
    public async Task A_phone_whose_clock_is_five_minutes_fast_still_counts_from_the_servers_clock()
    {
        var page = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await page.Context.AddInitScriptAsync("(() => { const real = Date.now; Date.now = () => real() + 300000; })()");
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        var pasta = $"Pasta {Tag()}";

        await NameAsync(page, pasta);
        await Timers(page).Locator("#timer-preset-10").ClickAsync();

        var time = Row(page, pasta).Locator(".timer__time");
        await Expect(time).ToHaveTextAsync(new Regex(@"^(10:00|9:5\d)$"));
        await Task.Delay(1200, TestContext.Current.CancellationToken);
        await Expect(time).ToHaveTextAsync(new Regex(@"^9:5\d$"));

        await DismissAsync(page, pasta);
    }

    [Fact]
    public async Task Another_screen_sees_a_new_timer_through_the_hub()
    {
        var a = await CookTabAsync("ashley");
        var b = await CookTabAsync("bailey-kitchen", phone: true);
        await b.EvaluateAsync("() => { window.__marker = 'still here'; }");
        var pasta = $"Pasta {Tag()}";

        await NameAsync(a, pasta);
        await Timers(a).Locator("#timer-preset-10").ClickAsync();
        await Expect(Row(a, pasta)).ToHaveCountAsync(1);

        await Expect(Row(b, pasta)).ToHaveCountAsync(1, new() { Timeout = Live });
        await Expect(Row(b, pasta).Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^(10:00|9:5\d)$"));
        Assert.Equal("still here", await b.EvaluateAsync<string?>("() => window.__marker ?? null"));

        // Pausing on one pauses it on the other.
        await Row(b, pasta).GetByRole(AriaRole.Button, new() { Name = $"Pause {pasta}" }).ClickAsync();
        await Expect(Row(a, pasta)).ToHaveClassAsync(new Regex("timer--paused"), new() { Timeout = Live });

        await DismissAsync(a, pasta);
        await Expect(Row(b, pasta)).ToHaveCountAsync(0, new() { Timeout = Live });
    }

    [Fact]
    public async Task A_timer_that_runs_out_rings_says_it_is_done_and_can_be_dismissed()
    {
        var page = await CookTabAsync("ashley", phone: true);
        await page.EvaluateAsync("() => { window.__chimes = 0; window.miseCook.chime = function () { window.__chimes++; }; }");
        var eggs = $"Eggs {Tag()}";

        await NameAsync(page, eggs);
        await Timers(page).Locator("#timer-time").FillAsync("0:01");
        await Timers(page).Locator("#timer-add").ClickAsync();

        var alarm = Timers(page).Locator("section.kt-alarm[role=alert]", new() { HasTextString = eggs });
        await Expect(alarm).ToBeVisibleAsync(new() { Timeout = 10_000 });
        await Expect(alarm.Locator("h2")).ToHaveTextAsync($"{eggs} is done");
        await page.WaitForFunctionAsync("() => window.__chimes > 0");
        Assert.StartsWith($"{eggs} is done! · ", await page.TitleAsync());

        // +1 min runs it again for a minute.
        await HtmxIdleAsync(page);
        await alarm.GetByRole(AriaRole.Button, new() { Name = "+1 min" }).ClickAsync();
        await Expect(Row(page, eggs)).ToHaveClassAsync(new Regex("timer--running"));
        await Expect(Row(page, eggs).Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^(1:00|0:5\d)$"));

        await DismissAsync(page, eggs);
        Assert.DoesNotContain(eggs, await page.TitleAsync());
    }

    [Fact]
    public async Task Without_javascript_every_button_is_a_form_post()
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        var rice = $"Rice {Tag()}";

        await NameAsync(page, rice);
        await Timers(page).Locator("#timer-minutes").FillAsync("12");
        await Timers(page).Locator("#timer-add").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/cook");

        var row = Row(page, rice);
        await Expect(row).ToHaveClassAsync(new Regex("timer--running"));
        await Expect(row.Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^(12:00|11:5\d)$"));
        await Expect(row.Locator(".kt-when")).ToHaveTextAsync(new Regex(@"^Ends \d{1,2}:\d\d [ap]m$"));

        await row.GetByRole(AriaRole.Button, new() { Name = $"Pause {rice}" }).ClickAsync();
        await Expect(Row(page, rice)).ToHaveClassAsync(new Regex("timer--paused"));
        await Expect(Row(page, rice).Locator(".kt-when")).ToHaveTextAsync("Paused");

        await Row(page, rice).GetByRole(AriaRole.Button, new() { Name = $"Add a minute to {rice}" }).ClickAsync();
        await Expect(Row(page, rice).Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^1[23]:\d\d$"));

        await Row(page, rice).GetByRole(AriaRole.Button, new() { Name = $"Resume {rice}" }).ClickAsync();
        await Expect(Row(page, rice)).ToHaveClassAsync(new Regex("timer--running"));

        // A time that can't be read is said so, and nothing is made.
        await NameAsync(page, $"{rice} again");
        await Timers(page).Locator("#timer-time").FillAsync("soon");
        await Timers(page).Locator("#timer-add").ClickAsync();
        await Expect(Timers(page).Locator(".alert")).ToContainTextAsync("Type the time as minutes");

        await DismissAsync(page, rice);
    }

    /// <summary>A recipe whose second step, "Cook the spaghetti", takes 10 minutes; started now by Ashley without
    /// JavaScript. Returns the session's address.</summary>
    private async Task<string> StartSessionAsync()
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"Timer cook {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", "400 g spaghetti");
        await StepsUi.FillAsync(page, "Boil the water.", "Cook the spaghetti, stirring now and then.", "Drain it.");
        await StepsUi.Timer(page, 2).ClickAsync();
        await page.Locator("#steps-editor li.steps-editor__row:nth-child(2) .segmented--radios label", new() { HasTextString = "Fixed" }).ClickAsync();
        await page.FillAsync("#step-2-minutes", "10");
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

    [Fact]
    public async Task In_cook_mode_time_the_step_and_the_desktop_sees_it()
    {
        var session = await StartSessionAsync();
        var phone = await fixture.SignInAsync("ashley", width: 390, height: 844);
        await phone.GotoAsync(fixture.BaseUrl + session + "?step=2");
        var desk = await fixture.SignInAsync("bailey-kitchen", width: 1280, height: 800);
        await desk.GotoAsync(fixture.BaseUrl + session + "?step=1");
        await desk.WaitForFunctionAsync("() => document.documentElement.dataset.kitchenWatching === 'true'", null, new() { Timeout = 10_000 });

        var strip = phone.Locator("#cook-live .kt-strip");
        await strip.Locator("#add-timer").ClickAsync();
        await Expect(strip.Locator("#timer-step")).ToHaveTextAsync("Time step 2 · 10 min");
        await strip.Locator("#timer-step").ClickAsync();

        var chip = phone.Locator("#cook-live .kt-strip .kt-chip", new() { HasTextString = "Cook the spaghetti" });
        await Expect(chip).ToHaveClassAsync(new Regex("timer--running"));
        await Expect(chip.Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^(10:00|9:5\d)$"));

        var aside = desk.Locator(".cook-board__aside .kt-timer", new() { HasTextString = "Cook the spaghetti" });
        await Expect(aside).ToHaveCountAsync(1, new() { Timeout = Live });
        await Expect(aside.Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^(10:00|9:5\d)$"));

        // +1 min from the desk reaches the phone.
        await aside.GetByRole(AriaRole.Button, new() { Name = "Add a minute to Cook the spaghetti" }).ClickAsync();
        await Expect(chip.Locator(".timer__time")).ToHaveTextAsync(new Regex(@"^(11:00|10:5\d)$"), new() { Timeout = Live });

        await HtmxIdleAsync(phone);
        await chip.GetByRole(AriaRole.Button, new() { Name = "Dismiss Cook the spaghetti" }).ClickAsync();
        await Expect(aside).ToHaveCountAsync(0, new() { Timeout = Live });
    }
}
