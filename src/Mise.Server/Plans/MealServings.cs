using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Server.Data;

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

    /// <summary>What leftovers and takeaway serve while the household has nobody in it.</summary>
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
                    m.Id, m.Date, m.Slot, m.Status, m.Kind, m.ServingsOverride, m.PortionsTaken, m.CreatedAt,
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
            var meals = slot.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Select(r => new SlotMeal(
                r.Id,
                (MealEntryStatus)r.Status,
                eaters[r.Id].ToHashSet(),
                r.ServingsOverride,
                r.Kind switch
                {
                    RecipeKind => r.RecipeServings ?? DefaultServings,
                    // A planned freezer meal serves what it took; an option, up to 4 of what's left.
                    FreezerKind when r.Status == Planned => r.PortionsTaken,
                    FreezerKind => Math.Clamp(r.BatchPortions ?? 0, 1, DefaultServings),
                    _ => DefaultServings,
                })).ToList();
            foreach (var (id, eating) in WhoIsEating.Resolve(meals, household, away[slot.Key].ToHashSet()))
            {
                if (ids.Contains(id)) result[id] = eating;
            }
        }

        return result;
    }

    /// <summary>The servings an entry shows: what a planned freezer meal took out of its batch, else what who's eating works out to.</summary>
    public static int ServingsOf(MealEntryEntity entry, Eating eating) =>
        entry is { Kind: FreezerKind, Status: Planned } ? entry.PortionsTaken : eating.Servings;
}
