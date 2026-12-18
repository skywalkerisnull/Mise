using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public class LeftoversRulesTests
{
    private static readonly DateOnly Sunday = new(2026, 12, 20);

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    public void The_fridge_window_is_one_to_three_days_after(int daysAfter, bool allowed)
    {
        var message = LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Planned, Sunday, Sunday.AddDays(daysAfter));

        Assert.Equal(allowed, message is null);
    }

    [Fact]
    public void The_messages_say_why()
    {
        Assert.Equal("Leftovers have to come after the meal.",
            LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Planned, Sunday, Sunday));
        Assert.Equal("That's more than 3 days after the meal: too long in the fridge.",
            LeftoversRules.CheckSource(MealKind.Recipe, MealEntryStatus.Planned, Sunday, Sunday.AddDays(4)));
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
