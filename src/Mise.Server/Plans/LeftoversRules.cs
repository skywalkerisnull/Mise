using System.Globalization;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>
/// Leftovers come from a planned recipe meal eaten 1 to 3 days earlier (fridge safety), in any week.
/// </summary>
public static class LeftoversRules
{
    public const int FridgeDays = 3;
    public const int DefaultServings = 4;
    public const string TitlePrefix = "Leftovers: ";

    private static readonly CultureInfo AuEnglish = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>Null when leftovers on <paramref name="leftoversDate"/> may come from the source; else why not.</summary>
    public static string? CheckSource(MealKind sourceKind, MealEntryStatus sourceStatus, DateOnly sourceDate, DateOnly leftoversDate)
    {
        if (sourceKind != MealKind.Recipe) return "Leftovers come from a recipe you cooked.";
        if (sourceStatus != MealEntryStatus.Planned) return "Pick that meal before planning its leftovers.";
        if (leftoversDate <= sourceDate) return "Leftovers have to come after the meal.";
        if (leftoversDate.DayNumber - sourceDate.DayNumber > FridgeDays) return $"That's more than {FridgeDays} days after the meal: too long in the fridge.";
        return null;
    }

    /// <summary>Why a meal can't be removed while leftovers on <paramref name="leftoversDate"/> come from it.</summary>
    public static string InUseMessage(DateOnly leftoversDate) =>
        $"{leftoversDate.ToString("dddd", AuEnglish)}'s leftovers come from this meal: remove them first.";

    /// <summary>"Leftovers: Roast chicken", within the title column's 200 characters.</summary>
    public static string Title(string sourceTitle)
    {
        var title = TitlePrefix + sourceTitle;
        return title.Length > 200 ? title[..200] : title;
    }
}
