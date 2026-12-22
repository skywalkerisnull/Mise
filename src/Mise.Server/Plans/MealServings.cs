using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Server.Data;
using Mise.Server.Household;

namespace Mise.Server.Plans;

/// <summary>
/// Works out who's eating and the servings of plan entries on read, from the household, its absences and every
/// other meal in the same days and slots. Reads what's saved: save changes before resolving.
/// </summary>
public sealed class MealServings(MiseDbContext db, TimeProvider clock, IConfiguration configuration)
{
    private const short Planned = (short)MealEntryStatus.Planned;
    private const short Skipped = (short)MealEntryStatus.Skipped;
    private const short FreezerKind = (short)MealKind.Freezer;
    private const short RecipeKind = (short)MealKind.Recipe;
    private const short TakeawayKind = (short)MealKind.Takeaway;

    /// <summary>What leftovers, takeaway and a newly planned freezer meal serve while the household has nobody in it.</summary>
    public const int DefaultServings = 4;

    /// <summary>Today, as the plan sees it (for the freezer adjustments that follow who's eating).</summary>
    public DateOnly Today => Weeks.Today(clock, configuration);

    /// <summary>Eating for each given entry, loading the people, the absences and every other entry in their days and slots.</summary>
    public async Task<IReadOnlyDictionary<Guid, Eating>> ResolveAsync(IReadOnlyCollection<MealEntryEntity> entries, CancellationToken ct)
    {
        if (entries.Count == 0) return new Dictionary<Guid, Eating>();
        var ids = entries.Select(e => e.Id).ToHashSet();
        var slots = entries.Select(e => (e.Date, e.Slot)).ToHashSet();
        var from = entries.Min(e => e.Date);
        var until = entries.Max(e => e.Date);
        var dates = entries.Select(e => e.Date).Distinct().ToList();

        // A skipped meal is nobody's dinner, so it doesn't take eaters from the others; it is still worked out itself.
        var rows = (await db.MealEntries.AsNoTracking()
                .Where(m => dates.Contains(m.Date) && (m.Status != Skipped || ids.Contains(m.Id)))
                .Select(m => new
                {
                    m.Id, m.Date, m.Slot, m.Status, m.Kind, m.ServingsOverride, m.PortionsTaken, m.PlacedAt, m.CreatedAt, m.FreezerCook, m.WithEntryId,
                    RecipeServings = m.Recipe != null ? (int?)m.Recipe.Servings : null,
                    BatchPortions = m.FreezerBatch != null ? (int?)m.FreezerBatch.Portions : null,
                })
                .ToListAsync(ct))
            .Where(r => slots.Contains((r.Date, r.Slot)))
            .ToList();
        var rowIds = rows.Select(r => r.Id).ToList();
        var eaters = (await db.MealEntryEaters.AsNoTracking().Where(x => rowIds.Contains(x.EntryId)).ToListAsync(ct))
            .ToLookup(x => x.EntryId, x => x.PersonId);
        var household = await db.People.AsNoTracking()
            .OrderBy(p => p.Role).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new Diner(p.Id, p.Portion))
            .ToListAsync(ct);
        var away = (await db.Absences.AsNoTracking()
                .Where(a => a.Date >= from && a.Date <= until)
                .Select(a => new { a.PersonId, a.Date, a.Slot })
                .ToListAsync(ct))
            .ToLookup(a => (a.Date, a.Slot), a => a.PersonId);

        var result = new Dictionary<Guid, Eating>();
        foreach (var slot in rows.GroupBy(r => (r.Date, r.Slot)))
        {
            var meals = slot.OrderBy(r => r.PlacedAt).ThenBy(r => r.CreatedAt).ThenBy(r => r.Id).Select(r => new SlotMeal(
                r.Id,
                (MealEntryStatus)r.Status,
                eaters[r.Id].ToHashSet(),
                r.ServingsOverride,
                r.Kind switch
                {
                    RecipeKind => r.RecipeServings ?? DefaultServings,
                    // A planned freezer meal holding portions serves what it took; one just planned or chosen (none
                    // taken yet), and an option, up to 4 of what's left.
                    FreezerKind when r.Status == Planned && r.PortionsTaken > 0 => r.PortionsTaken,
                    FreezerKind => Math.Clamp(r.BatchPortions ?? 0, 1, DefaultServings),
                    _ => DefaultServings,
                }, r.FreezerCook, r.WithEntryId)).ToList();
            foreach (var (id, eating) in WhoIsEating.Resolve(meals, household, away[slot.Key].ToHashSet()))
            {
                if (ids.Contains(id)) result[id] = eating;
            }
        }

        return result;
    }

    /// <summary>
    /// Moves portions between the planned, uncooked freezer meals without typed servings in the given days and slots
    /// (today or later) and their batches, so each holds what who's eating needs: fewer eaters put portions back, more
    /// take what's left. Call it inside the caller's transaction, after saving the change that moved who's eating.
    /// </summary>
    public async Task ReconcileFreezerAsync(IEnumerable<(DateOnly Date, short Slot)> slots, CancellationToken ct)
    {
        var today = Today;
        var wanted = slots.Where(s => s.Date >= today).ToHashSet();
        if (wanted.Count == 0) return;
        var dates = wanted.Select(s => s.Date).Distinct().ToList();
        var entries = (await AdjustableFreezerMeals().Where(m => dates.Contains(m.Date)).ToListAsync(ct))
            .Where(m => wanted.Contains((m.Date, m.Slot)))
            .ToList();
        await ReconcileAsync(entries, ct);
    }

    /// <summary>
    /// <see cref="ReconcileFreezerAsync"/> for every day from today: for changes to the household itself (a portion
    /// edited, someone removed or merged).
    /// </summary>
    public async Task ReconcileFreezerFromTodayAsync(CancellationToken ct)
    {
        var today = Today;
        await ReconcileAsync(await AdjustableFreezerMeals().Where(m => m.Date >= today).ToListAsync(ct), ct);
    }

    /// <summary>Freezer meals whose portions follow who's eating: planned, not yet had, servings not typed.</summary>
    private IQueryable<MealEntryEntity> AdjustableFreezerMeals() =>
        db.MealEntries.Where(m => m.Status == Planned && m.Kind == FreezerKind && !m.Cooked && m.ServingsOverride == null && m.FreezerBatchId != null);

    private async Task ReconcileAsync(List<MealEntryEntity> entries, CancellationToken ct)
    {
        if (entries.Count == 0) return;
        var eating = await ResolveAsync(entries, ct);
        // Batches locked in one order, so two changes at once can't deadlock or both take the last portion.
        var batchIds = entries.Select(e => e.FreezerBatchId!.Value).Distinct().Order().ToList();
        var left = new Dictionary<Guid, int>();
        foreach (var batchId in batchIds)
        {
            var portions = await db.Database
                .SqlQuery<int>($"SELECT portions AS \"Value\" FROM freezer_batches WHERE id = {batchId} FOR UPDATE")
                .ToListAsync(ct);
            // A batch that's gone has nothing left to give, and nowhere to put portions back.
            if (portions.Count == 1) left[batchId] = portions[0];
        }

        var moved = false;
        foreach (var entry in entries.OrderBy(e => e.Date).ThenBy(e => e.Slot).ThenBy(e => e.CreatedAt).ThenBy(e => e.Id))
        {
            var batchId = entry.FreezerBatchId!.Value;
            if (!left.TryGetValue(batchId, out var inBatch)) continue;
            var taken = FreezerPortions.Adjust(entry.PortionsTaken, eating[entry.Id].Needed, inBatch);
            var change = taken - entry.PortionsTaken;
            if (change == 0) continue;

            // Guarded, as taking for a new meal is: never below nothing, never over the batch limit.
            var updated = await db.FreezerBatches
                .Where(b => b.Id == batchId && b.Portions >= change)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.Portions, b => Math.Min(100, b.Portions - change)).SetProperty(b => b.UpdatedAt, clock.GetUtcNow()), ct);
            if (updated == 0) continue;
            left[batchId] = Math.Min(100, inBatch - change);
            entry.PortionsTaken = taken;
            moved = true;
        }

        if (moved) await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The allergies and dislikes of who's eating each entry, found in its recipe: the recipe itself, the recipe its
    /// freezer batch was made from (and the one that finishes it), or the recipe of the meal its leftovers come from. Takeaway and freezer meals with
    /// no recipe have none.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<FoodWarning>>> WarningsAsync(
        IReadOnlyCollection<MealEntryEntity> entries, IReadOnlyDictionary<Guid, Eating> eating, CancellationToken ct)
    {
        var result = entries.ToDictionary(e => e.Id, _ => (IReadOnlyList<FoodWarning>)[]);
        var ids = entries.Where(e => e.Kind != TakeawayKind).Select(e => e.Id).ToList();
        if (ids.Count == 0) return result;
        // A freezer meal's finishing recipe ("Cook spaghetti") is eaten too.
        var rows = await db.MealEntries.AsNoTracking()
            .Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, RecipeId = m.RecipeId ?? m.FreezerBatch!.RecipeId ?? m.LeftoversOf!.RecipeId, FinishId = m.FreezerBatch!.FinishRecipeId })
            .ToListAsync(ct);
        var recipes = rows
            .Select(m => (m.Id, Recipes: new[] { m.RecipeId, m.FinishId }.Where(r => r != null).Select(r => r!.Value).Distinct().ToList()))
            .Where(m => m.Recipes.Count > 0)
            .ToList();
        if (recipes.Count == 0) return result;

        var warnings = await FoodWarningsAsync(recipes.SelectMany(r => r.Recipes).Distinct().ToList(), null, ct);
        foreach (var (entryId, recipeIds) in recipes)
        {
            var eaters = eating.TryGetValue(entryId, out var e) ? e.PersonIds.Select(p => p.ToString()).ToHashSet() : [];
            result[entryId] = recipeIds.SelectMany(r => warnings[r]).Where(w => eaters.Contains(w.PersonId)).Distinct().ToList();
        }

        return result;
    }

    /// <summary>
    /// The allergy and dislike warnings for each recipe (see <see cref="FoodWarnings.Find"/>), for the given people or,
    /// when <paramref name="personIds"/> is null, everyone in the household. Recipes that don't exist have none.
    /// </summary>
    public async Task<ILookup<Guid, FoodWarning>> FoodWarningsAsync(IReadOnlyCollection<Guid> recipeIds, IReadOnlyCollection<Guid>? personIds, CancellationToken ct)
    {
        var query = db.People.AsNoTracking();
        if (personIds is not null) query = query.Where(p => personIds.Contains(p.Id));
        // EF can't translate predicates over the text[] columns, so people without foods are dropped here.
        var people = (await query.Select(p => new PersonFoods(p.Id, p.Name, p.Allergies, p.Dislikes)).ToListAsync(ct))
            .Where(p => p.Allergies.Count > 0 || p.Dislikes.Count > 0)
            .ToList();
        if (people.Count == 0 || recipeIds.Count == 0) return Array.Empty<FoodWarning>().ToLookup(_ => Guid.Empty);
        var ingredients = (await db.Set<RecipeIngredientEntity>().AsNoTracking()
                .Where(i => recipeIds.Contains(i.RecipeId))
                .OrderBy(i => i.RecipeId).ThenBy(i => i.Position)
                .Select(i => new { i.RecipeId, i.Name })
                .ToListAsync(ct))
            .ToLookup(i => i.RecipeId, i => i.Name);
        return recipeIds.Distinct()
            .SelectMany(id => FoodWarnings.Find(id, ingredients[id].ToList(), people).Select(w => (id, w)))
            .ToLookup(x => x.id, x => x.w);
    }

    /// <summary>The servings an entry shows: what a planned freezer meal took out of its batch, else what who's eating works out to.</summary>
    public static int ServingsOf(MealEntryEntity entry, Eating eating) =>
        entry is { Kind: FreezerKind, Status: Planned } ? entry.PortionsTaken : eating.Servings;

    /// <summary>
    /// The servings a freezer meal's finishing recipe is bought and cooked for: everyone it should feed (typed servings, else
    /// who's eating), even when the batch ran short; the portions taken when that works out to nobody.
    /// </summary>
    public static int FinishServings(MealEntryEntity entry, Eating eating) =>
        entry.ServingsOverride ?? (eating.Needed > 0 ? eating.Needed : entry.PortionsTaken);
}
