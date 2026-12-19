using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

/// <summary>One meal planned over several days: cook once (then leftovers), cook each time, or from the freezer.</summary>
public class MealBatchesTests
{
    private static readonly DateOnly Saturday = new(2026, 12, 19);

    private static BatchDay Dinner(int day) => new(Saturday.AddDays(day), MealSlot.Dinner);

    private static BatchDay Lunch(int day) => new(Saturday.AddDays(day), MealSlot.Lunch);

    [Fact]
    public void Days_are_put_in_order_and_repeats_dropped()
    {
        var ordered = MealBatches.Order([Dinner(3), Lunch(3), Dinner(1), Dinner(3)]);

        Assert.Equal([Dinner(1), Lunch(3), Dinner(3)], ordered);
    }

    [Fact]
    public void Cook_once_cooks_on_the_first_day_and_the_rest_are_leftovers()
    {
        var plan = MealBatches.Plan(MealKind.Recipe, cookOnce: true, MealBatches.Order([Dinner(3), Dinner(1), Dinner(2)]));

        Assert.Equal([BatchRole.Cook, BatchRole.Leftovers, BatchRole.Leftovers], plan.Select(p => p.Role));
        Assert.Equal(Dinner(1), plan[0].Day);
    }

    [Fact]
    public void Cook_each_time_cooks_every_day_and_a_freezer_meal_comes_out_each_day()
    {
        var days = MealBatches.Order([Dinner(1), Dinner(2)]);

        Assert.All(MealBatches.Plan(MealKind.Recipe, cookOnce: false, days), p => Assert.Equal(BatchRole.Cook, p.Role));
        Assert.All(MealBatches.Plan(MealKind.Freezer, cookOnce: true, days), p => Assert.Equal(BatchRole.Freezer, p.Role));
    }

    [Fact]
    public void Cook_once_servings_cover_every_day_plus_extra_to_freeze()
    {
        // Monday's cook for 4, Tuesday's leftovers for 3 (Ella's out), Wednesday's for 4, and 2 to freeze.
        Assert.Equal(13, MealBatches.CookServings([4, 3, 4], extraToFreeze: 2));
        Assert.Equal(4, MealBatches.CookServings([4], extraToFreeze: 0));
    }

    [Fact]
    public void Cook_once_needs_the_other_days_after_the_cooking_day_and_within_six_days()
    {
        Assert.Null(MealBatches.CookOnceProblem(MealBatches.Order([Lunch(2), Lunch(3), Lunch(4), Lunch(5), Lunch(6)])));
        Assert.Null(MealBatches.CookOnceProblem(MealBatches.Order([Dinner(0), Dinner(6)])));

        Assert.Equal("Cook once: the other days have to come after the day it's cooked (Saturday). Pick other days or cook each time.",
            MealBatches.CookOnceProblem(MealBatches.Order([Lunch(0), Dinner(0)])));
        Assert.Equal("Cook once covers up to 6 days after it's cooked: Saturday 26 is 7 days on. Pick fewer days or cook each time.",
            MealBatches.CookOnceProblem(MealBatches.Order([Dinner(0), Dinner(7)])));
    }

    [Fact]
    public void Past_three_days_cook_once_flags_the_leftovers_to_freeze()
    {
        var plan = MealBatches.Plan(MealKind.Recipe, cookOnce: true, MealBatches.Order([Dinner(0), Dinner(3), Dinner(4)]));

        Assert.Equal([false, false, true], plan.Select(p => p.PastFridge));
    }

    [Fact]
    public void Some_days_are_needed_and_not_too_many()
    {
        Assert.Equal("Tick at least one day.", MealBatches.CheckDays([]));
        Assert.Null(MealBatches.CheckDays([Dinner(0)]));
        Assert.Equal("That's a lot of days: keep it to 14.", MealBatches.CheckDays(Enumerable.Range(0, 8).SelectMany(d => new[] { Lunch(d), Dinner(d) }).ToList()));
    }

    [Fact]
    public void A_freezer_batch_must_hold_enough_for_every_day()
    {
        Assert.Null(MealBatches.FreezerShort("Lasagne", portionsLeft: 8, [4, 4], allDinners: true));
        Assert.Equal("Only 4 portions of Lasagne left — enough for 2 nights.",
            MealBatches.FreezerShort("Lasagne", portionsLeft: 4, [2, 2, 2], allDinners: true));
        Assert.Equal("Only 5 portions of Soup left — enough for 1 meal.",
            MealBatches.FreezerShort("Soup", portionsLeft: 5, [4, 4, 4], allDinners: false));
        Assert.Equal("Only 1 portion of Soup left — not enough for one meal.",
            MealBatches.FreezerShort("Soup", portionsLeft: 1, [4], allDinners: true));
        Assert.Equal("There's no Soup left in the freezer.", MealBatches.FreezerShort("Soup", portionsLeft: 0, [1], allDinners: true));
    }
}
