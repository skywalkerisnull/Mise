using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>Someone in the household and the portion they eat.</summary>
public sealed record Diner(Guid Id, decimal Portion);

/// <summary>A meal in one day and slot, as who's eating sees it.</summary>
/// <param name="EaterIds">Who a parent said is eating; empty means "everyone else home" for the first such meal, nobody for later ones.</param>
/// <param name="ServingsOverride">Servings a parent typed, which win over who's eating.</param>
/// <param name="FallbackServings">What it serves while the household has nobody in it yet.</param>
/// <param name="With">The meal it's served with, for a dish of a pick-and-mix meal: it feeds whoever that meal does.</param>
/// <param name="FreezerCook">Cooked just for the freezer: nobody eats it, so it serves nobody and takes nobody from the slot.</param>
public sealed record SlotMeal(Guid Id, MealEntryStatus Status, IReadOnlyCollection<Guid> EaterIds, int? ServingsOverride, int FallbackServings,
    bool FreezerCook = false, Guid? With = null);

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
    /// A meal with named eaters gets those of them who are home. Everyone else home (not named on a planned meal in the
    /// slot) defaults onto the first planned meal with nobody named, in <paramref name="slot"/>'s order; a later meal with
    /// nobody named gets nobody, so two meals never both buy for everyone. An option with nobody named gets the rest only
    /// while no planned meal has taken them, as it would once chosen (it joins the end of the slot). With nobody in the
    /// household, each meal serves its fallback. A dish served with another meal feeds that meal's eaters, unless it names its own,
    /// and takes nobody from the slot.
    /// </summary>
    /// <param name="slot">The slot's meals in their order: the order they were put there.</param>
    public static IReadOnlyDictionary<Guid, Eating> Resolve(IReadOnlyList<SlotMeal> slot, IReadOnlyList<Diner> household, IReadOnlySet<Guid> away)
    {
        var home = household.Where(d => !away.Contains(d.Id)).ToList();
        // A meal cooked just for the freezer is nobody's meal: it takes nobody and serves nothing.
        var planned = slot.Where(m => m.Status == MealEntryStatus.Planned && !m.FreezerCook && m.With is null).ToList();
        var named = planned.SelectMany(m => m.EaterIds).ToHashSet();
        var rest = home.Where(d => !named.Contains(d.Id)).ToList();
        var takesTheRest = planned.FirstOrDefault(m => m.EaterIds.Count == 0)?.Id;
        var result = new Dictionary<Guid, Eating>();
        // Dishes last: they feed whoever the meal they're served with does.
        foreach (var meal in slot.OrderBy(m => m.With is not null))
        {
            if (meal.FreezerCook)
            {
                result[meal.Id] = new Eating([], 0, 0, false);
                continue;
            }

            if (meal.With is { } with && result.TryGetValue(with, out var main))
            {
                var own = meal.EaterIds.Count > 0;
                var dishEaters = own ? home.Where(d => meal.EaterIds.Contains(d.Id)).Select(d => d.Id).ToList() : main.PersonIds;
                // Cooking the roast for 8 means mash for 8.
                var dishNeeds = own ? ServingsFor(home.Where(d => dishEaters.Contains(d.Id)).Select(d => d.Portion)) : main.Servings;
                result[meal.Id] = new Eating(dishEaters, dishNeeds, meal.ServingsOverride ?? dishNeeds, meal.ServingsOverride is not null);
                continue;
            }

            var eaters = meal.EaterIds.Count > 0 ? home.Where(d => meal.EaterIds.Contains(d.Id)).ToList()
                : meal.Id == takesTheRest || (meal.Status != MealEntryStatus.Planned && takesTheRest is null) ? rest
                : [];
            var needed = household.Count == 0 ? meal.FallbackServings : ServingsFor(eaters.Select(d => d.Portion));
            result[meal.Id] = new Eating(eaters.Select(d => d.Id).ToList(), needed, meal.ServingsOverride ?? needed, meal.ServingsOverride is not null);
        }

        return result;
    }

    /// <summary>Portions added up and rounded up; 0 for nobody.</summary>
    public static int ServingsFor(IEnumerable<decimal> portions) => (int)decimal.Ceiling(portions.Sum());
}
