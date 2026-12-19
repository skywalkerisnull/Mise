using System.Globalization;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Web;

/// <summary>What the shopping page sends for a meal's servings and its extra for the freezer. Pure.</summary>
public static class ShoppingServings
{
    /// <summary>
    /// The servings to send for what a parent typed under "Adjust serves…": 0 (follow who's eating) when it's blank, not a
    /// number, or just what who's eating works out to, so servings are never fixed without a change; else 1 to 100.
    /// </summary>
    public static int Typed(MealEntry entry, string? typed)
    {
        if (!int.TryParse(typed?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var servings) || servings < 1) return 0;
        servings = Math.Min(servings, 100);
        return servings == entry.ServingsNeeded ? 0 : servings;
    }

    /// <summary>Extra to freeze after a step of <paramref name="delta"/>: 0 to 100, at least 1 for a meal cooked just for the freezer.</summary>
    public static int Freezer(MealEntry entry, int delta) =>
        Math.Clamp(entry.ExtraToFreeze + Math.Clamp(delta, -100, 100), entry.FreezerCook ? 1 : 0, 100);
}
