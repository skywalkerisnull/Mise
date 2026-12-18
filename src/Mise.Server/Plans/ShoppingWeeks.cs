namespace Mise.Server.Plans;

/// <summary>Which week's shopping list buys for a meal.</summary>
public static class ShoppingWeeks
{
    /// <summary>
    /// A meal is bought for in its own week. When it moves, it follows to its new week, unless the
    /// week it was bought for is already shopped: then it stays on that list and isn't bought twice.
    /// </summary>
    public static DateOnly AfterMove(DateOnly current, DateOnly newDate, bool currentIsShopped) =>
        currentIsShopped ? current : Weeks.StartOf(newDate);
}
