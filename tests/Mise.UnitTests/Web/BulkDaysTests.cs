using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>The add sheet's "Which days?": parsing what's ticked, the quick picks and stepping the week.</summary>
public class BulkDaysTests
{
    private static readonly DateOnly Saturday = new(2026, 12, 19);

    [Fact]
    public void Days_post_as_date_and_slot_and_bad_ones_are_dropped()
    {
        var days = BulkDays.Parse(["2026-12-21:3", "2026-12-20:2", "2026-12-21:3", "nonsense", "2026-12-22:9", null]);

        Assert.Equal([new BatchDay(new(2026, 12, 20), MealSlot.Lunch), new BatchDay(new(2026, 12, 21), MealSlot.Dinner)], days);
        Assert.Equal("2026-12-21:3", BulkDays.Format(days[1]));
    }

    [Fact]
    public void Two_and_three_nights_are_dinners_in_a_row_from_the_day_opened()
    {
        var sunday = Saturday.AddDays(1);

        Assert.Equal([new BatchDay(sunday, MealSlot.Dinner), new BatchDay(sunday.AddDays(1), MealSlot.Dinner)],
            BulkDays.Quick(BulkDays.TwoNights, sunday, Saturday, Saturday));
        Assert.Equal(3, BulkDays.Quick(BulkDays.ThreeNights, sunday, Saturday, Saturday)!.Count);
        Assert.Null(BulkDays.Quick("plan", sunday, Saturday, Saturday));
    }

    [Fact]
    public void Weekday_lunches_are_monday_to_friday_of_the_week_shown_from_today()
    {
        var lunches = BulkDays.Quick(BulkDays.WeekdayLunches, Saturday, Saturday, today: Saturday)!;
        Assert.Equal(Enumerable.Range(21, 5).Select(d => new BatchDay(new(2026, 12, d), MealSlot.Lunch)), lunches);

        // On a Wednesday, the lunches already past aren't ticked; next week's are all there.
        var wednesday = new DateOnly(2026, 12, 23);
        Assert.Equal([23, 24, 25], BulkDays.Lunches(Saturday, wednesday).Select(l => l.Date.Day));
        Assert.Equal(5, BulkDays.Lunches(Saturday.AddDays(7), wednesday).Count);
    }

    [Fact]
    public void The_picker_steps_up_to_three_weeks_ahead_and_never_back_past_the_day_opened()
    {
        Assert.Equal(Saturday.AddDays(7), BulkDays.StepWeek(BulkDays.NextWeek, Saturday, Saturday));
        Assert.Equal(Saturday, BulkDays.StepWeek(BulkDays.PreviousWeek, Saturday, Saturday));
        Assert.Equal(Saturday.AddDays(21), BulkDays.StepWeek(BulkDays.NextWeek, Saturday.AddDays(21), Saturday));
        Assert.Equal(Saturday.AddDays(7), BulkDays.Clamp(Saturday.AddDays(9), Saturday));
    }

    [Fact]
    public void Steps_are_quick_picks_and_week_moves()
    {
        Assert.True(BulkDays.IsStep(BulkDays.ThreeNights));
        Assert.True(BulkDays.IsStep(BulkDays.NextWeek));
        Assert.False(BulkDays.IsStep("plan"));
        Assert.False(BulkDays.IsStep(null));
    }

    [Fact]
    public void A_count_says_nights_for_dinners_else_days()
    {
        Assert.Equal("3 nights", BulkDays.Count(BulkDays.Nights(Saturday, 3)));
        Assert.Equal("5 days", BulkDays.Count(BulkDays.Lunches(Saturday, Saturday)));
        Assert.Equal("Mon 21 lunch", BulkDays.Short(new BatchDay(new(2026, 12, 21), MealSlot.Lunch)));
    }
}
