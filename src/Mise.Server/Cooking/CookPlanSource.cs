using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Cooking.V1;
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
}
