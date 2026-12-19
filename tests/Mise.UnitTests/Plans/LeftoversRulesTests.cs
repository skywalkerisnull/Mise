using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public class LeftoversRulesTests
{
    private static readonly DateOnly Sunday = new(2026, 12, 20);

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(6, true)]
    [InlineData(7, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void Leftovers_may_be_one_to_six_days_after(int daysAfter, bool allowed)
    {
        var message = LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Planned, Sunday, Sunday.AddDays(daysAfter));

        Assert.Equal(allowed, message is null);
    }

    [Fact]
    public void The_messages_say_why()
    {
        Assert.Equal("Leftovers have to come after the meal.",
            LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Planned, Sunday, Sunday));
        Assert.Equal("That's more than 6 days after the meal: too long, even with some frozen.",
            LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Planned, Sunday, Sunday.AddDays(7)));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(6, true)]
    public void Past_three_days_the_leftovers_should_be_frozen(int daysAfter, bool freeze)
    {
        Assert.Equal(freeze, LeftoversRules.PastFridge(Sunday, Sunday.AddDays(daysAfter)));
        Assert.Equal("Cooked 4+ days earlier — freeze some portions", LeftoversRules.FreezeWarning);
    }

    [Fact]
    public void Only_a_planned_recipe_can_have_leftovers()
    {
        foreach (var kind in new[] { MealKind.Freezer, MealKind.Takeaway, MealKind.Leftovers })
        {
            Assert.Equal("Leftovers come from a recipe you cooked.",
                LeftoversRules.CheckSource(kind, MealEntryStatus.Planned, Sunday, Sunday.AddDays(1)));
        }

        Assert.Equal("Pick that meal before planning its leftovers.",
            LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Candidate, Sunday, Sunday.AddDays(1)));
    }

    [Fact]
    public void InUse_names_the_day() =>
        Assert.Equal("Monday's leftovers come from this meal: remove them first.", LeftoversRules.InUseMessage(new DateOnly(2026, 12, 21)));
}
