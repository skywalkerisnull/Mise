using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Server.Data;

namespace Mise.Server.Plans;

/// <summary>
/// Marking a planned meal cooked and putting what was cooked extra into the freezer. Shared by
/// <c>CookMealEntry</c> and a cook session's finish, so both do exactly the same. Neither method saves nor opens
/// a transaction: callers own both.
/// </summary>
public sealed class MealCooking(MiseDbContext db, TimeProvider clock)
{
    /// <summary>
    /// Marks the entry cooked and, for a recipe meal with <paramref name="freezePortions"/> above 0, adds a freezer
    /// batch of them frozen on <paramref name="frozenOn"/>. An entry already cooked is left alone: null, no change.
    /// </summary>
    /// <remarks>The entry's <c>Recipe</c> should be loaded, so the batch is named after the recipe's current title.</remarks>
    public async Task<FreezerBatchEntity?> MarkCookedAsync(MealEntryEntity entry, int freezePortions, DateOnly frozenOn, CancellationToken ct)
    {
        if (entry.Cooked) return null;
        entry.Cooked = true;
        // The rest of a pick-and-mix meal was had with it.
        foreach (var dish in await db.MealEntries.Include(m => m.Recipe)
                     .Where(m => m.WithEntryId == entry.Id && m.Status == (short)MealEntryStatus.Planned && !m.Cooked).ToListAsync(ct))
        {
            await MarkCookedAsync(dish, dish.ExtraToFreeze, frozenOn, ct);
        }

        // Any planned meal can be had; only cooking a recipe with extra makes a freezer batch.
        if (entry.Kind != (short)MealKind.Recipe || freezePortions <= 0) return null;
        return await FreezeAsync(entry.Recipe?.Title ?? entry.Title, entry.RecipeId, freezePortions, frozenOn, ct);
    }

    /// <summary>
    /// The recipe cooking a meal cooks: a recipe meal's own; for a freezer meal, the recipe its batch says finishes it
    /// (<c>FreezerBatch</c> should be loaded); else null, nothing to cook.
    /// </summary>
    public static Guid? RecipeToCook(MealEntryEntity entry) => entry.Kind switch
    {
        (short)MealKind.Recipe => entry.RecipeId,
        (short)MealKind.Freezer => entry.FreezerBatch?.FinishRecipeId,
        _ => null,
    };

    /// <summary>Adds a new freezer batch (tracked, not saved).</summary>
    public Task<FreezerBatchEntity> FreezeAsync(string name, Guid? recipeId, int portions, DateOnly frozenOn, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var batch = new FreezerBatchEntity
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            RecipeId = recipeId,
            Portions = portions,
            FrozenOn = frozenOn,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.FreezerBatches.Add(batch);
        return Task.FromResult(batch);
    }
}
