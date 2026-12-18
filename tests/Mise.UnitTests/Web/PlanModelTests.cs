using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Web;

public class PlanModelTests
{
    private static PlanModel Build(Week week, DateOnly today, bool isParent = true, Week? previous = null, IReadOnlyList<FreezerBatch>? freezer = null) =>
        PlanView.Build(week, previous, today, isParent, freezer ?? [], null);

    [Fact]
    public void Tonight_is_todays_planned_dinner_and_the_rest_are_later_days()
    {
        var model = Build(Week(), Saturday);

        Assert.True(model.ContainsToday);
        Assert.NotNull(model.Tonight);
        Assert.Equal(Saturday, model.Tonight.Date);
        Assert.Equal("Rosso's Pizza", model.Tonight.Planned(MealSlot.Dinner)[0].RecipeTitle);
        Assert.Equal(
            [new(2026, 12, 20), new(2026, 12, 21), new(2026, 12, 22), new(2026, 12, 23), new(2026, 12, 24), new DateOnly(2026, 12, 25)],
            model.RestOfWeek.Select(d => d.Date));
        Assert.Equal(7, model.Days.Count);
        Assert.Equal("d-2026-12-24", model.Days[5].Id);
        Assert.Equal(["Chicken tacos", "Zucchini fritters"], model.Days[5].Options(MealSlot.Dinner).Select(e => e.RecipeTitle));
        Assert.Equal("This week", model.WeekLabel);
        Assert.Equal("19 – 25 December", model.WeekTitle);
    }

    [Fact]
    public void Other_weeks_show_all_seven_days_with_a_title()
    {
        var next = new Week { WeekStart = "2026-12-26" };
        var model = Build(next, Saturday);

        Assert.False(model.ContainsToday);
        Assert.Null(model.Tonight);
        Assert.Equal(7, model.RestOfWeek.Count);
        Assert.Equal("26 December – 1 January", model.WeekTitle);
        Assert.Equal("Next week", model.WeekLabel);
        Assert.True(model.IsEmpty);

        Assert.Equal("Last week", Build(PreviousWeek(), Saturday).WeekLabel);
        Assert.Null(Build(new Week { WeekStart = "2027-01-02" }, Saturday).WeekLabel);
    }

    [Fact]
    public void The_morning_after_asks_parents_about_last_nights_dinner()
    {
        var monday = new DateOnly(2026, 12, 21);
        Assert.Equal("roast", Build(Week(), monday).AskAbout?.Id);
        Assert.Null(Build(Week(), monday, isParent: false).AskAbout);

        var cooked = Week();
        cooked.Entries.Single(e => e.Id == "roast").Cooked = true;
        Assert.Null(Build(cooked, monday).AskAbout);

        Assert.Equal("fish", Build(Week(), Saturday, previous: PreviousWeek()).AskAbout?.Id);
        Assert.Null(Build(new Week { WeekStart = "2026-12-26" }, Saturday, previous: PreviousWeek()).AskAbout); // only on this week
    }

    [Fact]
    public void Skipped_meals_are_kept_but_not_planned()
    {
        var week = new Week { WeekStart = "2026-12-26" };
        var skipped = Entry("skip", "2026-12-27", "Lasagne", MealKind.Recipe, MealEntryStatus.Skipped);
        skipped.Reason = "Didn't happen";
        week.Entries.Add(skipped);

        var model = Build(week, Saturday);
        var sunday = model.Days[1];
        Assert.Empty(sunday.Planned(MealSlot.Dinner));
        Assert.Equal("skip", Assert.Single(sunday.Skipped(MealSlot.Dinner)).Id);
        Assert.True(model.IsEmpty);
    }

    [Fact]
    public void Stale_freezer_batches_are_flagged_to_use_soon()
    {
        var korma = new FreezerBatch { Id = "k", Name = "Chicken korma", Portions = 3, FrozenOn = "2026-08-10", Stale = true };
        var fresh = new FreezerBatch { Id = "s", Name = "Soup", Portions = 2, FrozenOn = "2026-12-01" };
        Assert.Equal(["Chicken korma"], Build(Week(), Saturday, freezer: [korma, fresh]).UseSoonFreezer.Select(b => b.Name));
    }
}
