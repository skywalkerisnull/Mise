using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Data;
using Mise.Server.Recipes;

namespace Mise.Server.Cooking;

/// <summary>Loads what <see cref="CookPlanner"/> works from: a recipe and the roast guide it links, as contracts.</summary>
public static class CookPlanSource
{
    /// <summary>The recipe and its roast guide (null when it links none, or the guide is gone); null when there is no such recipe.</summary>
    public static async Task<(Recipe Recipe, RoastProfile? Profile)?> LoadAsync(MiseDbContext db, Guid recipeId, CancellationToken ct)
    {
        var entity = await db.Recipes.AsNoTracking().Include(r => r.Ingredients).Include(r => r.Steps).AsSplitQuery()
            .FirstOrDefaultAsync(r => r.Id == recipeId, ct);
        if (entity is null) return null;

        RoastProfile? profile = null;
        if (entity.RoastProfileId is { } profileId)
        {
            var p = await db.RoastProfiles.AsNoTracking().Include(x => x.Timings).FirstOrDefaultAsync(x => x.Id == profileId, ct);
            if (p is not null) profile = CookingGrpcService.ToContract(p);
        }

        return (entity.ToContract(), profile);
    }

    /// <summary>A planned meal's picks (null: its recipe's defaults, or no such meal).</summary>
    public static async Task<IngredientPicks?> EntryPicksAsync(MiseDbContext db, Guid mealEntryId, CancellationToken ct) =>
        IngredientPicking.Load(await db.MealEntries.AsNoTracking().Where(m => m.Id == mealEntryId).Select(m => m.Picks).FirstOrDefaultAsync(ct));

    /// <summary>
    /// The other recipes served with a planned meal, still to cook, in course order, with the servings typed for each (null: the meal's).
    /// Those needing a weight of their own can't share its sheet: their titles come back as <c>LeftOut</c>. Each dish's picks
    /// are its own, unless <paramref name="overrides"/> names it (<c>dish_picks</c>: one naming no dish of the meal is ignored).
    /// </summary>
    public static async Task<(IReadOnlyList<(Recipe Recipe, int? Servings, IngredientPicks? Picks)> Dishes, IReadOnlyList<string> LeftOut)> DishesAsync(MiseDbContext db, Guid mealEntryId, CancellationToken ct,
        IEnumerable<DishPicks>? overrides = null)
    {
        var given = new Dictionary<Guid, IngredientPicks?>();
        foreach (var o in overrides ?? []) if (Guid.TryParse(o.MealEntryId, out var dishId)) given[dishId] = o.Picks;
        var rows = await db.MealEntries.AsNoTracking()
            .Where(m => m.WithEntryId == mealEntryId && m.RecipeId != null && !m.Cooked && m.Kind == (short)MealKind.Recipe && m.Status == (short)MealEntryStatus.Planned)
            .OrderBy(m => m.Course).ThenBy(m => m.PlacedAt).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.RecipeId, m.ServingsOverride, m.Picks }).ToListAsync(ct);
        var dishes = new List<(Recipe, int?, IngredientPicks?)>();
        var leftOut = new List<string>();
        foreach (var row in rows)
        {
            if (await LoadAsync(db, row.RecipeId!.Value, ct) is not { } source) continue;
            if (CookPlanner.NeedsWeight(source.Recipe)) leftOut.Add(source.Recipe.Title);
            else dishes.Add((source.Recipe, row.ServingsOverride, given.TryGetValue(row.Id, out var picks) ? picks : IngredientPicking.Load(row.Picks)));
        }

        return (dishes, leftOut);
    }

    /// <summary>What's wrong with a request's <c>dish_picks</c>, if anything (keyed <c>dish_picks</c>).</summary>
    public static string? DishPicksProblem(IReadOnlyCollection<DishPicks> dishPicks) =>
        dishPicks.Count > 20 ? "Give picks for at most 20 dishes."
        : dishPicks.Any(d => d.Picks is { } p && p.Names.Count > IngredientPicking.MaxPicks) ? "Pick at most 100 things."
        : null;
}
