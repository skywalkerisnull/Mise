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
    /// The weight and doneness to cook a meal's own recipe at: what's given, else what the planned meal keeps
    /// (<c>MealEntry.weight_grams</c>). A doneness given alone still wins over the kept one.
    /// </summary>
    public static (int Grams, Doneness Doneness) RoastOr(int grams, Doneness doneness, MealEntryEntity? entry, Recipe recipe, RoastProfile? profile)
    {
        if (grams != 0 || entry is null || !CookPlanner.NeedsWeight(recipe)
            || Plans.MealRoasts.Stored(entry.WeightGrams, entry.Doneness, profile) is not { } kept) return (grams, doneness);
        return (kept.Grams, doneness == Doneness.Unspecified ? kept.Doneness : doneness);
    }

    /// <summary>
    /// The other recipes served with a planned meal, still to cook, in course order, with the servings typed for each (null: the meal's).
    /// One needing a weight of its own shares the meal's sheet only when its planned meal keeps one (<c>MealEntry.weight_grams</c>),
    /// cooked with that weight, its doneness and its guide; the rest come back as <c>LeftOut</c> (their titles). Each dish's picks
    /// are its own, unless <paramref name="overrides"/> names it (<c>dish_picks</c>: one naming no dish of the meal is ignored).
    /// </summary>
    public static async Task<(IReadOnlyList<PlanDish> Dishes, IReadOnlyList<string> LeftOut)> DishesAsync(MiseDbContext db, Guid mealEntryId, CancellationToken ct,
        IEnumerable<DishPicks>? overrides = null)
    {
        var given = new Dictionary<Guid, IngredientPicks?>();
        foreach (var o in overrides ?? []) if (Guid.TryParse(o.MealEntryId, out var dishId)) given[dishId] = o.Picks;
        var rows = await db.MealEntries.AsNoTracking()
            .Where(m => m.WithEntryId == mealEntryId && m.RecipeId != null && !m.Cooked && m.Kind == (short)MealKind.Recipe && m.Status == (short)MealEntryStatus.Planned)
            .OrderBy(m => m.Course).ThenBy(m => m.PlacedAt).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.RecipeId, m.ServingsOverride, m.Picks, m.WeightGrams, m.Doneness }).ToListAsync(ct);
        var dishes = new List<PlanDish>();
        var leftOut = new List<string>();
        foreach (var row in rows)
        {
            if (await LoadAsync(db, row.RecipeId!.Value, ct) is not { } source) continue;
            var picks = given.TryGetValue(row.Id, out var p) ? p : IngredientPicking.Load(row.Picks);
            if (!CookPlanner.NeedsWeight(source.Recipe)) dishes.Add(new PlanDish(row.Id, source.Recipe, null, row.ServingsOverride, picks, 0, Doneness.Unspecified));
            else if (Plans.MealRoasts.Stored(row.WeightGrams, row.Doneness, source.Profile) is { } roast)
                dishes.Add(new PlanDish(row.Id, source.Recipe, source.Profile, row.ServingsOverride, picks, roast.Grams, roast.Doneness));
            else leftOut.Add(source.Recipe.Title);
        }

        return (dishes, leftOut);
    }

    /// <summary>A dish's input to <see cref="CookPlanner.Together"/>: the main's clock, its own recipe, servings (else
    /// <paramref name="each"/>), picks, and (a roast dish) its own guide, weight and doneness.</summary>
    public static CookPlanInput Input(CookPlanInput main, PlanDish dish, int each) => main with
    {
        Recipe = dish.Recipe, Profile = dish.Profile, Servings = dish.Servings ?? each, WeightGrams = dish.WeightGrams, Doneness = dish.Doneness, Picks = dish.Picks,
    };

    /// <summary>The most <c>extra_dishes</c> one cook takes.</summary>
    public const int MaxExtraDishes = 10;

    /// <summary>
    /// A request's <c>extra_dishes</c> (the start sheet's "Cook with…"): each recipe loaded with its guide, its weight and doneness
    /// checked as the main's are. Errors are keyed <c>extra_dishes</c>; the dishes come back in the order given.
    /// </summary>
    public static async Task<(IReadOnlyList<PlanDish> Dishes, string? Problem)> ExtraDishesAsync(MiseDbContext db, Guid mainRecipeId,
        IReadOnlyCollection<AdHocDish> extra, CancellationToken ct)
    {
        if (extra.Count == 0) return ([], null);
        if (extra.Count > MaxExtraDishes) return ([], $"Cook at most {MaxExtraDishes} other dishes with it.");
        var dishes = new List<PlanDish>();
        var seen = new HashSet<Guid> { mainRecipeId };
        foreach (var dish in extra)
        {
            if (!Guid.TryParse(dish.RecipeId, out var id) || await LoadAsync(db, id, ct) is not { } source) return ([], "We can't find one of those recipes.");
            if (!seen.Add(id)) return ([], id == mainRecipeId ? "That's the recipe being cooked: choose another to cook with it." : $"The {source.Recipe.Title} is in twice.");
            if (dish.Servings is < 0 or > 100) return ([], "Servings must be between 1 and 100.");
            if (dish.Picks is { } p && p.Names.Count > IngredientPicking.MaxPicks) return ([], "Pick at most 100 things.");
            var grams = 0;
            var doneness = Doneness.Unspecified;
            var profile = (RoastProfile?)null;
            if (CookPlanner.NeedsWeight(source.Recipe))
            {
                if (dish.WeightGrams is < 100 or > 15000) return ([], $"Weigh the {source.Recipe.Title} between 0.1 and 15 kg.");
                grams = dish.WeightGrams;
                profile = source.Profile;
                if (profile is not null)
                {
                    if (CookPlanner.DonenessError(profile, dish.Doneness) is { } wrong) return ([], $"{source.Recipe.Title}: {wrong}");
                    doneness = RoastCalculator.DonenessOr(profile, dish.Doneness);
                }
            }

            dishes.Add(new PlanDish(Guid.Empty, source.Recipe, profile, dish.Servings > 0 ? dish.Servings : null, dish.Picks, grams, doneness));
        }

        return (dishes, null);
    }

    /// <summary>What's wrong with a request's <c>dish_picks</c>, if anything (keyed <c>dish_picks</c>).</summary>
    public static string? DishPicksProblem(IReadOnlyCollection<DishPicks> dishPicks) =>
        dishPicks.Count > 20 ? "Give picks for at most 20 dishes."
        : dishPicks.Any(d => d.Picks is { } p && p.Names.Count > IngredientPicking.MaxPicks) ? "Pick at most 100 things."
        : null;
}

/// <summary>One of a meal's other dishes to cook with it (<see cref="CookPlanSource.DishesAsync"/>).</summary>
/// <param name="Profile">Its roast guide, when it is a roast cooked with its stored weight; null otherwise.</param>
/// <param name="Servings">Typed for the dish; null: the meal's.</param>
/// <param name="WeightGrams">Its stored weight when its recipe asks for one; 0 otherwise.</param>
/// <param name="EntryId">Its planned meal; empty for one of a request's <c>extra_dishes</c>.</param>
public sealed record PlanDish(Guid EntryId, Recipe Recipe, RoastProfile? Profile, int? Servings, IngredientPicks? Picks, int WeightGrams, Doneness Doneness);
