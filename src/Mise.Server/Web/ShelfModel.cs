using Mise.Contracts.Pantry.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Ui;

namespace Mise.Server.Web;

/// <summary>
/// One thing on the desktop shelf that can be dragged onto the board or added with "+". <c>Pick</c> is what the add
/// form posts (<c>r:</c>, <c>f:</c>, <c>l:</c> or <c>t:</c> + id).
/// </summary>
/// <param name="Note">A takeaway place's usual order, pre-filled into the entry's note.</param>
public sealed record ShelfItem(string Pick, KindTone Kind, IconName Icon, string Title, string Sub, string? Note = null)
{
    /// <summary>The add panel's kind for this pick: recipe, freezer, leftovers or takeaway.</summary>
    public string KindName => AddMealChoices.KindName(AddMealChoices.Kind(null, Pick));
}

/// <summary>The desktop shelf, "Add to the week". While searching only <see cref="SearchResults"/> is filled.</summary>
public sealed record ShelfModel(
    string? Query,
    IReadOnlyList<ShelfItem> UseSoon,
    string? GardenHeading,
    IReadOnlyList<ShelfItem> Garden,
    IReadOnlyList<ShelfItem> Places,
    IReadOnlyList<ShelfItem> SearchResults)
{
    public bool Searching => Query is not null;
}

/// <summary>Builds the shelf from what the API returned. Pure.</summary>
public static class Shelf
{
    /// <summary>The most search results shown.</summary>
    public const int MaxResults = 12;

    /// <summary>The most garden recipes shown.</summary>
    public const int MaxGarden = 4;

    /// <summary>
    /// Use soon: stale freezer batches, then planned recipe meals from the last three days that have no leftovers
    /// planned yet. Garden: recipes matching the in-season garden items. Places: most ordered first. With a query,
    /// only the recipes, places and batches whose name holds it (up to <see cref="MaxResults"/>).
    /// </summary>
    public static ShelfModel Build(string? query, DateOnly today, IReadOnlyList<FreezerBatch> freezer, IReadOnlyList<MealEntry> recentEntries,
        IReadOnlyList<PantryItem> garden, IReadOnlyList<RecipeMatch> matches, IReadOnlyList<TakeawayPlace> places, IReadOnlyList<Recipe> searchRecipes)
    {
        var q = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        var orderedPlaces = places.OrderByDescending(p => p.OrderCount).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList();

        static string PartOf(FreezerBatch b) => b.Part.Length > 0 ? b.Part + " · " : "";

        if (q is not null)
        {
            bool Has(string name) => name.Contains(q, StringComparison.OrdinalIgnoreCase);
            var results = searchRecipes.Where(r => Has(r.Title)).OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).Select(RecipeItem)
                .Concat(orderedPlaces.Where(p => Has(p.Name)).Select(PlaceItem))
                .Concat(freezer.Where(b => b.Portions > 0 && (Has(b.Name) || Has(b.Part))).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(b => new ShelfItem("f:" + b.Id, KindTone.Freezer, IconName.Freezer, b.Name, $"{PartOf(b)}{PlanView.Portions(b.Portions)} left")))
                .Take(MaxResults)
                .ToList();
            return new ShelfModel(q, [], null, [], [], results);
        }

        var useSoon = new List<ShelfItem>();
        foreach (var batch in freezer.Where(b => b.Stale && b.Portions > 0).OrderBy(b => b.FrozenOn, StringComparer.Ordinal))
        {
            var age = Weeks.TryParse(batch.FrozenOn, out var frozen) ? PlanView.Age(frozen, today) : "getting old";
            useSoon.Add(new ShelfItem("f:" + batch.Id, KindTone.Freezer, IconName.Freezer, batch.Name, $"{PartOf(batch)}{PlanView.Portions(batch.Portions)} · {age}"));
        }

        var recent = recentEntries
            .Where(e => e.Status == MealEntryStatus.Planned && e.Kind is MealKind.Recipe or MealKind.Unspecified && e.Leftovers.Count == 0)
            .Select(e => (Entry: e, Date: Weeks.TryParse(e.Date, out var d) ? d : (DateOnly?)null))
            .Where(x => x.Date is { } d && d < today && today.DayNumber - d.DayNumber <= LeftoversRules.FridgeDays)
            .DistinctBy(x => x.Entry.Id)
            .OrderByDescending(x => x.Date).ThenBy(x => x.Entry.Slot);
        foreach (var (entry, date) in recent)
        {
            var d = date!.Value;
            useSoon.Add(new ShelfItem("l:" + entry.Id, KindTone.Leftovers, IconName.Leftovers, $"{entry.RecipeTitle} leftovers",
                $"From {MealText.DayName(d)} · until {MealText.DayName(d.AddDays(LeftoversRules.FridgeDays))}"));
        }

        var inSeason = GardenNames(garden);
        var gardenItems = inSeason.Count == 0
            ? []
            : matches.Take(MaxGarden).Select(m => new ShelfItem("r:" + m.RecipeId, KindTone.Recipe, IconName.Recipe, m.Title, Missing(m.Missing.Count))).ToList();

        return new ShelfModel(null, useSoon, inSeason.Count == 0 ? null : "From the garden: " + string.Join(", ", inSeason), gardenItems,
            orderedPlaces.Select(PlaceItem).ToList(), []);
    }

    /// <summary>The garden items that are ready to pick, lower case, in pantry order.</summary>
    public static IReadOnlyList<string> GardenNames(IEnumerable<PantryItem> items) =>
        items.Where(i => i.Location == PantryLocation.Garden && i.InSeason)
            .Select(i => i.Name.Trim().ToLowerInvariant())
            .Where(n => n.Length > 0)
            .Distinct()
            .ToList();

    private static string Missing(int n) => n switch
    {
        0 => "Have everything",
        1 => "Missing 1 ingredient",
        _ => $"Missing {n} ingredients",
    };

    private static ShelfItem RecipeItem(Recipe r) => new("r:" + r.Id, KindTone.Recipe, IconName.Recipe, r.Title, $"Serves {r.Servings}");

    private static ShelfItem PlaceItem(TakeawayPlace p) =>
        new("t:" + p.Id, KindTone.Takeaway, IconName.Takeaway, p.Name, MealText.Ordered(p.OrderCount), p.Note.Length > 0 ? p.Note : null);
}
