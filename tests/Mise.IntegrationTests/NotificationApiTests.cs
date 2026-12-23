using System.Buffers.Text;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Mise.Server.Notifications;

namespace Mise.IntegrationTests;

/// <summary>
/// Notifications over REST (<c>/v1/push-devices</c>, <c>/v1/notification-preferences</c>, <c>:cooks</c>) and the scheduler
/// against the real database, with pushes recorded instead of sent (<see cref="RecordingPushTransport"/>).
/// </summary>
[Collection(MiseCollection.Name)]
public class NotificationApiTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;
    private static readonly TimeZoneInfo Brisbane = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
    private static int dayOffset;

    // Each test plans on far-future days of its own, so the real-time scheduler never finds them due.
    private static DateOnly FreshDay() => new DateOnly(2079, 1, 2).AddDays(10 * Interlocked.Increment(ref dayOffset));

    private static DateTimeOffset Local(DateOnly date, int hour, int minute) => new(date.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.FromHours(10));

    private static string Unique(string name) => $"{name}{Guid.NewGuid().ToString("N")[..6]}";

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonNode.Parse(text.Length == 0 ? "{}" : text)!;
    }

    /// <summary>A sign-in of its own, as a parent or child, with the person it's linked to.</summary>
    private async Task<(HttpClient Client, string PersonId)> PersonAsync(string role, string name)
    {
        var client = await fixture.ApiClientAsync(role, Unique(name));
        var me = await ReadAsync(await client.PostAsJsonAsync("/v1/people:claim", new { }, Ct));
        return (client, me["id"]!.GetValue<string>());
    }

    private static string Endpoint(string service = "https://fcm.googleapis.com/fcm/send/") => service + Guid.NewGuid().ToString("N");

    private static object Subscription(string endpoint, string? label = null) => new
    {
        endpoint,
        p256dh = Base64Url.EncodeToString([0x04, .. RandomNumberGenerator.GetBytes(64)]),
        auth = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)),
        label,
    };

    private static async Task<JsonNode> SubscribeAsync(HttpClient client, string endpoint, string? label = null) =>
        await ReadAsync(await client.PostAsJsonAsync("/v1/push-devices", Subscription(endpoint, label), Ct));

    private static async Task<JsonArray> DevicesAsync(HttpClient client) =>
        (await ReadAsync(await client.GetAsync("/v1/push-devices", Ct)))["devices"]?.AsArray() ?? [];

    private static Task<HttpResponseMessage> PreferAsync(HttpClient client, object body) => client.PostAsJsonAsync("/v1/notification-preferences", body, Ct);

    private async Task<int> RunAsync(DateTimeOffset now)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationScheduler>().RunOnceAsync(now, Ct);
    }

    private static async Task<string> RecipeAsync(HttpClient parent, string title, int simmerMinutes)
    {
        var created = await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title,
            servings = 4,
            ingredients = new object[] { new { name = "beef chuck", quantity = 1.0, unit = "kg" } },
            method = new object[]
            {
                new { text = "Brown the beef." },
                new { text = "Simmer it.", timing = new { kind = "STEP_TIMING_KIND_FIXED", minutes = simmerMinutes } },
            },
        }, Ct));
        return created["id"]!.GetValue<string>();
    }

    private IReadOnlyList<PushPayload> To(string endpoint) => fixture.Pushes.To(endpoint);

    [Fact]
    public async Task Without_a_token_nothing_is_reachable()
    {
        using var anonymous = await fixture.ApiClientAsync(null);
        foreach (var url in new[] { "/v1/push-config", "/v1/push-devices", "/v1/notification-preferences" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Ct)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/v1/push-devices", Subscription(Endpoint()), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync("/v1/push-devices:test", new { }, Ct)).StatusCode);
    }

    [Fact]
    public async Task The_signing_key_is_made_once_and_the_same_every_time()
    {
        var (client, _) = await PersonAsync("child", "Kira");
        var first = (await ReadAsync(await client.GetAsync("/v1/push-config", Ct)))["publicKey"]!.GetValue<string>();
        var again = (await ReadAsync(await client.GetAsync("/v1/push-config", Ct)))["publicKey"]!.GetValue<string>();

        Assert.Equal(first, again);
        var point = Base64Url.DecodeFromChars(first);
        Assert.Equal(65, point.Length);
        Assert.Equal(0x04, point[0]);
        // Kept in the database, so another instance (or a restart) signs with the same key.
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Mise.Server.Data.MiseDbContext>();
        Assert.Equal(first, db.VapidKeys.Single().PublicKey);
    }

    [Fact]
    public async Task A_child_signs_a_phone_up_turns_it_off_and_removes_it_and_another_person_cannot_touch_it()
    {
        var (child, _) = await PersonAsync("child", "Milo");
        var (parent, _) = await PersonAsync("parent", "Greta");
        var endpoint = Endpoint("https://web.push.apple.com/");

        var device = await SubscribeAsync(child, endpoint, "Milo's iPhone");
        var id = device["id"]!.GetValue<string>();
        Assert.Equal("Milo's iPhone", device["label"]!.GetValue<string>());
        Assert.True(device["enabled"]!.GetValue<bool>());
        Assert.Equal("web.push.apple.com", device["pushService"]!.GetValue<string>());
        // The keys are never handed back.
        Assert.Equal("", device["p256dh"]?.GetValue<string>() ?? "");
        Assert.Equal("", device["auth"]?.GetValue<string>() ?? "");

        // Subscribing again is the same device, not a second one.
        Assert.Equal(id, (await SubscribeAsync(child, endpoint))["id"]!.GetValue<string>());
        Assert.Single(await DevicesAsync(child), d => d!["endpoint"]!.GetValue<string>() == endpoint);

        // Another person: not theirs to see, change or remove.
        Assert.DoesNotContain(await DevicesAsync(parent), d => d!["id"]!.GetValue<string>() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.PatchAsJsonAsync($"/v1/push-devices/{id}", new { enabled = false }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.DeleteAsync($"/v1/push-devices/{id}", Ct)).StatusCode);

        var off = await ReadAsync(await child.PatchAsJsonAsync($"/v1/push-devices/{id}", new { enabled = false }, Ct));
        Assert.False(off["enabled"]?.GetValue<bool>() ?? false);
        Assert.Equal("Milo's iPhone", off["label"]!.GetValue<string>());
        // Nothing on to send a test to.
        Assert.Equal(HttpStatusCode.BadRequest, (await child.PostAsJsonAsync("/v1/push-devices:test", new { }, Ct)).StatusCode);

        await ReadAsync(await child.DeleteAsync($"/v1/push-devices/{id}", Ct));
        Assert.DoesNotContain(await DevicesAsync(child), d => d!["id"]!.GetValue<string>() == id);
    }

    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://localhost/push")]
    [InlineData("https://127.0.0.1/push")]
    [InlineData("https://192.168.1.10/push")]
    [InlineData("https://nas.local/push")]
    [InlineData("https://postgres/push")]
    public async Task A_subscription_pointing_at_the_home_network_is_refused(string endpoint)
    {
        var (client, _) = await PersonAsync("parent", "Ivo");

        var response = await client.PostAsJsonAsync("/v1/push-devices", Subscription(endpoint), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("endpoint", await response.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_test_reaches_each_device_that_is_on_and_a_gone_one_is_removed()
    {
        var (client, _) = await PersonAsync("parent", "Tess");
        var phone = Endpoint();
        var gone = Endpoint() + "/gone";
        await SubscribeAsync(client, phone);
        await SubscribeAsync(client, gone);

        var result = await ReadAsync(await client.PostAsJsonAsync("/v1/push-devices:test", new { }, Ct));

        Assert.Equal(1, result["delivered"]!.GetValue<int>());
        Assert.Equal(1, result["failed"]!.GetValue<int>());
        Assert.Equal("Mise notifications are on", Assert.Single(To(phone)).Title);
        var left = await DevicesAsync(client);
        Assert.Contains(left, d => d!["endpoint"]!.GetValue<string>() == phone && d["lastSentTime"] is not null);
        Assert.DoesNotContain(left, d => d!["endpoint"]!.GetValue<string>() == gone);
    }

    [Fact]
    public async Task Preferences_start_at_each_kinds_default_and_only_what_is_given_changes()
    {
        var (child, _) = await PersonAsync("child", "Juno");

        var start = (await ReadAsync(await child.GetAsync("/v1/notification-preferences", Ct)))["kinds"]!.AsArray();
        Assert.Equal(NotificationKinds.All.Select(k => k.Id), start.Select(k => k!["kind"]!.GetValue<string>()));
        Assert.All(start, k => Assert.Equal(NotificationKinds.Find(k!["kind"]!.GetValue<string>())!.DefaultOn, k["enabled"]?.GetValue<bool>() ?? false));
        var defaultLead = (await ReadAsync(await child.GetAsync("/v1/notification-preferences", Ct)))["thawLead"]!;
        Assert.Equal(1, defaultLead["daysBefore"]!.GetValue<int>());
        Assert.Equal("17:00", defaultLead["time"]!.GetValue<string>());

        var changed = await ReadAsync(await PreferAsync(child, new
        {
            kinds = new[] { new { kind = "plan_activity", enabled = false } },
            thawLead = new { daysBefore = 3, time = "07:30" },
        }));
        var kinds = changed["kinds"]!.AsArray().ToDictionary(k => k!["kind"]!.GetValue<string>(), k => k!["enabled"]?.GetValue<bool>() ?? false);
        Assert.False(kinds["plan_activity"]);
        Assert.True(kinds["start_by"]);
        Assert.Equal(3, changed["thawLead"]!["daysBefore"]!.GetValue<int>());
        Assert.Equal("07:30", changed["thawLead"]!["time"]!.GetValue<string>());

        // Turning thaw off keeps its lead.
        var thawOff = await ReadAsync(await PreferAsync(child, new { kinds = new[] { new { kind = "thaw", enabled = false } } }));
        Assert.Equal(3, thawOff["thawLead"]!["daysBefore"]!.GetValue<int>());

        Assert.Equal(HttpStatusCode.BadRequest, (await PreferAsync(child, new { kinds = new[] { new { kind = "everything", enabled = true } } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PreferAsync(child, new { thawLead = new { daysBefore = 8, time = "07:30" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PreferAsync(child, new { thawLead = new { daysBefore = 1, time = "25:00" } })).StatusCode);
    }

    [Fact]
    public async Task Anyone_names_a_meals_cooks_a_dish_names_its_meals_and_the_week_shows_them()
    {
        var (parent, mum) = await PersonAsync("parent", "Wren");
        var (child, kid) = await PersonAsync("child", "Ziggy");
        var date = FreshDay();
        var recipeId = await RecipeAsync(parent, Unique("Ragu "), 60);
        var meal = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { date = $"{date:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", recipeId, servings = 4 }, Ct));
        var mealId = meal["id"]!.GetValue<string>();
        var side = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries", new { withEntryId = mealId, recipeId, servings = 4 }, Ct));
        var sideId = side["id"]!.GetValue<string>();

        // A child offers to cook, on the side dish: it's the meal's.
        var set = await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{sideId}:cooks", new { personIds = new[] { kid, mum, kid } }, Ct));
        Assert.Equal(mealId, set["id"]!.GetValue<string>());
        Assert.Equal(new[] { kid, mum }.Order(), set["cookPersonIds"]!.AsArray().Select(p => p!.GetValue<string>()).Order());

        var week = await ReadAsync(await parent.GetAsync($"/v1/weeks/{date:yyyy-MM-dd}", Ct));
        var entries = week["entries"]!.AsArray();
        foreach (var id in new[] { mealId, sideId })
        {
            var cooks = entries.Single(e => e!["id"]!.GetValue<string>() == id)!["cookPersonIds"]!.AsArray().Select(p => p!.GetValue<string>()).Order();
            Assert.Equal(new[] { kid, mum }.Order(), cooks);
        }

        var cleared = await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{mealId}:cooks", new { personIds = Array.Empty<string>() }, Ct));
        Assert.Empty(cleared["cookPersonIds"]?.AsArray() ?? []);

        var stranger = await child.PostAsJsonAsync($"/v1/meal-entries/{mealId}:cooks", new { personIds = new[] { Guid.NewGuid().ToString() } }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, stranger.StatusCode);
        Assert.Contains("person_ids", await stranger.Content.ReadAsStringAsync(Ct));

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{mealId}:cook", new { }, Ct));
        Assert.Equal(HttpStatusCode.BadRequest, (await child.PostAsJsonAsync($"/v1/meal-entries/{mealId}:cooks", new { personIds = new[] { kid } }, Ct)).StatusCode);
    }

    [Fact]
    public async Task Start_by_goes_to_the_meals_cook_15_minutes_ahead_and_at_the_time_once_each()
    {
        var (parent, cook) = await PersonAsync("parent", "Olive");
        var (other, _) = await PersonAsync("parent", "Pip");
        var (cookPhone, otherPhone) = (Endpoint(), Endpoint());
        await SubscribeAsync(parent, cookPhone);
        await SubscribeAsync(other, otherPhone);
        var date = FreshDay();
        var title = Unique("Beef ragu ");
        // Brown (no time), then 120 minutes: served at 18:30, it starts at 16:30.
        var recipeId = await RecipeAsync(parent, title, 120);
        var meal = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = $"{date:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", recipeId, servings = 4, serveTime = "18:30" }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{meal["id"]}:cooks", new { personIds = new[] { cook } }, Ct));

        await RunAsync(Local(date, 16, 14));
        Assert.Empty(To(cookPhone));

        await RunAsync(Local(date, 16, 15));
        await RunAsync(Local(date, 16, 16)); // the next tick: already sent
        var headsUp = Assert.Single(To(cookPhone));
        Assert.Equal($"Start {title} in 15 minutes", headsUp.Title);
        Assert.Contains("4:30 pm", headsUp.Body);
        Assert.Contains("6:30 pm", headsUp.Body);
        Assert.Equal("/cook", headsUp.Url);

        await RunAsync(Local(date, 16, 30));
        Assert.Equal($"Time to start {title}", To(cookPhone)[^1].Title);
        Assert.Equal(2, To(cookPhone).Count);
        // Not the cook: nothing.
        Assert.DoesNotContain(To(otherPhone), p => p.Title.Contains(title, StringComparison.Ordinal));

        // A roast (40 minutes a kilo) says when to start once its weight is kept on the meal: 1.5 kg served at 18:00 starts at 17:00.
        // The same people: every person added grows everyone-home servings for the whole suite's shared household.
        var roastDate = FreshDay();
        var roast = Unique("Roast pork ");
        var roastRecipe = (await ReadAsync(await parent.PostAsJsonAsync("/v1/recipes", new
        {
            title = roast,
            servings = 4,
            ingredients = new object[] { new { name = "pork shoulder", quantity = 1.5, unit = "kg" } },
            method = new object[] { new { text = "Roast it.", timing = new { kind = "STEP_TIMING_KIND_PER_KG", minutesPerKg = 40 } } },
        }, Ct)))["id"]!.GetValue<string>();
        var roastMeal = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = $"{roastDate:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", recipeId = roastRecipe, servings = 4, serveTime = "18:00" }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{roastMeal["id"]}:cooks", new { personIds = new[] { cook } }, Ct));

        await RunAsync(Local(roastDate, 17, 0)); // not weighed: it can't be worked back
        Assert.DoesNotContain(To(cookPhone), p => p.Title.Contains(roast, StringComparison.Ordinal));

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{roastMeal["id"]}:roast", new { weightGrams = 1500 }, Ct));
        await RunAsync(Local(roastDate, 17, 1));
        var started = Assert.Single(To(cookPhone), p => p.Title == $"Time to start {roast}");
        Assert.Contains("6:00 pm", started.Body);

        // A freezer meal is worked back from the recipe that finishes it: 12 minutes of spaghetti for 18:00 starts at 17:48.
        // One with nothing to finish it has nothing to start.
        var spaghetti = await RecipeAsync(parent, Unique("Cook spaghetti "), 12);
        foreach (var (name, finishRecipeId, expected) in new[] { (Unique("Frozen ragu "), spaghetti, 1), (Unique("Frozen soup "), "", 0) })
        {
            var freezerDate = FreshDay();
            var batch = await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name, portions = 6, finishRecipeId }, Ct));
            var freezerMeal = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
                new { date = $"{freezerDate:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", freezerBatchId = batch["id"]!.GetValue<string>(), servings = 4, serveTime = "18:00" }, Ct));
            await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{freezerMeal["id"]}:cooks", new { personIds = new[] { cook } }, Ct));
            await RunAsync(Local(freezerDate, 17, 48));
            Assert.Equal(expected, To(cookPhone).Count(p => p.Title.StartsWith("Time to start", StringComparison.Ordinal) && p.Title.Contains(name, StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task With_no_cook_named_start_by_goes_to_everyone_who_has_it_on()
    {
        var (parent, _) = await PersonAsync("parent", "Quinn");
        var (child, _) = await PersonAsync("child", "Rory");
        var (off, _) = await PersonAsync("parent", "Sage");
        var phones = (Parent: Endpoint(), Child: Endpoint(), Off: Endpoint());
        await SubscribeAsync(parent, phones.Parent);
        await SubscribeAsync(child, phones.Child);
        await SubscribeAsync(off, phones.Off);
        await ReadAsync(await PreferAsync(off, new { kinds = new[] { new { kind = "start_by", enabled = false } } }));
        var date = FreshDay();
        var title = Unique("Stew ");
        var recipeId = await RecipeAsync(parent, title, 60);
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = $"{date:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", recipeId, servings = 4, serveTime = "18:00" }, Ct));

        await RunAsync(Local(date, 17, 0));

        Assert.Contains(To(phones.Parent), p => p.Title == $"Time to start {title}");
        Assert.Contains(To(phones.Child), p => p.Title == $"Time to start {title}");
        Assert.DoesNotContain(To(phones.Off), p => p.Title.Contains(title, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Thawing_comes_by_each_persons_own_lead_even_days_ahead()
    {
        var (parent, me) = await PersonAsync("parent", "Tarn");
        var (early, _) = await PersonAsync("parent", "Uma");
        var (myPhone, earlyPhone) = (Endpoint(), Endpoint());
        await SubscribeAsync(parent, myPhone);
        await SubscribeAsync(early, earlyPhone);
        await ReadAsync(await PreferAsync(early, new { thawLead = new { daysBefore = 2, time = "08:00" } }));
        var date = FreshDay();
        var name = Unique("Lasagne ");
        var batch = await ReadAsync(await parent.PostAsJsonAsync("/v1/freezer-batches", new { name, portions = 6 }, Ct));
        await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = $"{date:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", freezerBatchId = batch["id"]!.GetValue<string>(), servings = 4 }, Ct));

        // Two days before at 8: the one who asked for it early.
        await RunAsync(Local(date.AddDays(-2), 8, 0));
        var thaw = Assert.Single(To(earlyPhone), p => p.Title.Contains(name, StringComparison.OrdinalIgnoreCase));
        Assert.Equal($"Move the {NotificationRules.InSentence(name)} to the fridge", thaw.Title);
        Assert.Contains("dinner", thaw.Body);
        Assert.Equal($"/plan/{Mise.Server.Plans.Weeks.ToText(Mise.Server.Plans.Weeks.StartOf(date))}/day/{date:yyyy-MM-dd}", thaw.Url);
        Assert.DoesNotContain(To(myPhone), p => p.Title.Contains(name, StringComparison.OrdinalIgnoreCase));

        // The day before at 5 (the default): me, once.
        await RunAsync(Local(date.AddDays(-1), 17, 0));
        await RunAsync(Local(date.AddDays(-1), 17, 1));
        Assert.Single(To(myPhone), p => p.Title.Contains(name, StringComparison.OrdinalIgnoreCase));
        Assert.Single(To(earlyPhone), p => p.Title.Contains(name, StringComparison.OrdinalIgnoreCase));
        _ = me;
    }

    [Fact]
    public async Task A_kitchen_timer_running_out_tells_whoever_set_it()
    {
        var (parent, _) = await PersonAsync("parent", "Vic");
        var (other, _) = await PersonAsync("parent", "Wes");
        var (phone, otherPhone) = (Endpoint(), Endpoint());
        await SubscribeAsync(parent, phone);
        await SubscribeAsync(other, otherPhone);
        var label = Unique("Pasta");
        var timer = await ReadAsync(await parent.PostAsJsonAsync("/v1/kitchen-timers", new { label, durationSeconds = 600 }, Ct));
        var ends = DateTimeOffset.Parse(timer["endsAt"]?.GetValue<string>() ?? timer["endTime"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture);

        await RunAsync(ends.AddSeconds(-5));
        Assert.DoesNotContain(To(phone), p => p.Title.Contains(label, StringComparison.Ordinal));
        await RunAsync(ends.AddSeconds(5));
        await RunAsync(ends.AddSeconds(35));

        Assert.Single(To(phone), p => p.Title == $"{label} is done");
        Assert.DoesNotContain(To(otherPhone), p => p.Title.Contains(label, StringComparison.Ordinal));
        await ReadAsync(await parent.PostAsJsonAsync($"/v1/kitchen-timers/{timer["id"]}:dismiss", new { }, Ct));
    }

    [Fact]
    public async Task A_suggestion_a_vote_and_a_choice_are_told_to_the_others_and_never_to_whoever_did_it()
    {
        var (parent, _) = await PersonAsync("parent", "Xan");
        var (child, _) = await PersonAsync("child", "Yara");
        var (parentPhone, childPhone) = (Endpoint(), Endpoint());
        await SubscribeAsync(parent, parentPhone);
        await SubscribeAsync(child, childPhone);
        var date = FreshDay();
        var title = Unique("Tacos ");
        var recipeId = await RecipeAsync(parent, title, 20);

        var option = await ReadAsync(await parent.PostAsJsonAsync("/v1/meal-entries",
            new { date = $"{date:yyyy-MM-dd}", slot = "MEAL_SLOT_DINNER", recipeId, status = "MEAL_ENTRY_STATUS_CANDIDATE" }, Ct));
        var suggested = await EventuallyAsync(childPhone, $"suggested {title}");
        Assert.Contains("Vote on the plan", suggested.Body);

        await ReadAsync(await child.PostAsJsonAsync($"/v1/meal-entries/{option["id"]}:vote", new { }, Ct));
        var voted = await EventuallyAsync(parentPhone, $"voted for {title}");
        Assert.Contains("1 vote", voted.Body);

        await ReadAsync(await parent.PostAsJsonAsync($"/v1/meal-entries/{option["id"]}:choose", new { }, Ct));
        await EventuallyAsync(childPhone, $"picked {title}");

        // Whoever did it heard nothing of their own doing.
        Assert.DoesNotContain(To(parentPhone), p => p.Title.EndsWith($"suggested {title}", StringComparison.Ordinal) || p.Title.EndsWith($"picked {title}", StringComparison.Ordinal));
        Assert.DoesNotContain(To(childPhone), p => p.Title.EndsWith($"voted for {title}", StringComparison.Ordinal));
    }

    /// <summary>Plan activity is sent in the background after the change commits: waits for it to arrive.</summary>
    private async Task<PushPayload> EventuallyAsync(string endpoint, string ending)
    {
        for (var i = 0; i < 100; i++)
        {
            if (To(endpoint).FirstOrDefault(p => p.Title.EndsWith(ending, StringComparison.Ordinal)) is { } found) return found;
            await Task.Delay(100, Ct);
        }

        throw new Xunit.Sdk.XunitException($"No push ending \"{ending}\" to {endpoint}; got: {string.Join(" | ", To(endpoint).Select(p => p.Title))}");
    }
}
