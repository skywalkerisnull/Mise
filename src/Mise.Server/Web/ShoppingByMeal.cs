using System.Globalization;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>How the shopping list's items are shown: one combined list (sums across meals), or grouped under each meal.</summary>
public enum ShoppingView
{
    All,
    Meal,
}

/// <summary>One item under a meal in "By meal".</summary>
/// <param name="Amount">The meal's share: "400 g", "some".</param>
/// <param name="AlsoIn">"also in Mon dinner" when other meals use it too; else empty.</param>
public sealed record ShoppingMealRow(ShoppingItem Item, string Amount, string AlsoIn);

/// <summary>A meal's group in "By meal": its heading and its items, the ones to buy first.</summary>
public sealed record ShoppingMealGroup(ShoppingMeal Meal, string Heading, IReadOnlyList<ShoppingMealRow> Rows)
{
    /// <summary>The group's items not yet ticked.</summary>
    public int ToBuy => Rows.Count(r => !r.Item.Checked);
}

/// <summary>The shopping list "By meal", and which view to show. Pure.</summary>
public static class ShoppingByMeal
{
    /// <summary>The cookie that remembers the view, like <c>mise-theme</c>.</summary>
    public const string CookieName = "mise-shopping-view";

    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>
    /// One group per meal that buys something, in the list's (day) order: "Sat 19 · Dinner · Beef curry · Buying for 8", with
    /// that meal's share of each item and the other meals that use it. Ticks are per item, so a tick shows in every meal
    /// and in All items. Items still asked about under "Check you have these" are left out until answered.
    /// </summary>
    public static IReadOnlyList<ShoppingMealGroup> Groups(IReadOnlyList<ShoppingItem> items, IReadOnlyList<ShoppingMeal> meals) =>
    [
        .. meals
            .Where(ShoppingMealText.Buys)
            .Select(m => new ShoppingMealGroup(m, Heading(m), [
                .. items
                    .Where(i => !ShoppingCheckText.Asks(i) && i.EntryIds.Contains(m.Entry.Id))
                    .OrderBy(i => i.Checked)
                    .Select(i => new ShoppingMealRow(i, Share(i, m.Entry.Id), AlsoIn(i, m.Entry.Id, meals))),
            ]))
            .Where(g => g.Rows.Count > 0),
    ];

    /// <summary>The view asked for in the query, else the one remembered in the cookie, else All items.</summary>
    public static ShoppingView ViewFrom(string? query, string? cookie) => Parse(query) ?? Parse(cookie) ?? ShoppingView.All;

    /// <summary>"meal" or "all", for the query and the cookie.</summary>
    public static string Name(ShoppingView view) => view == ShoppingView.Meal ? "meal" : "all";

    public static ShoppingView? Parse(string? text) => text switch
    {
        "meal" => ShoppingView.Meal,
        "all" => ShoppingView.All,
        _ => null,
    };

    private static string Heading(ShoppingMeal meal) =>
        $"{ShoppingMealText.When(meal.Entry)} · {meal.Entry.RecipeTitle} · Buying for {meal.ServingsToBuy}";

    private static string Share(ShoppingItem item, string entryId)
    {
        var share = item.Shares.FirstOrDefault(s => s.EntryId == entryId);
        if (share is null) return PlanView.FormatAmounts(item);
        var amounts = new ShoppingItem { HasUnquantified = share.HasUnquantified };
        amounts.Amounts.AddRange(share.Amounts);
        return PlanView.FormatAmounts(amounts);
    }

    private static string AlsoIn(ShoppingItem item, string entryId, IReadOnlyList<ShoppingMeal> meals)
    {
        var others = item.EntryIds.Where(id => id != entryId)
            .Select(id => meals.FirstOrDefault(m => m.Entry.Id == id)?.Entry)
            .OfType<MealEntry>()
            .Select(e => Weeks.TryParse(e.Date, out var d)
                ? $"{d.ToString("ddd", Au)} {PlanView.SlotName(e.Slot).ToLowerInvariant()}"
                : PlanView.SlotName(e.Slot).ToLowerInvariant())
            .Distinct()
            .ToList();
        return others.Count == 0 ? "" : "also in " + HomeText.JoinAnd(others);
    }
}
