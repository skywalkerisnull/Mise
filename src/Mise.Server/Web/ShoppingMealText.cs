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
    /// What the meal adds beyond its servings ("+4 to freeze · +3 for leftovers Wed"), or why it buys nothing. Empty for a
    /// recipe meal bought for just its servings.
    /// </summary>
    public static string Adds(ShoppingMeal meal)
    {
        var entry = meal.Entry;
        switch (entry.Kind)
        {
            case MealKind.Freezer: return "Nothing to buy: it's in the freezer";
            case MealKind.Takeaway: return "Nothing to buy: takeaway";
            case MealKind.Leftovers:
                return Weeks.TryParse(entry.LeftoversSourceDate, out var source) ? $"Bought with {MealText.DayName(source)}'s meal" : "Nothing to buy";
        }

        if (meal.ServingsToBuy == 0) return "Nothing to buy";
        var parts = new List<string>();
        if (entry.ExtraToFreeze > 0) parts.Add($"+{entry.ExtraToFreeze} to freeze");
        parts.AddRange(entry.Leftovers.Select(l =>
            Weeks.TryParse(l.Date, out var day) ? $"+{l.Servings} for leftovers {day.ToString("ddd", Au)}" : $"+{l.Servings} for leftovers"));
        return string.Join(" · ", parts);
    }

    /// <summary>Whether the meal buys anything (a recipe meal someone is eating).</summary>
    public static bool Buys(ShoppingMeal meal) => meal.Entry.Kind == MealKind.Recipe && meal.ServingsToBuy > 0;

    /// <summary>"3 to buy": the unticked items the meal uses; "Nothing left to buy" once they're all ticked.</summary>
    public static string ToBuy(string entryId, IEnumerable<ShoppingItem> items)
    {
        var count = items.Count(i => !i.Checked && i.EntryIds.Contains(entryId));
        return count == 0 ? "Nothing left to buy" : $"{count} to buy";
    }

    /// <summary>"1 serving", "5 servings".</summary>
    public static string Servings(int n) => n == 1 ? "1 serving" : $"{n} servings";
}
