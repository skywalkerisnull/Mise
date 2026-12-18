using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public sealed class ShoppingWeeksTests
{
    private static readonly DateOnly Week = new(2026, 12, 19);

    [Fact]
    public void A_meal_follows_to_its_new_week_unless_its_old_week_was_shopped()
    {
        Assert.Equal(new DateOnly(2026, 12, 26), ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 29), currentIsShopped: false, bought: true));
        Assert.Equal(Week, ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 29), currentIsShopped: true, bought: true));
        Assert.Equal(Week, ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 24), currentIsShopped: false, bought: true));
    }

    [Fact]
    public void A_meal_moved_back_from_a_later_week_follows_too()
    {
        Assert.Equal(Week, ShoppingWeeks.AfterMove(new DateOnly(2026, 12, 26), new DateOnly(2026, 12, 20), currentIsShopped: false, bought: true));
    }

    [Fact]
    public void An_entry_that_was_never_bought_follows_its_new_date_even_out_of_a_shopped_week()
    {
        Assert.Equal(new DateOnly(2026, 12, 26), ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 29), currentIsShopped: true, bought: false));
    }

    [Fact]
    public void Only_planned_recipe_meals_are_bought()
    {
        Assert.True(ShoppingWeeks.IsBought(Mise.Contracts.Plans.V1.MealKind.Recipe, Mise.Contracts.Plans.V1.MealEntryStatus.Planned));
        Assert.False(ShoppingWeeks.IsBought(Mise.Contracts.Plans.V1.MealKind.Recipe, Mise.Contracts.Plans.V1.MealEntryStatus.Candidate));
        Assert.False(ShoppingWeeks.IsBought(Mise.Contracts.Plans.V1.MealKind.Freezer, Mise.Contracts.Plans.V1.MealEntryStatus.Planned));
        Assert.False(ShoppingWeeks.IsBought(Mise.Contracts.Plans.V1.MealKind.Leftovers, Mise.Contracts.Plans.V1.MealEntryStatus.Planned));
    }
}
