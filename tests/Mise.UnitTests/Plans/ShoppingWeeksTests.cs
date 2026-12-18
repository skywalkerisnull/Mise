using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public sealed class ShoppingWeeksTests
{
    private static readonly DateOnly Week = new(2026, 12, 19);

    [Fact]
    public void A_meal_follows_to_its_new_week_unless_its_old_week_was_shopped()
    {
        Assert.Equal(new DateOnly(2026, 12, 26), ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 29), currentIsShopped: false));
        Assert.Equal(Week, ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 29), currentIsShopped: true));
        Assert.Equal(Week, ShoppingWeeks.AfterMove(Week, new DateOnly(2026, 12, 24), currentIsShopped: false));
    }

    [Fact]
    public void A_meal_moved_back_from_a_later_week_follows_too()
    {
        Assert.Equal(Week, ShoppingWeeks.AfterMove(new DateOnly(2026, 12, 26), new DateOnly(2026, 12, 20), currentIsShopped: false));
    }
}
