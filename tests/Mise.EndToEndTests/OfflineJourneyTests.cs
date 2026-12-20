using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>Mise away from home: the proxy answers 403 for everything (see <see cref="AwayFromHome"/>).</summary>
[Collection(E2eCollection.Name)]
public sealed class OfflineJourneyTests(E2eFixture fixture) : IAsyncDisposable
{
    private readonly List<string> plannedTonight = [];

    // Tonight is shared with other tests: whatever happens, leave it as it was.
    public async ValueTask DisposeAsync()
    {
        if (plannedTonight.Count == 0) return;
        var page = await fixture.SignInAsync("ashley", javaScript: false);
        foreach (var title in plannedTonight)
        {
            var day = $"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(PlanUi.Today())}/day/{PlanUi.Today()}";
            var entries = PlanUi.DayPanel(page).Locator(".entry", new() { HasText = title });
            await page.GotoAsync(day);
            while (await entries.CountAsync() > 0)
            {
                await entries.First.GetByRole(AriaRole.Button, new() { Name = "Remove" }).ClickAsync();
                await page.GotoAsync(day);
            }
        }

        await page.Context.CloseAsync();
    }

    private static string Tag() => Guid.NewGuid().ToString("N")[..6];

    private Task<IPage> SignInAsync() => fixture.SignInAsync("ashley", width: 390, height: 844, serviceWorker: true);

    /// <summary>A recipe for tonight with two things to buy, and the week's pages saved on the phone.</summary>
    private async Task<(string Title, string Mince, string Onion)> PlanTonightAsync(IPage page)
    {
        var tag = Tag();
        var (title, mince, onion) = ($"Offline pie {tag}", $"mince{tag}", $"onion{tag}");
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "4");
        await page.FillAsync("#ingredients", $"400 g {mince}\n2 {onion}");
        await StepsUi.FillAsync(page, $"Brown the {mince}.", $"Add the {onion}.");
        await StepsUi.SetMinutesAsync(page, 1, 10);
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        await PlanUi.PlanAsync(page, fixture.BaseUrl, PlanUi.Today(), "recipe", title);
        plannedTonight.Add(title);
        await page.GotoAsync(fixture.BaseUrl + "/recipes"); // neither the plan nor the list is opened: they're saved anyway
        await UntilAsync(page,
            """
            async ([title, week]) => {
              const cache = await caches.open('mise-pages-v1');
              const read = async (key) => { const saved = await cache.match(key); return saved ? await saved.text() : ''; };
              const plan = await read('/plan/' + week);
              // The plan's recipe shelf names every recipe, planned or not.
              return plan.includes(title) && !plan.includes('Nothing planned') && (await read('/shopping/' + week)).includes(title);
            }
            """, new[] { title, PlanUi.WeekOf(PlanUi.Today()) });
        return (title, mince, onion);
    }

    /// <summary>Polls an async check (WaitForFunction takes the promise itself as true).</summary>
    private static async Task UntilAsync(IPage page, string check, object? arg = null)
    {
        for (var tries = 0; !await page.EvaluateAsync<bool>(check, arg); tries++)
        {
            Assert.True(tries < 100, "Still not true after 20 seconds: " + check);
            await Task.Delay(200, TestContext.Current.CancellationToken);
        }
    }

    private async Task AwayAsync(IPage page) =>
        await page.Context.AddCookiesAsync([new() { Name = "test-away", Value = "1", Url = fixture.BaseUrl }]);

    private static Task HomeAsync(IPage page) => page.Context.ClearCookiesAsync(new() { Name = "test-away" });

    private static ILocator Item(IPage page, string name) => page.Locator("#shopping-items .shopping-item", new() { HasText = name });

    private static ILocator Bar(IPage page) => page.Locator("#offline-bar");

    [Fact]
    public async Task The_plan_and_list_open_away_from_home_and_ticks_are_sent_on_return()
    {
        var page = await SignInAsync();
        var (title, mince, onion) = await PlanTonightAsync(page);
        await AwayAsync(page);

        await page.GotoAsync(fixture.BaseUrl + "/plan");
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } planShots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(planShots, "offline-plan-390.png"), FullPage = true });
        await Expect(page.GetByText(title).Filter(new() { Visible = true }).First).ToBeVisibleAsync();
        await Expect(Bar(page)).ToHaveTextAsync(new Regex(@"^You're offline\. Saved today at \d+:\d\d"));

        await page.Locator(".tabbar a", new() { HasText = "Shopping" }).ClickAsync();
        await Expect(Item(page, mince)).ToHaveCountAsync(1);
        Assert.NotEqual("none", await page.EvaluateAsync<string>("getComputedStyle(document.querySelector('.tabbar')).borderTopStyle")); // styled
        await Item(page, mince).GetByRole(AriaRole.Checkbox).ClickAsync();
        await Expect(Item(page, mince).GetByRole(AriaRole.Checkbox)).ToHaveAttributeAsync("aria-checked", "true");
        await Item(page, onion).GetByRole(AriaRole.Checkbox).ClickAsync();
        await Item(page, onion).GetByRole(AriaRole.Checkbox).ClickAsync(); // a change of mind: the last answer counts
        await Expect(Bar(page)).ToContainTextAsync("2 ticks will be sent when you're back.");
        await Expect(page.Locator("#error-toast")).ToBeHiddenAsync();
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.ScreenshotAsync(new() { Path = Path.Combine(shots, "offline-390.png") });

        // Kept when the app is closed and opened again.
        await page.ReloadAsync();
        await Expect(Item(page, mince).GetByRole(AriaRole.Checkbox)).ToHaveAttributeAsync("aria-checked", "true");

        // A page that isn't saved says so.
        await page.GotoAsync(fixture.BaseUrl + "/products");
        await Expect(page.Locator("h1")).ToHaveTextAsync("You're offline");
        await page.GetByRole(AriaRole.Link, new() { Name = "Shopping list" }).ClickAsync();
        await Expect(Item(page, mince)).ToHaveCountAsync(1);

        // Home again: sent by itself, and the real list takes over.
        await HomeAsync(page);
        await page.EvaluateAsync("window.dispatchEvent(new Event('online'))");
        await Expect(page.Locator("html[data-saved]")).ToHaveCountAsync(0);
        await Expect(Bar(page)).ToBeHiddenAsync();
        await Expect(Item(page, mince)).ToHaveClassAsync(new Regex("checked"));
        await Expect(Item(page, onion)).Not.ToHaveClassAsync(new Regex("checked"));
        Assert.Equal(0, await page.EvaluateAsync<int>("Object.keys(JSON.parse(localStorage.getItem('mise-ticks') || '{}')).length"));

        // Really stored: someone else sees it.
        var other = await fixture.SignInAsync("child-ella");
        await other.GotoAsync(fixture.BaseUrl + "/shopping?view=all");
        await Expect(Item(other, mince)).ToHaveClassAsync(new Regex("checked"));
        await other.Context.CloseAsync();
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Losing_signal_on_an_open_list_keeps_the_tick()
    {
        var page = await SignInAsync();
        var (_, mince, _) = await PlanTonightAsync(page);
        await page.GotoAsync(fixture.BaseUrl + "/shopping");
        await AwayAsync(page);

        await Item(page, mince).GetByRole(AriaRole.Checkbox).ClickAsync();

        await Expect(Bar(page)).ToContainTextAsync("You're offline. 1 tick will be sent when you're back.");
        await Expect(Item(page, mince).GetByRole(AriaRole.Checkbox)).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(page.Locator("#error-toast")).ToBeHiddenAsync();

        await HomeAsync(page);
        await page.EvaluateAsync("window.dispatchEvent(new Event('online'))");
        await Expect(Bar(page)).ToBeHiddenAsync();
        await page.ReloadAsync();
        await Expect(Item(page, mince)).ToHaveClassAsync(new Regex("checked"));
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Signing_out_removes_the_saved_pages()
    {
        var page = await SignInAsync();
        await PlanTonightAsync(page);
        await page.GotoAsync(fixture.BaseUrl + "/more");
        await page.Locator("main form[action='/signout'] button").ClickAsync();
        await page.WaitForURLAsync(u => !u.Contains("/more", StringComparison.Ordinal));
        await AwayAsync(page);

        await page.GotoAsync(fixture.BaseUrl + "/plan");

        await Expect(page.Locator("h1")).ToHaveTextAsync("You're offline");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_page_left_open_over_a_deploy_reloads_but_not_over_something_half_typed()
    {
        var page = await SignInAsync();
        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await page.EvaluateAsync("window.before = true");
        await page.FillAsync("#fz-name", "Half typ");
        await page.Context.AddCookiesAsync([new() { Name = "test-version", Value = "newer", Url = fixture.BaseUrl }]);
        await page.EvaluateAsync("document.dispatchEvent(new Event('visibilitychange'))");
        await Expect(page.Locator("#update-bar")).ToContainTextAsync("Mise has been updated. Update now");
        await page.EvaluateAsync("new Promise(r => setTimeout(r, 2500))"); // long enough to have reloaded
        Assert.True(await page.EvaluateAsync<bool>("window.before === true"));

        await page.FillAsync("#fz-name", "");
        await page.EvaluateAsync("document.activeElement.blur()");
        await page.WaitForFunctionAsync("window.before === undefined");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task The_worker_notices_a_new_build_replaces_itself_and_reloads_the_open_page()
    {
        var page = await SignInAsync();
        const string shells = "async () => (await caches.keys()).filter(k => k.startsWith('mise-shell-')).join()";
        await page.GotoAsync(fixture.BaseUrl + "/recipes");
        await page.WaitForFunctionAsync("navigator.serviceWorker.controller !== null");
        Assert.Equal("mise-shell-" + await page.Locator("meta[name=mise-version]").GetAttributeAsync("content"), await page.EvaluateAsync<string>(shells));
        await page.EvaluateAsync("window.before = true");

        // A deploy; then anything the worker fetches tells it, with nobody touching the page.
        await page.Context.AddCookiesAsync([new() { Name = "test-version", Value = "newer", Url = fixture.BaseUrl }]);
        await page.EvaluateAsync("fetch('/css/mise.css')");

        await page.WaitForFunctionAsync("window.before === undefined");
        await UntilAsync(page, "async () => (await caches.keys()).filter(k => k.startsWith('mise-shell-')).join() === 'mise-shell-newer'");

        // Once, not over and over.
        await page.EvaluateAsync("window.before = true");
        await page.EvaluateAsync("new Promise(r => setTimeout(r, 3000))");
        Assert.True(await page.EvaluateAsync<bool>("window.before === true"));
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_tab_loads_from_the_press_and_asks_for_nothing_but_its_page()
    {
        var page = await SignInAsync();
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await page.WaitForFunctionAsync("navigator.serviceWorker.controller !== null");
        await page.ReloadAsync(); // its files are kept from here
        var asked = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Context.Request += (_, r) =>
        {
            // Not the pages being saved for offline, which accept anything.
            if (FromTheWorker(r) && (r.Url.Contains("?v=", StringComparison.Ordinal) || r.Headers.GetValueOrDefault("accept", "").StartsWith("text/html", StringComparison.Ordinal))) asked.Enqueue(new Uri(r.Url).AbsolutePath);
        };

        var tab = page.Locator(".tabbar a[href='/recipes']");
        await tab.HoverAsync();
        await page.Mouse.DownAsync();
        for (var i = 0; i < 50 && asked.IsEmpty; i++) await page.WaitForTimeoutAsync(50);
        Assert.Equal(["/recipes"], asked);
        Assert.EndsWith("/plan", page.Url, StringComparison.Ordinal);

        await page.Mouse.UpAsync();
        await page.WaitForURLAsync("**/recipes");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Recipes");
        await Expect(tab).ToHaveAttributeAsync("aria-current", "page");
        Assert.Equal(["/recipes"], asked);
        await page.Context.CloseAsync();
    }

    // Playwright for .NET has no property for it, but a worker's request has no frame.
    private static bool FromTheWorker(IRequest request)
    {
        try { return request.Frame is null; }
        catch (PlaywrightException e) when (e.Message.Contains("Service Worker", StringComparison.OrdinalIgnoreCase)) { return true; }
        catch (PlaywrightException) { return false; }
    }

    private static Task BackOnlineAsync(IPage page) => page.EvaluateAsync("window.dispatchEvent(new Event('online'))");

    private static Task<int> WaitingAsync(IPage page) => page.EvaluateAsync<int>("JSON.parse(localStorage.getItem('mise-outbox') || '[]').length");

    /// <summary>Waits for an address to be saved on the phone (as its content is now, when <paramref name="containing"/> is given).</summary>
    private static Task SavedAsync(IPage page, string path, string containing = "") => UntilAsync(page,
        "async ([path, text]) => { const s = await (await caches.open('mise-pages-v1')).match(path); return !!s && (await s.text()).includes(text); }", new[] { path, containing });

    private static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots) await page.ScreenshotAsync(new() { Path = Path.Combine(shots, $"offline-{name}.png") });
    }

    private static string RecipeIdOf(string href) => Regex.Match(href, "[0-9a-f-]{36}").Value;

    [Fact]
    public async Task Tonights_meal_is_cooked_start_to_finish_away_from_home()
    {
        var page = await SignInAsync();
        var (title, mince, _) = await PlanTonightAsync(page);
        await SavedAsync(page, "/offline/data", title);
        var id = RecipeIdOf(await page.EvaluateAsync<string>(
            "async (title) => JSON.parse(await (await (await caches.open('mise-pages-v1')).match('/offline/data')).text()).recipes.find(r => r.title === title).id", title));
        await SavedAsync(page, "/offline/recipes/" + id);
        await SavedAsync(page, "/recipes/" + id, mince);
        await AwayAsync(page);

        // The recipe itself.
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}");
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync(title);

        // From the plan's Cook tab, through the start sheet, whose sums are done here.
        await page.GotoAsync(fixture.BaseUrl + "/cook");
        await ShotAsync(page, "cook");
        await page.Locator(".tonight__actions a[href*='" + id + "']").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync(title);
        await page.Locator("label", new() { HasText = "Start now" }).ClickAsync();
        await page.FillAsync("#oc-servings", "6");
        await page.FillAsync("#oc-extra", "2");
        await Expect(page.Locator("#oc-preview")).ToContainTextAsync("Ingredients scaled ×2"); // serves 4, 6 + 2 to freeze
        await Expect(page.Locator("#oc-preview .ing", new() { HasText = mince })).ToContainTextAsync("800 g");
        await ShotAsync(page, "prep");
        await page.ClickAsync("#oc-start");

        await Expect(page.Locator(".step__text")).ToHaveTextAsync($"Brown the {mince}.");
        var tick = page.GetByRole(AriaRole.Checkbox, new() { Name = mince });
        await Expect(tick).ToContainTextAsync("×2 of 400 g");
        await tick.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Start", Exact = true }).ClickAsync();
        await Expect(page.Locator(".timer--running .timer__time")).ToHaveTextAsync(new Regex("^(10:00|9:5\\d)$"));
        await ShotAsync(page, "step");

        // Closing the app loses nothing.
        await page.ReloadAsync();
        await Expect(page.GetByRole(AriaRole.Checkbox, new() { Name = mince })).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(page.Locator(".timer--running")).ToHaveCountAsync(1);

        await page.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Done", Exact = true }).ClickAsync();
        await ShotAsync(page, "finish");
        await page.ClickAsync("#oc-done");
        await Expect(page.Locator("#sync-bar summary")).ToHaveTextAsync("1 change to send");

        await HomeAsync(page);
        await BackOnlineAsync(page);
        await Expect(page.Locator("#sync-bar")).ToHaveCountAsync(0);
        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await Expect(page.Locator(".freezer-item", new() { HasText = title }).Locator(".item-amount")).ToHaveTextAsync("2 portions");
        await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(PlanUi.Today())}/day/{PlanUi.Today()}");
        await Expect(PlanUi.DayPanel(page).Locator(".entry", new() { HasText = title })).ToContainTextAsync("Had it");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_shared_cook_carries_on_when_the_signal_goes_and_everyone_sees_it_after()
    {
        var page = await SignInAsync();
        var (title, mince, _) = await PlanTonightAsync(page);
        await page.GotoAsync(fixture.BaseUrl + "/recipes?q=" + Uri.EscapeDataString(title));
        var id = RecipeIdOf((await page.Locator("a.recipe-row").First.GetAttributeAsync("href"))!);
        await page.GotoAsync($"{fixture.BaseUrl}/recipes/{id}/prep?when=now&start=1");
        await page.Locator(".start-confirm").GetByRole(AriaRole.Button, new() { Name = "Start cooking" }).ClickAsync();
        await page.WaitForURLAsync(u => new Uri(u).AbsolutePath.StartsWith("/cook/sessions/", StringComparison.Ordinal));
        var session = new Uri(page.Url).AbsolutePath;
        await SavedAsync(page, "/offline/data", session.Split('/')[^1]);
        await AwayAsync(page);

        // The press that finds there's no signal isn't lost.
        await page.Locator(".cook-phone").GetByRole(AriaRole.Checkbox, new() { Name = mince }).ClickAsync();
        await Expect(page.Locator("#offline-cook").GetByRole(AriaRole.Checkbox, new() { Name = mince })).ToHaveAttributeAsync("aria-checked", "true");
        await page.GetByRole(AriaRole.Button, new() { Name = "Next", Exact = true }).ClickAsync();
        await Expect(page.Locator("#step-h")).ToHaveTextAsync("Step 2 of 2");
        await Expect(page.Locator("#sync-bar summary")).ToHaveTextAsync("2 changes to send");

        await HomeAsync(page);
        await BackOnlineAsync(page);
        await Expect(page.Locator("#cook-live")).ToHaveCountAsync(1);
        await page.GotoAsync(fixture.BaseUrl + session + "/steps");
        await Expect(page.Locator(".steplist__item--done")).ToHaveCountAsync(1);
        await page.GotoAsync(fixture.BaseUrl + session + "?step=1");
        await Expect(page.Locator(".cook-phone").GetByRole(AriaRole.Checkbox, new() { Name = mince })).ToHaveAttributeAsync("aria-checked", "true");
        await page.GotoAsync(fixture.BaseUrl + session + "/finish");
        await page.ClickAsync("#finish");
        await Expect(page.Locator("#back-to-cook")).ToBeVisibleAsync();
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task Pantry_freezer_and_plan_changes_wait_show_and_are_sent_once()
    {
        var page = await SignInAsync();
        var tag = Tag();
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        await page.FillAsync("#pt-name", "tin" + tag);
        await page.Locator("form[action='/pantry'] button").ClickAsync();
        await Expect(page.Locator(".pantry-item", new() { HasText = "tin" + tag })).ToHaveCountAsync(1);
        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await page.FillAsync("#fz-name", "Stew " + tag);
        await page.ClickAsync("button:has-text('Add to freezer')");
        var stew = page.Locator(".freezer-item", new() { HasText = "Stew " + tag });
        await Expect(stew).ToHaveCountAsync(1);
        var (title, _, _) = await PlanTonightAsync(page);
        var day = $"/plan/{PlanUi.WeekOf(PlanUi.Today())}/day/{PlanUi.Today()}";
        await SavedAsync(page, "/pantry", "tin" + tag);
        await SavedAsync(page, "/freezer", "Stew " + tag);
        await SavedAsync(page, day, title);
        await AwayAsync(page);

        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await stew.GetByRole(AriaRole.Button, new() { Name = "One fewer portion" }).ClickAsync();
        await stew.GetByRole(AriaRole.Button, new() { Name = "One fewer portion" }).ClickAsync();
        await Expect(stew.Locator(".item-amount")).ToHaveTextAsync("2 portions");
        await page.ReloadAsync();
        await Expect(stew.Locator(".item-amount")).ToHaveTextAsync("2 portions"); // shown again on the saved page
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        await page.Locator(".pantry-item", new() { HasText = "tin" + tag }).GetByRole(AriaRole.Button, new() { Name = "run out" }).ClickAsync();
        await Expect(page.Locator(".pantry-item", new() { HasText = "tin" + tag })).ToBeHiddenAsync();

        // A meal added offline shows on its day, and another can be taken back before it's sent.
        foreach (var slot in new[] { 1, 2 })
        {
            await page.GotoAsync($"{fixture.BaseUrl}/plan/{PlanUi.WeekOf(PlanUi.Today())}/add?date={PlanUi.Today()}&slot={slot}");
            await page.FillAsync("#oc-find", title);
            await page.Locator(".oc-add:visible button").ClickAsync();
            await Expect(page.GetByText(title + " · waiting to be sent").Last).ToBeVisibleAsync();
        }

        await page.GotoAsync(fixture.BaseUrl + "/plan");
        await page.Locator("#sync-bar summary").ClickAsync();
        await ShotAsync(page, "changes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Undo " + title }).Last.ClickAsync();
        await Expect(page.Locator("#sync-bar summary")).ToHaveTextAsync("4 changes to send");

        await HomeAsync(page);
        await BackOnlineAsync(page);
        await Expect(page.Locator("#sync-bar")).ToHaveCountAsync(0);
        Assert.Equal(0, await WaitingAsync(page));
        await page.GotoAsync(fixture.BaseUrl + "/freezer");
        await Expect(stew.Locator(".item-amount")).ToHaveTextAsync("2 portions");
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
        await Expect(page.Locator(".pantry-item", new() { HasText = "tin" + tag })).ToHaveCountAsync(0);
        await page.GotoAsync(fixture.BaseUrl + day);
        await Expect(PlanUi.DayPanel(page).Locator(".entry", new() { HasText = title })).ToHaveCountAsync(2); // tonight's, and breakfast
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_change_mise_refuses_says_so()
    {
        var page = await SignInAsync();
        var (title, _, _) = await PlanTonightAsync(page);
        var day = $"/plan/{PlanUi.WeekOf(PlanUi.Today())}/day/{PlanUi.Today()}";
        await SavedAsync(page, day, title);
        await AwayAsync(page);
        await page.GotoAsync(fixture.BaseUrl + day);
        await PlanUi.DayPanel(page).Locator(".entry", new() { HasText = title }).GetByRole(AriaRole.Button, new() { Name = "Cooked" }).ClickAsync();
        await Expect(page.Locator("#sync-bar summary")).ToHaveTextAsync("1 change to send");

        // Someone at home removes it first.
        var other = await fixture.SignInAsync("ashley");
        await PlanUi.RemoveAsync(other, fixture.BaseUrl, PlanUi.Today(), title);
        await other.Context.CloseAsync();
        plannedTonight.Clear();
        await HomeAsync(page);
        await BackOnlineAsync(page);

        await Expect(page.Locator("#sync-bar [role=alert]")).ToContainTextAsync("Couldn't save “" + title + ": had it”. That's no longer there");
        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task A_roast_gets_the_same_timeline_offline_as_online()
    {
        var page = await SignInAsync();
        var title = $"Offline roast {Tag()}";
        await page.GotoAsync(fixture.BaseUrl + "/recipes/new");
        await page.FillAsync("#title", title);
        await page.FillAsync("#servings", "6");
        await page.FillAsync("#ingredients", "2.6 kg rib eye");
        await page.Locator("#roast").SelectOptionAsync(new SelectOptionValue { Label = "Beef: rolled rib eye / scotch fillet roast" });
        await StepsUi.FillAsync(page, "Rub the rib eye with salt.", "Make the gravy.");
        await page.ClickAsync("button:has-text('Save recipe')");
        await Expect(page.Locator("h1:visible")).ToHaveTextAsync(title);
        var id = RecipeIdOf(page.Url);
        await SavedAsync(page, "/offline/recipes/" + id);
        await SavedAsync(page, "/offline/data", title);

        // Always tomorrow or later today, so never "too late".
        var serve = DateTimeOffset.UtcNow.AddHours(10 + 9).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var prep = $"{fixture.BaseUrl}/recipes/{id}/prep?kg=2.6&doneness=MediumRare&when=at&serve={Uri.EscapeDataString(serve)}";
        await page.GotoAsync(prep);
        var rows = page.Locator(".cook-timeline li");
        await Expect(rows).Not.ToHaveCountAsync(0);
        var online = await rows.AllInnerTextsAsync();

        await AwayAsync(page);
        await page.GotoAsync(prep);
        await Expect(page.Locator("#offline-cook .cook-timeline")).ToHaveCountAsync(1);
        Assert.Equal(online, await rows.AllInnerTextsAsync());
        if (Environment.GetEnvironmentVariable("MISE_SHOTS") is { Length: > 0 } shots)
            await page.Locator("#offline-cook").ScreenshotAsync(new() { Path = Path.Combine(shots, "offline-roast.png") });

        // A heavier one is worked out on the phone; a silly weight is refused.
        await page.FillAsync("#oc-kg", "4");
        await Expect(page.Locator("#oc-preview")).ToContainTextAsync("× 4 kg");
        await page.FillAsync("#oc-kg", "40");
        await Expect(page.Locator("#oc-preview")).ToContainTextAsync("Weigh it between 0.1 and 15 kg.");
        await Expect(page.Locator("#oc-start")).ToBeDisabledAsync();
        await page.Context.CloseAsync();
    }
}
