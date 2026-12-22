using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Mise.EndToEndTests;

/// <summary>
/// Regenerates the README's screenshots (docs/screenshots). Opt-in and never part of a tier's verdict: it runs only when
/// <c>MISE_README_SHOTS</c> names the folder to write to and <c>MISE_README_DATA</c> names a folder of recipes to show
/// (<c>recipes.json</c>: Recipe objects as <c>GET /v1/recipes</c> returns them; <c>roast-profiles.json</c>;
/// <c>saved-meals.json</c>). The data is seeded through the /v1 API into the test app's own database, never into a real
/// Mise, and is not kept in the repository. The household is made up: Sam, Alex, Jo and Riley.
/// <code>
/// MISE_README_SHOTS=$PWD/docs/screenshots MISE_README_DATA=/path/to/export \
///   dotnet test tests/Mise.EndToEndTests --filter FullyQualifiedName~ReadmeScreenshotTests
/// </code>
/// </summary>
public sealed class ReadmeScreenshotTests
{
    private static readonly TimeZoneInfo Brisbane = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");

    /// <summary>Sunday 20 December 2026, 1:50 pm in Brisbane: the roast goes in soon for a 6:00 pm dinner.</summary>
    private static readonly DateTimeOffset Sunday = new(2026, 12, 20, 13, 50, 0, TimeSpan.FromHours(10));

    private const string Week = "2026-12-19";
    private const string RoastDinner = "Roast rib eye dinner";

    /// <summary>Cook mode's step for the screenshot: the beef in the oven at 160 °C.</summary>
    private const int CookStep = 2;

    // Tags naming someone (a recipe's author in the family) are left out of the demo household.
    private static readonly string[] PersonalTags = ["nanny", "nanny bev", "family secret recipes"];

    [Fact]
    public async Task Regenerate_the_readme_screenshots()
    {
        var shots = Environment.GetEnvironmentVariable("MISE_README_SHOTS");
        var data = Environment.GetEnvironmentVariable("MISE_README_DATA");
        Assert.SkipWhen(string.IsNullOrEmpty(shots) || string.IsNullOrEmpty(data),
            "Set MISE_README_SHOTS (output folder) and MISE_README_DATA (recipes export folder) to regenerate the README screenshots.");
        Directory.CreateDirectory(shots!);

        // Its own app, started only when asked for: its clock is Sunday afternoon.
        var fixture = new ReadmeFixture(Sunday);
        await fixture.InitializeAsync();
        try
        {
            var seed = await SeedAsync(fixture, data!);
            var plan = $"{fixture.BaseUrl}/plan/{Week}";

            // Light phone: the week, Sunday's day sheet, the shopping list, notifications and More.
            var phone = await SignInAsync(fixture, "Sam", 390, 844, 2, mobile: true, ColorScheme.Light);
            await ShotAsync(phone, plan, "Rolled rib eye roast", shots!, "phone-plan-light");
            await ShotAsync(phone, $"{plan}/day/2026-12-20", "Rolled rib eye roast", shots!, "phone-day-light");
            await ShotAsync(phone, $"{fixture.BaseUrl}/more", "Sign out", shots!, "phone-more-light");
            await ShotAsync(phone, $"{fixture.BaseUrl}/shopping/{Week}", "rib eye", shots!, "phone-shopping-light");
            await ShotAsync(phone, $"{fixture.BaseUrl}/notifications", "Notifications", shots!, "phone-notifications-light");
            await phone.Context.CloseAsync();

            // Desktop, both themes: the board; then a recipe, the freezer and what we can make.
            foreach (var (scheme, mode) in new[] { (ColorScheme.Light, "light"), (ColorScheme.Dark, "dark") })
            {
                var desktop = await SignInAsync(fixture, "Sam", 1440, 900, 1, mobile: false, scheme);
                // A little taller than the rest, so the dinner row isn't cut off.
                await desktop.SetViewportSizeAsync(1440, 940);
                await ShotAsync(desktop, plan, "Rolled rib eye roast", shots!, $"desktop-plan-{mode}");
                await desktop.SetViewportSizeAsync(1440, 900);
                if (mode == "light")
                {
                    await ShotAsync(desktop, $"{fixture.BaseUrl}/recipes/{seed.Vegetables}", "Roast vegetables", shots!, "desktop-recipe-light");
                    await ShotAsync(desktop, $"{fixture.BaseUrl}/what-can-we-make", "What can we make", shots!, "desktop-what-can-we-make-light");
                }
                else
                {
                    await ShotAsync(desktop, $"{fixture.BaseUrl}/freezer", "Still needs", shots!, "desktop-freezer-dark");
                }

                await desktop.Context.CloseAsync();
            }

            // Dark phone: the week, the pantry, then the roast: its start sheet, and cook mode once it's in the oven.
            phone = await SignInAsync(fixture, "Sam", 390, 844, 2, mobile: true, ColorScheme.Dark);
            await ShotAsync(phone, plan, "Rolled rib eye roast", shots!, "phone-plan-dark");
            await ShotAsync(phone, $"{fixture.BaseUrl}/pantry", "rosemary", shots!, "phone-pantry-dark", scrollTo: "Pantry (");

            await phone.GotoAsync($"{fixture.BaseUrl}/recipes/{seed.Roast}/prep?entry={seed.RoastEntry}&week={Week}&kg=2.9&doneness=Medium&when=at&serve=18:00");
            await Expect(phone.Locator("#prep-preview")).ToContainTextAsync("6:00 pm");
            await SettleAsync(phone);
            // The timeline is the point: show it from its heading, under the weight and the dishes.
            await phone.Locator("#prep-preview").EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
            await SaveAsync(phone, shots!, "phone-start-cooking-dark");

            await phone.Locator("button[name=start][value='1']").First.ClickAsync();
            if (!phone.Url.Contains("/cook/sessions/", StringComparison.Ordinal))
            {
                var confirm = phone.Locator(".start-confirm button", new() { HasTextString = "Start cooking" });
                if (await confirm.CountAsync() > 0) await confirm.ClickAsync();
            }

            await phone.WaitForURLAsync(u => u.Contains("/cook/sessions/", StringComparison.Ordinal));
            var session = new Uri(phone.Url).AbsolutePath.Split('/')[3];
            // An hour and three quarters on: the beef is in at 160 °C, with a timer running until it comes out at 5:30.
            var later = Sunday.AddMinutes(105);
            fixture.Clock.MoveTo(later);
            await phone.Clock.SetSystemTimeAsync(later.UtcDateTime);
            using (var alex = await fixture.TokenClientAsync("Alex", child: false))
            {
                await PostAsync(alex, "v1/kitchen-timers", new JsonObject
                {
                    ["label"] = "Beef out to rest",
                    ["durationSeconds"] = (int)(Sunday.Date.AddHours(17.5) - later.DateTime).TotalSeconds,
                    ["cookSessionId"] = session,
                });
            }

            await ShotAsync(phone, $"{fixture.BaseUrl}/cook/sessions/{session}?step={CookStep}", "Beef out to rest", shots!, "phone-cook-mode-dark");
            await phone.Context.CloseAsync();
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    private sealed record Seeded(string Roast, string RoastEntry, string Vegetables);

    /// <summary>The household, the export's roast guides, recipes and saved meals, and a week planned from them.</summary>
    private static async Task<Seeded> SeedAsync(ReadmeFixture fixture, string data)
    {
        using var alex = await fixture.TokenClientAsync("Alex", child: false);

        foreach (var (name, role, portion) in new[] { ("Sam", "HOUSEHOLD_ROLE_PARENT", 1.0), ("Alex", "HOUSEHOLD_ROLE_PARENT", 1.0), ("Jo", "HOUSEHOLD_ROLE_CHILD", 0.75), ("Riley", "HOUSEHOLD_ROLE_CHILD", 0.75) })
        {
            var people = await GetAsync(alex, "v1/people");
            if (people["people"]?.AsArray().Any(p => (string?)p!["name"] == name) == true) continue;
            await PostAsync(alex, "v1/people", new JsonObject { ["name"] = name, ["role"] = role, ["portion"] = portion });
        }

        // Roast guides: the migration seeds the sourced ones under the same names; only the family's own are added.
        var profileIds = new Dictionary<string, string>();
        var existing = (await GetAsync(alex, "v1/roast-profiles"))["profiles"]!.AsArray();
        foreach (var profile in Read(data, "roast-profiles.json")["profiles"]!.AsArray().Select(p => p!.AsObject()))
        {
            var id = (string)profile["id"]!;
            var same = existing.FirstOrDefault(e => (string?)e!["name"] == (string?)profile["name"]);
            if (same is not null)
            {
                profileIds[id] = (string)same["id"]!;
                continue;
            }

            var body = Strip(profile, "id", "updateTime");
            profileIds[id] = (string)(await PostAsync(alex, "v1/roast-profiles", body))["id"]!;
        }

        var recipeIds = new Dictionary<string, string>();
        var titles = new Dictionary<string, string>();
        foreach (var recipe in Read(data, "recipes.json").AsArray().Select(r => r!.AsObject()))
        {
            var tags = recipe["tags"]?.AsArray().Select(t => (string?)t ?? "").ToArray() ?? [];
            if (tags.Any(t => PersonalTags.Contains(t, StringComparer.OrdinalIgnoreCase))) continue;

            var body = Strip(recipe, "id", "createTime", "updateTime");
            if (body["method"] is JsonArray { Count: > 0 }) body.Remove("steps"); // the text mirror follows the method
            if ((string?)body["roastProfileId"] is { Length: > 0 } old) body["roastProfileId"] = profileIds.GetValueOrDefault(old, "");
            var created = await PostAsync(alex, "v1/recipes", body);
            recipeIds[(string)recipe["id"]!] = (string)created["id"]!;
            titles[(string)created["title"]!] = (string)created["id"]!;
        }

        string? savedRoast = null;
        foreach (var meal in Read(data, "saved-meals.json")["savedMeals"]!.AsArray().Select(m => m!.AsObject()))
        {
            var dishes = new JsonArray();
            foreach (var dish in meal["dishes"]!.AsArray())
            {
                if (!recipeIds.TryGetValue((string)dish!["recipeId"]!, out var rid)) continue;
                dishes.Add(new JsonObject { ["recipeId"] = rid, ["course"] = (string?)dish["course"] });
            }

            var created = await PostAsync(alex, "v1/saved-meals", new JsonObject { ["name"] = (string?)meal["name"], ["dishes"] = dishes });
            if ((string?)meal["name"] == RoastDinner) savedRoast = (string)created["id"]!;
        }

        // The week: Sunday's roast dinner served at 6, and an ordinary week of dinners around it.
        var planned = await PostAsync(alex, "v1/meal-entries:planSaved", new JsonObject
        {
            ["savedMealId"] = savedRoast ?? throw new InvalidOperationException($"The export has no saved meal called \"{RoastDinner}\"."),
            ["date"] = "2026-12-20",
            ["slot"] = "MEAL_SLOT_DINNER",
        });
        var roastEntry = planned["entries"]!.AsArray().First(e => (string?)e!["recipeTitle"] == "Rolled rib eye roast")!;
        await PostAsync(alex, $"v1/meal-entries/{(string)roastEntry["id"]!}:serveTime", new JsonObject { ["serveTime"] = "18:00" });

        async Task<JsonNode> Entry(string date, string slot, JsonObject what)
        {
            what["date"] = date;
            what["slot"] = slot;
            return await PostAsync(alex, "v1/meal-entries", what);
        }

        async Task Plan(string date, string slot, string title, bool candidate = false)
        {
            if (!titles.TryGetValue(title, out var id)) return; // not in this export: the week just has a gap
            await Entry(date, slot, new JsonObject
            {
                ["recipeId"] = id,
                ["status"] = candidate ? "MEAL_ENTRY_STATUS_CANDIDATE" : "MEAL_ENTRY_STATUS_PLANNED",
            });
        }

        // Made up: what finishes a frozen ragu, the freezer's batches, a takeaway place and what's in the cupboard.
        var spaghetti = (string)(await PostAsync(alex, "v1/recipes", new JsonObject
        {
            ["title"] = "Cook spaghetti",
            ["servings"] = 4,
            ["cookMinutes"] = 12,
            ["ingredients"] = new JsonArray(new JsonObject { ["quantity"] = 500, ["unit"] = "g", ["name"] = "spaghetti", ["originalText"] = "500 g spaghetti" },
                new JsonObject { ["quantity"] = 50, ["unit"] = "g", ["name"] = "parmesan", ["note"] = "grated", ["originalText"] = "50 g parmesan, grated" }),
            ["steps"] = new JsonArray("Boil the spaghetti in well-salted water until just tender.", "Drain, toss through the hot ragu and serve with the parmesan."),
            ["tags"] = new JsonArray("pasta", "quick"),
        }))["id"]!;
        var bolognese = (string)(await PostAsync(alex, "v1/freezer-batches", new JsonObject
        {
            ["name"] = "Bolognese sauce", ["portions"] = 8, ["portionsPerContainer"] = 4,
            ["frozenOn"] = "2026-11-28", ["part"] = "Just the sauce, no pasta", ["finishRecipeId"] = spaghetti,
        }))["id"]!;
        var curry = (string)(await PostAsync(alex, "v1/freezer-batches", new JsonObject
        {
            ["name"] = "Chicken curry", ["portions"] = 6, ["portionsPerContainer"] = 2, ["frozenOn"] = "2026-12-06", ["note"] = "Mild: fine for the kids",
        }))["id"]!;
        await PostAsync(alex, "v1/freezer-batches", new JsonObject { ["name"] = "Pumpkin soup", ["portions"] = 6, ["portionsPerContainer"] = 2, ["frozenOn"] = "2026-12-06" });
        await PostAsync(alex, "v1/freezer-batches", new JsonObject { ["name"] = "Chicken and leek pies", ["portions"] = 4, ["portionsPerContainer"] = 1, ["frozenOn"] = "2026-08-15", ["note"] = "Bake from frozen, 40 min at 200 °C" });
        var pizzeria = (string)(await PostAsync(alex, "v1/takeaway-places", new JsonObject { ["name"] = "Stone Oven Pizza Co.", ["note"] = "Two large margheritas and a garlic bread" }))["id"]!;

        foreach (var (name, location, seasonal) in new[]
        {
            ("olive oil", "PANTRY_LOCATION_PANTRY", false), ("sea salt flakes", "PANTRY_LOCATION_PANTRY", false), ("cracked black pepper", "PANTRY_LOCATION_PANTRY", false),
            ("plain flour", "PANTRY_LOCATION_PANTRY", false), ("garlic cloves", "PANTRY_LOCATION_PANTRY", false), ("butter", "PANTRY_LOCATION_FRIDGE", false),
            ("milk", "PANTRY_LOCATION_FRIDGE", false), ("thickened cream", "PANTRY_LOCATION_FRIDGE", false), ("rosemary", "PANTRY_LOCATION_GARDEN", true),
            ("basil", "PANTRY_LOCATION_GARDEN", true), ("frozen peas", "PANTRY_LOCATION_FREEZER", false), ("puff pastry", "PANTRY_LOCATION_FREEZER", false),
        })
        {
            await PostAsync(alex, "v1/pantry-items", new JsonObject { ["name"] = name, ["location"] = location, ["inSeason"] = seasonal });
        }

        // Weekend: pancakes, two different lunches, the ragu and Sunday's roast.
        await Plan("2026-12-19", "MEAL_SLOT_LUNCH", "Baked Feta Pasta With Chicken");
        await Plan("2026-12-19", "MEAL_SLOT_DINNER", "Slow Cooker Ragu");
        await Plan("2026-12-20", "MEAL_SLOT_BREAKFAST", "Fluffy Pancakes");
        await Entry("2026-12-20", "MEAL_SLOT_LUNCH", new JsonObject { ["kind"] = "MEAL_KIND_NOTE", ["note"] = "Ham and salad rolls" });
        // Weekdays: one pasta bake for every lunch, cooked once on Monday.
        if (titles.TryGetValue("Creamy Chicken & Mushroom Pasta Bake", out var bake))
        {
            var days = new JsonArray();
            foreach (var d in new[] { "2026-12-21", "2026-12-22", "2026-12-23", "2026-12-24", "2026-12-25" })
            {
                days.Add(new JsonObject { ["date"] = d, ["slot"] = "MEAL_SLOT_LUNCH" });
            }

            await PostAsync(alex, "v1/meal-entries:planAcross", new JsonObject { ["recipeId"] = bake, ["days"] = days, ["cooking"] = "BATCH_COOKING_COOK_ONCE" });
        }

        // Dinners: the roast's leftovers, two from the freezer, a vote, and pizza on Friday.
        await Entry("2026-12-21", "MEAL_SLOT_DINNER", new JsonObject { ["leftoversOfEntryId"] = (string)roastEntry["id"]! });
        await Entry("2026-12-22", "MEAL_SLOT_DINNER", new JsonObject { ["freezerBatchId"] = curry });
        await Plan("2026-12-23", "MEAL_SLOT_DINNER", "Greek Chicken & Veggies", candidate: true);
        await Plan("2026-12-23", "MEAL_SLOT_DINNER", "Pizza Base", candidate: true);
        await Entry("2026-12-24", "MEAL_SLOT_DINNER", new JsonObject { ["freezerBatchId"] = bolognese });
        await Entry("2026-12-25", "MEAL_SLOT_DINNER", new JsonObject { ["takeawayPlaceId"] = pizzeria });

        // The children vote on Wednesday.
        var week = await GetAsync(alex, $"v1/weeks/{Week}");
        var pizza = week["entries"]?.AsArray().FirstOrDefault(e => (string?)e!["recipeTitle"] == "Greek Chicken & Veggies" && (string?)e["status"] == "MEAL_ENTRY_STATUS_CANDIDATE");
        if (pizza is not null)
        {
            foreach (var kid in new[] { "Jo", "Riley" })
            {
                using var child = await fixture.TokenClientAsync(kid, child: true);
                await PostAsync(child, $"v1/meal-entries/{(string)pizza["id"]!}:vote", new JsonObject());
            }
        }

        // A few things already bought.
        var list = await GetAsync(alex, $"v1/weeks/{Week}/shopping-list");
        var bought = list["items"]?.AsArray().Select(i => (string?)i!["name"]).Where(n => n is "pumpkin" or "sweet potato" or "broccolini" or "zucchini")
            .Select(n => list["items"]!.AsArray().First(i => (string?)i!["name"] == n)!["key"]!.GetValue<string>()).ToArray() ?? [];
        if (bought.Length > 0)
        {
            var keys = new JsonArray();
            foreach (var k in bought) keys.Add(k);
            await PostAsync(alex, $"v1/weeks/{Week}/shopping-list:check", new JsonObject { ["keys"] = keys, ["checked"] = true });
        }

        return new Seeded(titles["Rolled rib eye roast"], (string)roastEntry["id"]!, titles["Roast vegetables"]);
    }

    private static JsonNode Read(string folder, string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(folder, file))) ?? throw new InvalidOperationException($"{file} is empty.");

    private static JsonObject Strip(JsonObject source, params string[] fields)
    {
        var copy = source.DeepClone().AsObject();
        foreach (var f in fields) copy.Remove(f);
        return copy;
    }

    private static async Task<JsonNode> GetAsync(HttpClient api, string path)
    {
        var response = await api.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"GET {path}: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    private static async Task<JsonNode> PostAsync(HttpClient api, string path, JsonObject body)
    {
        var response = await api.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"POST {path}: {(int)response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    /// <summary>A browser signed in as <paramref name="name"/>, its clock on Sunday afternoon in Brisbane.</summary>
    private static async Task<IPage> SignInAsync(ReadmeFixture fixture, string name, int width, int height, float scale, bool mobile, ColorScheme scheme)
    {
        var context = await fixture.Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = height },
            DeviceScaleFactor = scale,
            IsMobile = mobile,
            HasTouch = mobile,
            TimezoneId = "Australia/Brisbane",
            Locale = "en-AU",
            ColorScheme = scheme,
            ServiceWorkers = ServiceWorkerPolicy.Block,
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(fixture.BaseUrl + "/recipes");
        await page.FillAsync("input[name=username]", name);
        await page.ClickAsync("input[type=submit]");
        await page.WaitForURLAsync(url => url.StartsWith(fixture.BaseUrl + "/recipes", StringComparison.Ordinal));
        await page.Clock.InstallAsync(new() { TimeDate = Sunday.UtcDateTime });
        return page;
    }

    private static async Task SettleAsync(IPage page)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await page.EvaluateAsync("() => document.fonts.ready");
    }

    /// <summary>Opens <paramref name="url"/>, waits for <paramref name="expect"/> on it, and saves the screen.</summary>
    private static async Task ShotAsync(IPage page, string url, string expect, string folder, string name, string? scrollTo = null, bool fullPage = false)
    {
        await page.GotoAsync(url);
        await Expect(page.Locator("body")).ToContainTextAsync(expect, new() { IgnoreCase = true });
        await SettleAsync(page);
        if (scrollTo is not null) await page.GetByText(scrollTo).First.EvaluateAsync("e => e.scrollIntoView({ block: 'start' })");
        await SaveAsync(page, folder, name, fullPage);
    }

    private static Task SaveAsync(IPage page, string folder, string name, bool fullPage = false) =>
        page.ScreenshotAsync(new() { Path = Path.Combine(folder, name + ".png"), Animations = ScreenshotAnimations.Disabled, FullPage = fullPage });

    /// <summary>The e2e app with a movable clock, and tokens for named members of the made-up household.</summary>
    private sealed class ReadmeFixture(DateTimeOffset now) : E2eFixture
    {
        public MovableClock Clock { get; } = new(now);

        protected override void ConfigureTestServices(IServiceCollection services)
        {
            services.AddSingleton<TimeProvider>(Clock);
            // Sign-in cookies and tokens are real and dated now: check them against the real clock, not Sunday's.
            services.PostConfigureAll<CookieAuthenticationOptions>(o => o.TimeProvider = TimeProvider.System);
            services.PostConfigureAll<OpenIdConnectOptions>(o => o.TimeProvider = TimeProvider.System);
            services.PostConfigureAll<JwtBearerOptions>(o => o.TimeProvider = TimeProvider.System);
        }

        /// <summary>A /v1 client whose bearer names <paramref name="name"/> (the mock's "person"/"kidperson" scopes).</summary>
        public async Task<HttpClient> TokenClientAsync(string name, bool child)
        {
            using var provider = new HttpClient();
            var response = await provider.PostAsync($"{Issuer}/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = name,
                ["client_secret"] = "unused",
                ["scope"] = child ? "openid kidperson" : "openid person",
            }));
            response.EnsureSuccessStatusCode();
            var token = JsonNode.Parse(await response.Content.ReadAsStringAsync())!["access_token"]!.GetValue<string>();
            var client = new HttpClient { BaseAddress = new Uri(BaseUrl + "/") };
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            return client;
        }
    }

    /// <summary>A clock that runs from a chosen time and can be moved on.</summary>
    private sealed class MovableClock(DateTimeOffset start) : TimeProvider
    {
        private TimeSpan offset = start - System.GetUtcNow();

        public void MoveTo(DateTimeOffset when) => offset = when - System.GetUtcNow();

        public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + offset;

        public override TimeZoneInfo LocalTimeZone => Brisbane;
    }
}
