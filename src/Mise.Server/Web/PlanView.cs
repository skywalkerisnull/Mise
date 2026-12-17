using System.Globalization;
using System.Security.Claims;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Auth;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>What a day card needs: the day, its entries, and (for parents) the recipes to choose from.</summary>
public sealed record DayModel(DateOnly Date, string WeekStart, IReadOnlyList<MealEntry> Entries, PlanChoices Choices, bool IsParent)
{
    public string Id => "d-" + Weeks.ToText(Date);
    public string DateText => Weeks.ToText(Date);
    public string DayName => Date.ToString("dddd", CultureInfo.GetCultureInfo("en-AU"));
    public string ShortDate => Date.ToString("d MMM", CultureInfo.GetCultureInfo("en-AU"));
    public IEnumerable<MealEntry> In(MealSlot slot) =>
        Entries.Where(e => e.Slot == slot).OrderBy(e => e.Status == MealEntryStatus.Candidate ? 1 : 0);
}

public sealed record RecipeOption(string Id, string Title, int Servings);

/// <summary>What a parent can put on the plan: what's in the freezer, and the recipes.</summary>
public sealed record PlanChoices(IReadOnlyList<FreezerBatch> Freezer, IReadOnlyList<RecipeOption> Recipes)
{
    public static readonly PlanChoices None = new([], []);
}

public static class PlanView
{
    public static readonly (MealSlot Slot, string Name)[] Slots =
        [(MealSlot.Breakfast, "Breakfast"), (MealSlot.Lunch, "Lunch"), (MealSlot.Dinner, "Dinner")];

    public static string SlotName(MealSlot slot) => Slots.First(s => s.Slot == slot).Name;

    public static bool IsParent(ClaimsPrincipal user) => user.HasClaim(MiseRoles.ClaimType, MiseRoles.Parent);

    public static async Task<PlanChoices> ChoicesAsync(MiseApiClient api, bool isParent, CancellationToken ct)
    {
        if (!isParent) return PlanChoices.None;
        var recipes = api.ListRecipesAsync(null, ct);
        var freezer = api.ListFreezerBatchesAsync(false, ct);
        return new PlanChoices(
            await freezer,
            (await recipes).Recipes.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).Select(r => new RecipeOption(r.Id, r.Title, r.Servings)).ToList());
    }

    public static IReadOnlyList<DayModel> Days(Week week, PlanChoices choices, bool isParent)
    {
        Weeks.TryParse(week.WeekStart, out var start);
        return Weeks.Days(start)
            .Select(d => new DayModel(d, week.WeekStart, week.Entries.Where(e => e.Date == Weeks.ToText(d)).ToList(), choices, isParent))
            .ToList();
    }

    public static string FormatAmounts(ShoppingItem item)
    {
        var parts = item.Amounts.Select(a => (QuantityFormatter(a.Quantity) + (a.Unit.Length > 0 ? " " + a.Unit : "")).Trim()).ToList();
        if (item.HasUnquantified) parts.Add(parts.Count == 0 ? "some" : "a little extra");
        return string.Join(" + ", parts);
    }

    public static string Portions(int n) => n == 1 ? "1 portion" : $"{n} portions";

    private static string QuantityFormatter(double q) => Recipes.QuantityFormatter.Format(q);
}
