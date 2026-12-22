using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;
using Mise.Server.Notifications;

namespace Mise.UnitTests.Notifications;

public class NotificationRulesTests
{
    private static readonly TimeZoneInfo Brisbane = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
    private static readonly TimeSpan Plus10 = TimeSpan.FromHours(10);

    private static DateTimeOffset At(int day, int hour, int minute) => new(2026, 12, day, hour, minute, 0, Plus10);

    [Fact]
    public void Start_by_says_so_15_minutes_ahead_and_again_at_the_time()
    {
        var times = NotificationRules.StartByTimes(At(22, 17, 10));

        Assert.Equal([(At(22, 16, 55), true), (At(22, 17, 10), false)], times);
    }

    [Theory]
    [InlineData(0, true)]      // just due
    [InlineData(9, true)]      // a little late (a restart) is still worth it
    [InlineData(11, false)]    // too late to be any use
    [InlineData(-1, false)]    // not yet
    public void A_start_by_is_sent_while_it_is_still_some_use(int minutesLate, bool due)
    {
        var at = At(22, 17, 10);
        Assert.Equal(due, NotificationRules.IsDue(at, at.AddMinutes(minutesLate), NotificationRules.Grace(NotificationKinds.StartBy)));
    }

    [Fact]
    public void Timers_have_minutes_of_grace_and_thawing_hours()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), NotificationRules.Grace(NotificationKinds.CookTimers));
        Assert.Equal(TimeSpan.FromHours(12), NotificationRules.Grace(NotificationKinds.Thaw));
    }

    [Fact]
    public void Thawing_comes_the_day_before_at_five_unless_said_otherwise()
    {
        var due = NotificationRules.ThawAt(new DateOnly(2026, 12, 24), ThawLeadSetting.Default, Brisbane);

        Assert.Equal(At(23, 17, 0), due);
    }

    [Fact]
    public void A_lead_can_be_more_than_a_day_and_at_any_time_of_day()
    {
        var lead = new ThawLeadSetting(3, new TimeOnly(7, 30));

        Assert.Equal(At(21, 7, 30), NotificationRules.ThawAt(new DateOnly(2026, 12, 24), lead, Brisbane));
        // On the day itself, in the morning.
        Assert.Equal(At(24, 8, 0), NotificationRules.ThawAt(new DateOnly(2026, 12, 24), new ThawLeadSetting(0, new TimeOnly(8, 0)), Brisbane));
    }

    [Fact]
    public void A_kind_never_set_follows_its_own_default_even_one_added_later()
    {
        var later = new NotificationKind("shopping_reminder", "Shopping day", "", DefaultOn: false);
        var noisy = new NotificationKind("everything", "Everything", "", DefaultOn: true);
        var set = new Dictionary<string, bool> { [NotificationKinds.Thaw.Id] = false };

        Assert.False(NotificationRules.IsOn(later, set));
        Assert.True(NotificationRules.IsOn(noisy, set));
        Assert.False(NotificationRules.IsOn(NotificationKinds.Thaw, set));
        Assert.True(NotificationRules.IsOn(NotificationKinds.StartBy, set));
    }

    [Fact]
    public void Every_kind_is_listed_once_and_on_by_default()
    {
        Assert.Equal(NotificationKinds.All.Count, NotificationKinds.All.Select(k => k.Id).Distinct().Count());
        Assert.All(NotificationKinds.All, k => Assert.Matches("^[a-z_]{1,40}$", k.Id));
        Assert.Equal(["start_by", "cook_timers", "plan_activity", "thaw"], NotificationKinds.All.Select(k => k.Id));
        Assert.All(NotificationKinds.All, k => Assert.True(k.DefaultOn));
        Assert.Same(NotificationKinds.Thaw, NotificationKinds.Find("thaw"));
        Assert.Null(NotificationKinds.Find("nope"));
    }

    [Fact]
    public void A_meals_cooks_get_it_when_named_and_everyone_who_has_it_on_when_not()
    {
        Guid mum = Guid.NewGuid(), dad = Guid.NewGuid(), ella = Guid.NewGuid();
        var haveOn = new[] { mum, ella };

        // Named: only them, and only those with it on (Dad turned it off).
        Assert.Equal([mum], NotificationRules.Recipients([mum, dad], haveOn));
        // Nobody named: everyone with it on.
        Assert.Equal([mum, ella], NotificationRules.Recipients([], haveOn));
    }

    [Fact]
    public void Whoever_did_it_is_never_told()
    {
        Guid mum = Guid.NewGuid(), ella = Guid.NewGuid();

        Assert.Equal([mum], NotificationRules.Recipients([], [mum, ella], actor: ella));
        Assert.Empty(NotificationRules.Recipients([ella], [mum, ella], actor: ella));
    }

    [Fact]
    public void A_cook_says_when_the_oven_goes_on_and_off()
    {
        var bake = new Recipe { Id = "bake", Title = "Bake", Servings = 4 };
        bake.Method.Add(new RecipeStep { Text = "Bake.", Appliance = Appliance.Oven, Celsius = 180, Timing = new StepTiming { Kind = StepTimingKind.Fixed, Minutes = 40 } });
        var plan = CookPlanner.Plan(new CookPlanInput(bake, null, 4, 0, Doneness.Unspecified, At(20, 18, 0), null, At(20, 12, 0)));

        var alerts = NotificationRules.CookAlerts(plan, null);

        Assert.Equal(["17:00 Turn the oven on to 180 °C", "18:00 Turn the oven off"],
            alerts.Select(a => $"{a.At.ToOffset(Plus10):HH:mm} {a.Title}"));
        Assert.Equal(2, alerts.Select(a => a.Key).Distinct().Count());
    }

    [Fact]
    public void A_roast_says_its_own_oven_on_turn_down_and_out_to_rest()
    {
        var profile = new RoastProfile
        {
            Id = "rib-eye", Name = "Beef", OvenC = 180, BenchMinutes = 60, InitialMinutes = 20, InitialNote = "220°C to brown", RestMinutes = 20,
            Timings = { new RoastTiming { Doneness = Doneness.MediumRare, MinutesPerKg = 22, TargetCoreC = 54 } },
        };
        var roast = new Recipe { Id = "roast", Title = "Rib eye", Servings = 6, RoastProfileId = "rib-eye" };
        roast.Method.Add(new RecipeStep { Text = "Into the oven", Timing = new StepTiming { Kind = StepTimingKind.RoastGuide, RoastStage = RoastStage.Oven } });
        var plan = CookPlanner.Plan(new CookPlanInput(roast, profile, 6, 2000, Doneness.MediumRare, At(20, 19, 0), null, At(20, 12, 0)));

        var titles = NotificationRules.CookAlerts(plan, profile).Select(a => a.Title).ToList();

        Assert.Contains("Turn the oven on to 220 °C", titles);
        Assert.Contains("Into the oven at 220 °C", titles);
        Assert.Contains("Turn the oven down to 180 °C", titles);
        Assert.Contains("Out to rest", titles);
    }

    [Theory]
    [InlineData(22, MealSlot.Dinner, "tonight")]
    [InlineData(22, MealSlot.Lunch, "today's lunch")]
    [InlineData(23, MealSlot.Dinner, "tomorrow's dinner")]
    [InlineData(25, MealSlot.Dinner, "Friday's dinner")]
    [InlineData(31, MealSlot.Breakfast, "breakfast on Thu 31 Dec")]
    public void A_meals_day_is_said_plainly(int day, MealSlot slot, string said) =>
        Assert.Equal(said, NotificationRules.When(new DateOnly(2026, 12, day), slot, new DateOnly(2026, 12, 22)));

    [Theory]
    [InlineData("Lasagne", "lasagne")]
    [InlineData("BBQ ribs", "BBQ ribs")]
    [InlineData("beef stew", "beef stew")]
    public void A_name_reads_in_the_middle_of_a_sentence(string name, string said) => Assert.Equal(said, NotificationRules.InSentence(name));
}
