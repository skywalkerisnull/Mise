using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Finishing a cook session (m-cook-finished, flow-cook-together): Next through every step, then "Done" marks
/// tonight's dinner cooked and freezes the extra; the other cook's screen turns into the summary; a child finishes
/// without freezing; and a roast's timeline opens inside cook mode (m-roast-timeline). With htmx and as plain form posts.</summary>
[Collection(E2eCollection.Name)]
public class CookFinishJourneyTests(E2eFixture fixture) : IAsyncLifetime
{
    // Dinners planned tonight by this test, taken off again afterwards: left there, a later test's dinner tonight
    // starts with nobody eating (the others have everyone) and buys nothing.
    private readonly List<string> plannedTonight = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (plannedTonight.Count == 0) return;
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        foreach (var title in plannedTonight) await PlanUi.RemoveAsync(page, fixture.BaseUrl, PlanUi.Today(), title);
        await page.Context.CloseAsync();
        GC.SuppressFinalize(this);
    }

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private static ILocator Phone(IPage page) => page.Locator(".cook-phone");

    private static Task HtmxIdleAsync(IPage page) =>
        page.WaitForFunctionAsync("() => !document.querySelector('.htmx-request, .htmx-swapping, .htmx-settling')");

    /// <summary>A three step recipe "{prefix} {tag}" serving 4. Returns its id and title.</summary>
    private async Task<(string Id, string Title)> CreateRecipeAsync(string prefix, bool roast = false)
    {
        var page = await fixture.SignInAsync("ashley");
        var title = $"{prefix} {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", roast ? "2 kg rolled rib eye\n1 tbsp olive oil" : "500 g beef mince\n400 g spaghetti");
        await StepsUi.FillAsync(page, "Brown the mince.", "Simmer the sauce.", "Cook the spaghetti.");
        if (roast) await page.Locator("#roast").SelectOptionAsync(new SelectOptionValue { Label = "Beef: rolled rib eye / scotch fillet roast" });
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        var id = new Uri(page.Url).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[1];
        await page.Context.CloseAsync();
        return (id, title);
    }

    /// <summary>Plans the recipe for dinner tonight, serving <paramref name="servings"/> + <paramref name="extra"/> to
    /// freeze, then starts it from the Cook tab's "Start cooking" (its start sheet's address, confirmed without
    /// JavaScript). Returns the session's address.</summary>
    private async Task<string> PlanAndStartTonightAsync(string id, string title, int servings, int extra)
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        var today = PlanUi.Today();
        var week = PlanUi.WeekOf(today);
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{week}/add?date={today}&slot=3&kind=recipe&q={Uri.EscapeDataString(title)}");
        var panel = PlanUi.Panel(page);
        await panel.Locator("label.row", new() { HasText = title }).First.ClickAsync();
        await panel.Locator("#add-servings").FillAsync(servings.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await panel.Locator("#add-extra").FillAsync(extra.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await panel.Locator("button[name=mode][value=plan]").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == $"/plan/{week}");
        plannedTonight.Add(title);

        await page.GotoAsync(fixture.BaseUrl + "/cook");
        var href = await page.Locator($".tonight a[href^='/recipes/{id}/prep?entry=']").GetAttributeAsync("href");
        await page.GotoAsync(fixture.BaseUrl + href + "&when=now&start=1");
        await page.Locator(".start-confirm").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(page.Url).AbsolutePath;
        await page.Context.CloseAsync();
        return session;
    }

    /// <summary>Starts the recipe alone, now, without JavaScript (extra query fields such as <c>kg=2</c> or
    /// <c>extra=2</c> go on the sheet's address). Returns the session's address.</summary>
    private async Task<string> StartAsync(string id, string query = "")
    {
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now{query}&start=1");
        await page.Locator(".start-confirm").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(page.Url).AbsolutePath;
        await page.Context.CloseAsync();
        return session;
    }

    private async Task<IPage> OpenAsync(string session, string query, bool javaScript, string user = "ashley")
    {
        var page = await fixture.SignInAsync(user, javaScript: javaScript, width: 390, height: 844);
        await page.GotoAsync(fixture.BaseUrl + session + query);
        return page;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Finishing_a_planned_meal_marks_it_cooked_and_fills_the_freezer(bool javaScript)
    {
        var (id, title) = await CreateRecipeAsync("Finish bolognese");
        var session = await PlanAndStartTonightAsync(id, title, servings: 5, extra: 4);
        var page = await OpenAsync(session, "", javaScript);

        // Next through every step: the last reads "Done" and goes to the finish screen.
        for (var n = 1; n <= 3; n++)
        {
            await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync($"Step {n} of 3");
            await Expect(page.Locator("nav.cook-nav #next")).ToHaveTextAsync(n == 3 ? "Done" : "Next");
            await page.Locator("nav.cook-nav #next").ClickAsync();
        }

        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == session + "/finish");
        await Expect(page.Locator("h2.t-display")).ToHaveTextAsync("Dinner's ready");
        await Expect(page.Locator(".cook-finish__head p.muted")).ToHaveTextAsync(new Regex(@"^All 3 steps done by .+\. 5 to eat, 4 portions to freeze\.$"));
        await Expect(page.Locator("input[name=cooked]")).ToBeCheckedAsync();
        await Expect(page.Locator(".k-freezer h3")).ToHaveTextAsync("4 extra portions to the freezer");
        await Expect(page.Locator(".k-freezer")).ToContainTextAsync($"New batch: {title}, frozen today");
        await Expect(page.Locator("input[name=freeze]")).ToBeCheckedAsync();
        if (javaScript) await HtmxIdleAsync(page);
        await page.Locator("#freeze-each").FillAsync("2");
        await page.Locator("#freeze-part").FillAsync("Just the ragu");
        await page.Locator("textarea#note").FillAsync("Sam asked for seconds");
        await page.Locator("button#finish").ClickAsync();

        // Straight to the Cook tab, which says so. The read-only summary is still at the session's address.
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/cook");
        await Expect(page.Locator("#cook-finished")).ToHaveTextAsync($"{title} is finished. It's marked as cooked on the plan. The extra is in the freezer.");
        await Expect(page.Locator(".cook-now", new() { HasTextString = title })).ToHaveCountAsync(0);
        await page.GotoAsync(fixture.BaseUrl + session + "/finish");
        await Expect(page.Locator("#cook-live")).ToHaveAttributeAsync("data-state", "finished");
        await Expect(page.Locator(".cook-finish-body")).ToContainTextAsync("Frozen: 4 portions (2 containers of 2) · Just the ragu");
        await Expect(page.Locator(".cook-finish__note")).ToHaveTextAsync("Sam asked for seconds");
        await Expect(page.Locator("form")).ToHaveCountAsync(0);
        Assert.Equal(session + "/finish", new Uri(page.Url).AbsolutePath);
        await Expect(page.Locator("a#back-to-cook")).ToHaveTextAsync("Back to Cook");

        // The freezer has the batch, and the plan shows tonight's dinner was had.
        await page.GotoAsync($"{fixture.BaseUrl}/freezer");
        await Expect(page.Locator(".freezer-item", new() { HasText = title }).Locator(".item-amount")).ToHaveTextAsync("4 portions");
        var today = PlanUi.Today();
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(today)}/day/{today}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasTextString = title }).Locator(".chip--success")).ToHaveTextAsync("Had it");

        // Its button goes back to the Cook tab, where it is no longer cooking now.
        await page.GotoAsync(fixture.BaseUrl + session + "/finish");
        await page.Locator("a#back-to-cook").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/cook");
        await Expect(page.Locator(".cook-now", new() { HasTextString = title })).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_last_step_finishes_an_ordinary_dinner_in_one_press(bool javaScript)
    {
        var (id, title) = await CreateRecipeAsync("Finish once");
        var session = await PlanAndStartTonightAsync(id, title, servings: 4, extra: 0);
        var page = await OpenAsync(session, "", javaScript);
        await page.Locator("nav.cook-nav #next").ClickAsync();
        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 2 of 3");
        if (javaScript)
        {
            // A double tap on Next stops at the last step: its second tap lands where "Finish" now is.
            await HtmxIdleAsync(page);
            await page.EvaluateAsync("""
                () => document.addEventListener('htmx:afterSettle', () => document.querySelector('nav.cook-nav #next').click(), { once: true })
                """);
        }

        await page.Locator("nav.cook-nav #next").ClickAsync();
        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 3 of 3");
        await Expect(page.Locator("nav.cook-nav #next")).ToHaveTextAsync("Finish");
        await Expect(Phone(page).Locator("a#note-first")).ToBeVisibleAsync();
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots && javaScript)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "cook-finish-once.png") });
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Assert.Equal(session, new Uri(page.Url).AbsolutePath);

        await page.Locator("nav.cook-nav #next").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == "/cook");
        await Expect(page.Locator("#cook-finished")).ToHaveTextAsync($"{title} is finished. It's marked as cooked on the plan.");
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } after && javaScript)
            await page.ScreenshotAsync(new() { Path = Path.Combine(after, "cook-finished.png") });
        var today = PlanUi.Today();
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(today)}/day/{today}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry.planned", new() { HasTextString = title }).Locator(".chip--success")).ToHaveTextAsync("Had it");
    }

    [Fact]
    public async Task The_other_cook_sees_dinners_ready()
    {
        var (id, title) = await CreateRecipeAsync("Finish together");
        var session = await PlanAndStartTonightAsync(id, title, servings: 4, extra: 0);
        var watcher = await OpenAsync(session, "?step=2", javaScript: true);
        await watcher.WaitForFunctionAsync("() => document.documentElement.dataset.cookWatching === 'true'", null, new() { Timeout = 10_000 });

        var finisher = await OpenAsync(session, "/finish", javaScript: true, user: "bailey-finish");
        await Expect(finisher.Locator("h2.t-display")).ToHaveTextAsync("Dinner's ready");
        await Expect(finisher.Locator(".k-freezer")).ToHaveCountAsync(0);
        await HtmxIdleAsync(finisher);
        await finisher.Locator("button#finish").ClickAsync();
        await Expect(finisher.Locator("#cook-finished")).ToBeVisibleAsync();

        // The other phone swaps to the summary without a reload, and stops watching.
        await Expect(watcher.Locator("#cook-live")).ToHaveAttributeAsync("data-state", "finished", new() { Timeout = 5_000 });
        await Expect(watcher.Locator("h2.t-display")).ToHaveTextAsync("Dinner's ready");
        await Expect(watcher.Locator(".cook-finish__head p.muted")).ToHaveTextAsync("0 of 3 steps done. 4 to eat.");
        Assert.EndsWith(session + "?step=2", watcher.Url);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_child_finishes_without_freezing(bool javaScript)
    {
        var (id, title) = await CreateRecipeAsync("Finish kids");
        var session = await StartAsync(id, "&extra=2");
        var page = await OpenAsync(session, "/finish", javaScript, user: javaScript ? "child-finn" : "child-fern");

        await Expect(page.Locator("h2.t-display")).ToHaveTextAsync("Ready to eat");
        await Expect(page.Locator(".cook-finish")).ToContainTextAsync("Ask a parent to mark it cooked.");
        await Expect(page.Locator("input[name=cooked]")).ToHaveCountAsync(0);
        await Expect(page.Locator("input[name=freeze]")).ToHaveCountAsync(0);
        if (javaScript) await HtmxIdleAsync(page);
        await page.Locator("textarea#note").FillAsync("Yum");
        await page.Locator("button#finish").ClickAsync();
        await Expect(page.Locator("#cook-finished")).ToHaveTextAsync($"{title} is finished.");

        await page.GotoAsync(fixture.BaseUrl + session + "/finish");
        await Expect(page.Locator("#cook-live")).ToHaveAttributeAsync("data-state", "finished");
        await Expect(page.Locator(".cook-finish__note")).ToHaveTextAsync("Yum");
        await Expect(page.Locator(".cook-finish-body")).Not.ToContainTextAsync("Frozen:");
        await Expect(page.Locator(".alert--error")).ToHaveCountAsync(0);

        var parent = await fixture.SignInAsync("ashley", javaScript: false);
        await parent.GotoAsync($"{fixture.BaseUrl}/freezer");
        await Expect(parent.Locator(".freezer-item", new() { HasText = title })).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_roast_timeline_opens_from_all_steps(bool javaScript)
    {
        var (id, title) = await CreateRecipeAsync("Finish roast", roast: true);
        var session = await StartAsync(id, "&kg=2");
        var page = await OpenAsync(session, "/steps", javaScript);

        await page.Locator("a#roast-timeline").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == session + "/timeline");
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync(title);
        await Expect(page.Locator("header .live")).ToBeVisibleAsync();
        await Expect(page.Locator("section.timer[data-cook-timeline]")).ToBeVisibleAsync();
        await Expect(page.Locator("#timeline-heading")).ToContainTextAsync("Timeline · serve");
        await Expect(page.Locator("ol.cook-timeline > li")).Not.ToHaveCountAsync(0);

        await page.Locator(".cook-nav a#back-to-step").ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath == session && new Uri(u).Query == "?step=1");
        await Expect(Phone(page).Locator(".step__count")).ToHaveTextAsync("Step 1 of 3");
    }

    private static Task WatchingAsync(IPage page) =>
        page.WaitForFunctionAsync("() => document.documentElement.dataset.cookWatching === 'true'", null, new() { Timeout = 10_000 });

    private static async Task<int> VersionAsync(IPage page) =>
        int.Parse((await page.Locator("#cook-live").GetAttributeAsync("data-version"))!, System.Globalization.CultureInfo.InvariantCulture);

    private static Task SwappedPastAsync(IPage page, int version) =>
        page.WaitForFunctionAsync("v => Number(document.getElementById('cook-live').dataset.version) > v", version, new() { Timeout = 5_000 });

    [Fact]
    public async Task Another_cooks_change_keeps_the_finish_form_as_it_was_set()
    {
        var (id, title) = await CreateRecipeAsync("Finish kept");
        var session = await PlanAndStartTonightAsync(id, title, servings: 4, extra: 4);
        var finisher = await OpenAsync(session, "/finish", javaScript: true);
        await WatchingAsync(finisher);
        await HtmxIdleAsync(finisher);

        // Declines the freeze and the tick on the plan, and leaves a note half typed.
        await finisher.Locator("label.cook-freeze").ClickAsync();
        await finisher.Locator("input[name=cooked]").ClickAsync();
        await finisher.Locator("textarea#note").FillAsync("Half typed");
        await finisher.Locator("h2.t-display").ClickAsync();
        await Expect(finisher.Locator("input[name=freeze]")).Not.ToBeCheckedAsync();
        await Expect(finisher.Locator("input[name=cooked]")).Not.ToBeCheckedAsync();
        var version = await VersionAsync(finisher);

        // Another cook claims a step: the finish screen is re-fetched, and keeps what was set.
        var other = await OpenAsync(session, "?step=2", javaScript: true, user: "bailey-kept");
        await WatchingAsync(other);
        await Phone(other).Locator("#claim-2").ClickAsync();
        await Expect(Phone(other).Locator(".step__claim")).ToContainTextAsync("You're on this");
        await SwappedPastAsync(finisher, version);
        await HtmxIdleAsync(finisher);
        await Expect(finisher.Locator("input[name=freeze]")).Not.ToBeCheckedAsync();
        await Expect(finisher.Locator("input[name=cooked]")).Not.ToBeCheckedAsync();
        await Expect(finisher.Locator("textarea#note")).ToHaveValueAsync("Half typed");

        // Done freezes nothing.
        await finisher.Locator("button#finish").ClickAsync();
        await Expect(finisher.Locator("#cook-finished")).ToBeVisibleAsync();
        await finisher.GotoAsync(fixture.BaseUrl + session + "/finish");
        await Expect(finisher.Locator("#cook-live")).ToHaveAttributeAsync("data-state", "finished");
        await Expect(finisher.Locator(".cook-finish-body")).Not.ToContainTextAsync("Frozen:");
        await Expect(finisher.Locator(".cook-finish-body")).Not.ToContainTextAsync("Marked as cooked");
        await Expect(finisher.Locator(".cook-finish__note")).ToHaveTextAsync("Half typed");
    }

    [Fact]
    public async Task The_roast_timeline_keeps_counting_after_another_cooks_change()
    {
        var (id, _) = await CreateRecipeAsync("Finish roast live", roast: true);
        var session = await StartAsync(id, "&kg=2");
        var page = await OpenAsync(session, "/timeline", javaScript: true);
        await WatchingAsync(page);
        var left = page.Locator("section.timer[data-cook-timeline] [data-next-left]");
        var clock = new Regex(@"^\d+:\d\d(:\d\d)?$");
        await Expect(left).ToHaveTextAsync(clock);
        var version = await VersionAsync(page);

        var other = await OpenAsync(session, "?step=2", javaScript: true, user: "bailey-roast");
        await WatchingAsync(other);
        await Phone(other).Locator("#claim-2").ClickAsync();
        await SwappedPastAsync(page, version);
        await HtmxIdleAsync(page);

        // The swapped-in timeline is set up again: it counts down by the second, not "in 1 h 20 min" as drawn.
        await Expect(left).ToHaveTextAsync(clock);
        var first = await left.TextContentAsync();
        await Expect(left).Not.ToHaveTextAsync(first!, new() { Timeout = 3_000 });
        await Expect(page.Locator("[data-cook-timeline]")).ToHaveCountAsync(1);
    }
}
