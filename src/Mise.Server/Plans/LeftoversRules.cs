using System.Globalization;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>
/// Leftovers come from a planned recipe meal eaten 1 to 6 days earlier, in any week. Up to 3 days they keep in the
/// fridge; 4 to 6 days on (a batch cooked once for the week) some portions should be frozen, which is flagged, not refused.
/// </summary>
public static class LeftoversRules
{
    /// <summary>How long leftovers keep in the fridge (food safety): later ones are flagged to freeze some portions.</summary>
    public const int FridgeDays = 3;

    /// <summary>The latest leftovers may come after their meal, with some portions frozen.</summary>
    public const int MaxDays = 6;

    /// <summary>The flag on leftovers more than <see cref="FridgeDays"/> after their meal.</summary>
    public const string FreezeWarning = "Cooked 4+ days earlier — freeze some portions";
    public const int DefaultServings = 4;
    public const string TitlePrefix = "Leftovers: ";

    private static readonly CultureInfo AuEnglish = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>Null when leftovers on <paramref name="leftoversDate"/> may come from the source; else why not.</summary>
    public static string? CheckSource(MealKind sourceKind, MealEntryStatus sourceStatus, DateOnly sourceDate, DateOnly leftoversDate)
    {
        if (sourceKind != MealKind.Recipe) return "Leftovers come from a recipe you cooked.";
        if (sourceStatus != MealEntryStatus.Planned) return "Pick that meal before planning its leftovers.";
        if (leftoversDate <= sourceDate) return "Leftovers have to come after the meal.";
        if (leftoversDate.DayNumber - sourceDate.DayNumber > MaxDays) return $"That's more than {MaxDays} days after the meal: too long, even with some frozen.";
        return null;
    }

    /// <summary>Whether leftovers on <paramref name="leftoversDate"/> are past the fridge's 3 days, so some portions should be frozen.</summary>
    public static bool PastFridge(DateOnly sourceDate, DateOnly leftoversDate) => leftoversDate.DayNumber - sourceDate.DayNumber > FridgeDays;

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
