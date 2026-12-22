using Mise.Contracts.Household.V1;
using Mise.Contracts.Notifications.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Notifications;
using Mise.Server.Web.Components.Plan;

namespace Mise.UnitTests.Ui;

public class NotificationComponentTests
{
    private static readonly Person Mum = new() { Id = "p-mum", Name = "Mum" };
    private static readonly Person Ella = new() { Id = "p-ella", Name = "Ella" };
    private static readonly Person Dad = new() { Id = "p-dad", Name = "Dad" };

    private static MealEntry Meal(params string[] cooks)
    {
        var e = new MealEntry { Id = "m1", RecipeTitle = "Lasagne", Kind = MealKind.Recipe, RecipeId = "r1", Status = MealEntryStatus.Planned };
        e.CookPersonIds.AddRange(cooks);
        return e;
    }

    [Fact]
    public async Task A_meal_says_who_is_cooking_and_offers_everyone_as_ticks()
    {
        var root = await UiRenderer.RenderAsync<CooksForm>(new Dictionary<string, object?>
        {
            ["Entry"] = Meal("p-ella", "p-mum"), ["People"] = new[] { Mum, Dad, Ella }, ["Date"] = new DateOnly(2026, 12, 22),
        });

        // In the household's order, whatever order they were ticked in.
        Assert.Equal("Cooking: Mum and Ella", root.QuerySelector(".meal-cooks__summary")!.TextContent);
        var form = root.QuerySelector("form[action='/plan/entries/m1/cooks']")!;
        Assert.Equal("#plan", form.GetAttribute("hx-target"));
        Assert.Equal("2026-12-22", form.QuerySelector("input[name=date]")!.GetAttribute("value"));
        var ticks = form.QuerySelectorAll("input[name=cook]").ToDictionary(i => i.GetAttribute("value")!, i => i.HasAttribute("checked"));
        Assert.Equal(new Dictionary<string, bool> { ["p-mum"] = true, ["p-dad"] = false, ["p-ella"] = true }, ticks);
        Assert.NotNull(form.QuerySelector("button[name=clear][value='1']"));
    }

    [Fact]
    public async Task Nobody_named_asks_and_a_dish_or_a_cooked_meal_offers_nothing_to_change()
    {
        var none = await UiRenderer.RenderAsync<CooksForm>(new Dictionary<string, object?>
        {
            ["Entry"] = Meal(), ["People"] = new[] { Mum }, ["Date"] = new DateOnly(2026, 12, 22),
        });
        Assert.Equal("Who's cooking?", none.QuerySelector(".meal-cooks__summary")!.TextContent);
        Assert.Null(none.QuerySelector("button[name=clear]"));

        var cooked = Meal("p-mum");
        cooked.Cooked = true;
        var had = await UiRenderer.RenderAsync<CooksForm>(new Dictionary<string, object?> { ["Entry"] = cooked, ["People"] = new[] { Mum }, ["Date"] = new DateOnly(2026, 12, 22) });
        Assert.Equal("Cooking: Mum", had.QuerySelector(".meal-cooks__summary")!.TextContent);
        Assert.Null(had.QuerySelector("form"));

        var dish = Meal();
        dish.WithEntryId = "m0";
        var side = await UiRenderer.RenderAsync<CooksForm>(new Dictionary<string, object?> { ["Entry"] = dish, ["People"] = new[] { Mum }, ["Date"] = new DateOnly(2026, 12, 22) });
        Assert.Null(side.QuerySelector(".meal-cooks"));
    }

    [Fact]
    public async Task Every_kind_the_server_lists_is_a_switch_and_the_thaw_lead_is_a_day_and_a_time()
    {
        var preferences = new NotificationPreferences { ThawLead = new ThawLead { DaysBefore = 2, Time = "07:30" } };
        preferences.Kinds.Add(new NotificationKindSetting { Kind = "start_by", Title = "Time to start cooking", Description = "d", Enabled = true });
        preferences.Kinds.Add(new NotificationKindSetting { Kind = "thaw", Title = "Thaw", Description = "d", Enabled = false });
        // A kind this build has never heard of still gets its toggle.
        preferences.Kinds.Add(new NotificationKindSetting { Kind = "shopping_day", Title = "Shopping day", Description = "d", Enabled = true });

        var root = await UiRenderer.RenderAsync<NotificationSettings>(new Dictionary<string, object?> { ["Preferences"] = preferences });

        var form = root.QuerySelector("form#notification-settings[method=post][action='/notifications/preferences']")!;
        Assert.Equal("/notifications/preferences", form.GetAttribute("hx-post"));
        // Under htmx the form stays (it holds what was chosen) and the last change waits for one being saved.
        Assert.Equal("find [data-settings-status]", form.GetAttribute("hx-target"));
        Assert.Equal("this:queue last", form.GetAttribute("hx-sync"));
        Assert.Equal(["start_by", "thaw", "shopping_day"], form.QuerySelectorAll("input[type=hidden][name=kind]").Select(i => i.GetAttribute("value")));
        var switches = form.QuerySelectorAll("input[type=checkbox][role=switch][name=on]").ToDictionary(i => i.GetAttribute("value")!, i => i.HasAttribute("checked"));
        Assert.Equal(new Dictionary<string, bool> { ["start_by"] = true, ["thaw"] = false, ["shopping_day"] = true }, switches);
        Assert.Equal("2", form.QuerySelector("select[name=thawDays] option[selected]")!.GetAttribute("value"));
        Assert.Equal(8, form.QuerySelectorAll("select[name=thawDays] option").Length);
        Assert.Equal("07:30", form.QuerySelector("input[type=time][name=thawTime]")!.GetAttribute("value"));
        Assert.NotNull(form.QuerySelector("button[type=submit]"));
    }

    [Theory]
    [InlineData("test", 2, 0, "Sent to 2 devices. It should show in a moment.")]
    [InlineData("test", 1, 1, "Sent to 1 device; 1 device didn't take it.")]
    [InlineData("test", 0, 1, "It didn't reach any device. Turn notifications on again on the phone.")]
    [InlineData("on", null, null, "Notifications are on for this phone.")]
    [InlineData("whatever", null, null, null)]
    public void The_page_says_what_happened(string done, int? sent, int? failed, string? said) => Assert.Equal(said, NotificationText.Done(done, sent, failed));

    [Fact]
    public void A_device_line_says_its_service_and_when_it_was_added_and_last_reached()
    {
        var device = new PushDevice
        {
            PushService = "web.push.apple.com", Enabled = false,
            CreateTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero)),
            LastSentTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 22, 7, 10, 0, TimeSpan.Zero)),
        };

        Assert.Equal("web.push.apple.com · added 20 Dec · last sent 5:10 pm 22 Dec · turned off",
            NotificationText.DeviceLine(device, TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane")));
    }
}
