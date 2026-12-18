using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>Which week's shopping list buys for a meal.</summary>
public static class ShoppingWeeks
{
    /// <summary>Only planned recipe meals are bought for: options, freezer meals, leftovers and takeaway aren't.</summary>
    public static bool IsBought(MealKind kind, MealEntryStatus status) =>
        kind is MealKind.Recipe && status is MealEntryStatus.Planned;

    /// <summary>
    /// A meal is bought for in its own week. When it moves, it follows to its new week, unless it was
    /// <paramref name="bought"/> for a week that is already shopped: then it stays on that list and isn't bought twice.
    /// Anything not bought (an option, say) always follows, so it is bought in its new week once it's chosen.
    /// </summary>
    public static DateOnly AfterMove(DateOnly current, DateOnly newDate, bool currentIsShopped, bool bought) =>
        bought && currentIsShopped ? current : Weeks.StartOf(newDate);
}
