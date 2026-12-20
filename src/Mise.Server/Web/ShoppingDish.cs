using System.Globalization;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>
/// One dish on the shopping page, however many times the week serves it: the same recipe (with the leftovers made from it), the
/// same freezer batch or the same takeaway place. <see cref="Meals"/> is in day order and never empty.
/// </summary>
public sealed record ShoppingDish(IReadOnlyList<ShoppingMeal> Meals)
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>The meal the dish is shown as: the first one cooked, else the first.</summary>
    public MealEntry Entry => (Meals.FirstOrDefault(m => m.Entry.Kind != MealKind.Leftovers) ?? Meals[0]).Entry;

    public int ServingsToBuy => Meals.Sum(m => m.ServingsToBuy);

    public bool Buys => Meals.Any(ShoppingMealText.Buys);

    public IReadOnlyList<string> EntryIds => Meals.Select(m => m.Entry.Id).ToList();

    /// <summary>Extra for the freezer over every time it's cooked.</summary>
    public int ToFreeze => Meals.Where(m => m.Entry.Kind == MealKind.Recipe).Sum(m => m.Entry.ExtraToFreeze);

    /// <summary>The meals still to be cooked from the recipe: the ones whose serves and freezer extra can change.</summary>
    public IReadOnlyList<MealEntry> ToCook => Meals.Select(m => m.Entry).Where(e => e.Kind == MealKind.Recipe && !e.Cooked).ToList();

    /// <summary>Extra for the freezer over the meals still to be cooked: the dish's one stepper.</summary>
    public int ExtraToFreeze => ToCook.Sum(e => e.ExtraToFreeze);

    /// <summary>The least the stepper goes to: a meal cooked just for the freezer keeps a portion.</summary>
    public int MinToFreeze => ToCook.Count(e => e.FreezerCook);

    /// <summary>
    /// The meal a step of the dish's freezer extra changes. More goes with the meal that already has some (else the first
    /// cooked); fewer comes off the last that has any to spare, a freezer cook last of all. Null when there's nothing to take.
    /// </summary>
    public MealEntry? FreezeTarget(int delta) => delta >= 0
        ? ToCook.FirstOrDefault(e => e.ExtraToFreeze > 0) ?? ToCook.FirstOrDefault()
        : ToCook.Where(e => e.ExtraToFreeze > (e.FreezerCook ? 1 : 0)).OrderBy(e => e.FreezerCook).ThenByDescending(e => e.Date, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>"Sat 19 · Dinner", "Sat 19 and Mon 21 · Dinner", "Sat 19 dinner and Mon 21 lunch (leftovers)".</summary>
    public string When
    {
        get
        {
            if (Meals.Count == 1) return ShoppingMealText.When(Entry);
            var oneSlot = Meals.All(m => m.Entry.Slot == Entry.Slot);
            var days = Meals.Select(m =>
            {
                var slot = PlanView.SlotName(m.Entry.Slot).ToLowerInvariant();
                var day = Weeks.TryParse(m.Entry.Date, out var date) ? date.ToString("ddd d", Au) : "";
                var what = m.Entry.FreezerCook ? " (for the freezer)" : m.Entry.Kind == MealKind.Leftovers ? " (leftovers)" : "";
                return (oneSlot ? day : $"{day} {slot}".Trim()) + what;
            }).Distinct().ToList();
            return HomeText.JoinAnd(days) + (oneSlot ? $" · {PlanView.SlotName(Entry.Slot)}" : "");
        }
    }

    /// <summary>A badge per meal, "Sat 19", with what isn't a plain dinner said: "Sun 20 lunch · leftovers".</summary>
    public IReadOnlyList<string> Badges => Meals.Select(m =>
    {
        var day = Weeks.TryParse(m.Entry.Date, out var date) ? date.ToString("ddd d", Au) : "";
        var slot = m.Entry.Slot == MealSlot.Dinner ? "" : " " + PlanView.SlotName(m.Entry.Slot).ToLowerInvariant();
        var what = m.Entry.FreezerCook ? " · for the freezer" : m.Entry.Kind == MealKind.Leftovers && Meals.Count > 1 ? " · leftovers"
            : m.Entry.WithTitle.Length > 0 ? $" · with {m.Entry.WithTitle}" : "";
        return day + slot + what;
    }).Distinct().ToList();

    /// <summary>The week's meals as dishes, in the order each first comes up.</summary>
    public static IReadOnlyList<ShoppingDish> From(IReadOnlyList<ShoppingMeal> meals)
    {
        var byId = meals.GroupBy(m => m.Entry.Id).ToDictionary(g => g.Key, g => g.First().Entry);
        return [.. meals.GroupBy(m => Key(m.Entry, byId)).Select(g =>
            new ShoppingDish([.. g.OrderBy(m => m.Entry.Date, StringComparer.Ordinal).ThenBy(m => MealSlots.Order(m.Entry.Slot))]))];
    }

    private static string Key(MealEntry entry, Dictionary<string, MealEntry> byId) => entry.Kind switch
    {
        // Leftovers go with the meal they're made from; made from another week's, they're a row of their own.
        MealKind.Leftovers => byId.TryGetValue(entry.LeftoversOfEntryId, out var source) && source.Kind != MealKind.Leftovers ? Key(source, byId) : "e:" + entry.Id,
        MealKind.Freezer when entry.FreezerBatchId.Length > 0 => "f:" + entry.FreezerBatchId,
        MealKind.Takeaway when entry.TakeawayPlaceId.Length > 0 => "t:" + entry.TakeawayPlaceId,
        MealKind.Recipe when entry.RecipeId.Length > 0 => "r:" + entry.RecipeId,
        _ => "e:" + entry.Id,
    };
}
