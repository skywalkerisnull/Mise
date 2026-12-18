using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>A plan entry as far as shopping is concerned.</summary>
public sealed record ShoppingCandidate(Guid Id, MealKind Kind, MealEntryStatus Status, DateOnly ShoppingWeek, Guid? LeftoversOf, int Servings, int ExtraToFreeze);

/// <summary>Which entries a week's shopping buys for, and for how many.</summary>
public static class ShoppingSources
{
    /// <summary>
    /// Each PLANNED RECIPE entry shopped in <paramref name="weekStart"/>, mapped to its servings plus extra to
    /// freeze plus the servings of the PLANNED leftovers made from it (whatever week those fall in).
    /// </summary>
    public static IReadOnlyDictionary<Guid, int> ServingsToBuy(DateOnly weekStart, IEnumerable<ShoppingCandidate> entries)
    {
        var all = entries.ToList();
        var result = all
            .Where(e => e.Kind == MealKind.Recipe && e.Status == MealEntryStatus.Planned && e.ShoppingWeek == weekStart)
            .ToDictionary(e => e.Id, e => e.Servings + e.ExtraToFreeze);
        foreach (var leftovers in all.Where(e => e.Kind == MealKind.Leftovers && e.Status == MealEntryStatus.Planned))
        {
            if (leftovers.LeftoversOf is { } source && result.TryGetValue(source, out var servings))
            {
                result[source] = servings + leftovers.Servings;
            }
        }

        return result;
    }
}
