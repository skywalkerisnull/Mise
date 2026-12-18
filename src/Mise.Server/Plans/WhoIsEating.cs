using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>Someone in the household and the portion they eat.</summary>
public sealed record Diner(Guid Id, decimal Portion);

/// <summary>A meal in one day and slot, as who's eating sees it.</summary>
/// <param name="EaterIds">Who a parent said is eating; empty means "everyone else home".</param>
/// <param name="ServingsOverride">Servings a parent typed, which win over who's eating.</param>
/// <param name="FallbackServings">What it serves while the household has nobody in it yet.</param>
public sealed record SlotMeal(Guid Id, MealEntryStatus Status, IReadOnlyCollection<Guid> EaterIds, int? ServingsOverride, int FallbackServings);

/// <summary>Who is eating a meal and what it serves.</summary>
/// <param name="PersonIds">Who is eating, in the household's order.</param>
/// <param name="Needed">The servings who's eating works out to.</param>
/// <param name="Servings">What it serves: the typed servings, else <paramref name="Needed"/>.</param>
/// <param name="Fixed">Whether the servings were typed.</param>
public sealed record Eating(IReadOnlyList<Guid> PersonIds, int Needed, int Servings, bool Fixed);

/// <summary>Works out who's eating each meal in a slot, and its servings, from people, absences and eaters.</summary>
public static class WhoIsEating
{
    /// <summary>
    /// Everyone home eats. A meal with named eaters gets those of them who are home; a meal with none gets
    /// everyone home who isn't named on a planned meal in the slot. With nobody in the household, each meal
    /// serves its fallback.
    /// </summary>
    public static IReadOnlyDictionary<Guid, Eating> Resolve(IReadOnlyList<SlotMeal> slot, IReadOnlyList<Diner> household, IReadOnlySet<Guid> away)
    {
        var home = household.Where(d => !away.Contains(d.Id)).ToList();
        var named = slot.Where(m => m.Status == MealEntryStatus.Planned).SelectMany(m => m.EaterIds).ToHashSet();
        var result = new Dictionary<Guid, Eating>();
        foreach (var meal in slot)
        {
            var eaters = meal.EaterIds.Count > 0
                ? home.Where(d => meal.EaterIds.Contains(d.Id)).ToList()
                : home.Where(d => !named.Contains(d.Id)).ToList();
            var needed = household.Count == 0 ? meal.FallbackServings : ServingsFor(eaters.Select(d => d.Portion));
            result[meal.Id] = new Eating(eaters.Select(d => d.Id).ToList(), needed, meal.ServingsOverride ?? needed, meal.ServingsOverride is not null);
        }

        return result;
    }

    /// <summary>Portions added up and rounded up; 0 for nobody.</summary>
    public static int ServingsFor(IEnumerable<decimal> portions) => (int)decimal.Ceiling(portions.Sum());
}
