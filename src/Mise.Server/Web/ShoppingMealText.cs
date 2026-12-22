using System.Globalization;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>The shopping page's "This week's meals" copy (en-AU). Pure.</summary>
public static class ShoppingMealText
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>"Tue 22 · Dinner".</summary>
    public static string When(MealEntry entry) =>
        Weeks.TryParse(entry.Date, out var date) ? $"{date.ToString("ddd d", Au)} · {PlanView.SlotName(entry.Slot)}" : PlanView.SlotName(entry.Slot);

    /// <summary>Who's eating: "Mum and Sam", "Everyone" (the whole household), "Nobody's eating"; empty with no household.</summary>
    public static string Eating(MealEntry entry, IReadOnlyList<Person> people)
    {
        if (people.Count == 0) return "";
        var eating = Eaters.Of(entry, people);
        if (eating.Count == 0) return "Nobody's eating";
        return eating.Count == people.Count ? "Everyone" : HomeText.JoinAnd(eating.Select(p => p.Name));
    }

    /// <summary>
    /// Who the meal feeds, from who's eating: "Feeds 4 · Everyone", "Feeds 2 · Mum and Sam", "Feeds nobody · Nobody's eating";
    /// with no household, "Feeds 4" (what it serves). A meal cooked just for the freezer: "Freezer cook · 8 portions".
    /// </summary>
    public static string Feeds(MealEntry entry, IReadOnlyList<Person> people)
    {
        if (entry.FreezerCook) return $"Freezer cook · {Portions(entry.ExtraToFreeze)}";
        if (people.Count == 0) return entry.Servings == 0 ? "Feeds nobody" : $"Feeds {entry.Servings}";
        var needed = entry.ServingsFixed ? entry.ServingsNeeded : entry.Servings;
        return $"{(needed == 0 ? "Feeds nobody" : $"Feeds {needed}")} · {Eating(entry, people)}";
    }

    /// <summary>"+3 for leftovers Wed" for each planned leftovers meal made from it, joined; empty with none.</summary>
    public static string Leftovers(MealEntry entry) => string.Join(" · ", entry.Leftovers.Select(l =>
        Weeks.TryParse(l.Date, out var day) ? $"+{l.Servings} for leftovers {day.ToString("ddd", Au)}" : $"+{l.Servings} for leftovers"));

    /// <summary>Whether a parent typed servings that differ from what who's eating works out to.</summary>
    public static bool ServingsChanged(MealEntry entry) => entry.ServingsFixed && entry.Servings != entry.ServingsNeeded;

    /// <summary>"Cooking 6 serves (you changed this)".</summary>
    public static string Cooking(MealEntry entry) => $"Cooking {Serves(entry.Servings)} (you changed this)";

    /// <summary>Extra for the freezer: "None", "+1 portion", "+4 portions".</summary>
    public static string Freezer(int extra) => extra == 0 ? "None" : $"+{Portions(extra)}";

    /// <summary>"Buying for 8 serves": what it feeds, plus leftovers, plus extra for the freezer.</summary>
    public static string BuyingFor(int servings) => $"Buying for {Serves(servings)}";

    /// <summary>Why a meal buys nothing ("Nothing to buy: takeaway"); empty for a recipe meal that buys.</summary>
    public static string Adds(ShoppingMeal meal) => meal.Entry.Kind switch
    {
        // What finishes it is bought (ShoppingListBuilder via the API): say what that is.
        MealKind.Freezer when meal.Entry.FinishRecipeId.Length > 0 => $"Still needs: {meal.Entry.FinishRecipeTitle}",
        MealKind.Freezer => "Nothing to buy: it's in the freezer",
        MealKind.Takeaway => "Nothing to buy: takeaway",
        MealKind.Note => "Nothing to buy: no recipe",
        MealKind.Leftovers => Weeks.TryParse(meal.Entry.LeftoversSourceDate, out var source) ? $"Bought with {MealText.DayName(source)}'s meal" : "Nothing to buy",
        _ => meal.ServingsToBuy == 0 ? "Nothing to buy" : "",
    };

    private static string Serves(int n) => n == 1 ? "1 serve" : $"{n} serves";

    private static string Portions(int n) => n == 1 ? "1 portion" : $"{n} portions";

    /// <summary>Whether the meal buys anything (a recipe meal someone is eating, or a freezer meal's finishing recipe).</summary>
    public static bool Buys(ShoppingMeal meal) =>
        (meal.Entry.Kind == MealKind.Recipe || meal.Entry is { Kind: MealKind.Freezer, FinishRecipeId.Length: > 0 }) && meal.ServingsToBuy > 0;

    /// <summary>"3 to buy": the unticked items the meals use, each counted once; "Nothing left to buy" once they're all ticked.</summary>
    public static string ToBuy(IReadOnlyCollection<string> entryIds, IEnumerable<ShoppingItem> items)
    {
        var count = items.Count(i => !i.Checked && i.EntryIds.Any(entryIds.Contains));
        return count == 0 ? "Nothing left to buy" : $"{count} to buy";
    }

    /// <summary>"1 serving", "5 servings".</summary>
    public static string Servings(int n) => n == 1 ? "1 serving" : $"{n} servings";
}
