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
        foreach (var title in plannedTonight) await PlanUi.RemoveAsync(page, fixture.BaseUrl, PlanUi.Today(), title);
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
        await page.GotoAsync(fixture.BaseUrl + "/pantry");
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
}
