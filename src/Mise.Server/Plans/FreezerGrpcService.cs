using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;

namespace Mise.Server.Plans;

/// <summary>Hand-written handlers behind the generated <c>FreezerService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class FreezerGrpcService(MiseDbContext db, TimeProvider clock, IConfiguration configuration) : FreezerService.FreezerServiceBase
{
    /// <summary>Frozen longer than this, a batch is flagged to eat soon.</summary>
    public const int StaleAfterMonths = 3;

    public const int MaxPart = 100;

    public override async Task<ListFreezerBatchesResponse> ListFreezerBatches(ListFreezerBatchesRequest request, ServerCallContext context)
    {
        var batches = await db.FreezerBatches.AsNoTracking().Include(b => b.FinishRecipe)
            .Where(b => request.IncludeEmpty || b.Portions > 0)
            .OrderBy(b => b.FrozenOn).ThenBy(b => b.CreatedAt)
            .ToListAsync(context.CancellationToken);
        var today = Weeks.Today(clock, configuration);
        var response = new ListFreezerBatchesResponse();
        response.Batches.AddRange(batches.Select(b => ToContract(b, today)));
        return response;
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateFreezerBatchResponse> CreateFreezerBatch(CreateFreezerBatchRequest request, ServerCallContext context)
    {
        var input = request.Batch ?? throw RpcErrors.Invalid("batch", "A batch is required.");
        var now = clock.GetUtcNow();
        var entity = new FreezerBatchEntity { Id = Guid.CreateVersion7(), Name = "", CreatedAt = now };
        await ApplyAsync(entity, input, requirePortions: true, context.CancellationToken);
        db.FreezerBatches.Add(entity);
        await db.SaveChangesAsync(context.CancellationToken);
        return new CreateFreezerBatchResponse { Batch = ToContract(entity, Weeks.Today(clock, configuration)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UpdateFreezerBatchResponse> UpdateFreezerBatch(UpdateFreezerBatchRequest request, ServerCallContext context)
    {
        var input = request.Batch ?? throw RpcErrors.Invalid("batch", "A batch is required.");
        var id = Guid.TryParse(input.Id, out var guid) ? guid : throw RpcErrors.NotFound("Freezer batch");
        var entity = await db.FreezerBatches.FirstOrDefaultAsync(b => b.Id == id, context.CancellationToken)
            ?? throw RpcErrors.NotFound("Freezer batch");
        await ApplyAsync(entity, input, requirePortions: false, context.CancellationToken);
        await db.SaveChangesAsync(context.CancellationToken);
        return new UpdateFreezerBatchResponse { Batch = ToContract(entity, Weeks.Today(clock, configuration)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteFreezerBatchResponse> DeleteFreezerBatch(DeleteFreezerBatchRequest request, ServerCallContext context)
    {
        var id = Guid.TryParse(request.Id, out var guid) ? guid : throw RpcErrors.NotFound("Freezer batch");
        if (await db.FreezerBatches.Where(b => b.Id == id).ExecuteDeleteAsync(context.CancellationToken) == 0)
        {
            throw RpcErrors.NotFound("Freezer batch");
        }

        return new DeleteFreezerBatchResponse();
    }

    private async Task ApplyAsync(FreezerBatchEntity entity, FreezerBatch input, bool requirePortions, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>();
        var name = input.Name.Trim();
        Guid? recipeId = null;
        if (input.RecipeId.Length > 0)
        {
            if (Guid.TryParse(input.RecipeId, out var rid)
                && await db.Recipes.AsNoTracking().Where(r => r.Id == rid).Select(r => r.Title).FirstOrDefaultAsync(ct) is { } title)
            {
                recipeId = rid;
                if (name.Length == 0) name = title;
            }
            else
            {
                errors["recipe_id"] = "That recipe doesn't exist.";
            }
        }

        Guid? finishId = null;
        RecipeEntity? finish = null;
        if (input.FinishRecipeId.Length > 0)
        {
            if (Guid.TryParse(input.FinishRecipeId, out var fid) && await db.Recipes.FirstOrDefaultAsync(r => r.Id == fid, ct) is { } found)
            {
                finishId = fid;
                finish = found;
            }
            else
            {
                errors["finish_recipe_id"] = "That recipe doesn't exist.";
            }
        }

        if (name.Length == 0 && !errors.ContainsKey("recipe_id")) errors["name"] = "Say what's in the freezer, or choose its recipe.";
        if (name.Length > 200) errors["name"] = "Keep the name under 200 characters.";
        if (input.Portions is < 0 or > 100 || (requirePortions && input.Portions == 0)) errors["portions"] = "Portions must be between 1 and 100.";
        var frozenOn = Weeks.Today(clock, configuration);
        if (input.FrozenOn.Length > 0 && !Weeks.TryParse(input.FrozenOn, out frozenOn)) errors["frozen_on"] = "Give the date as YYYY-MM-DD.";
        else if (frozenOn > Weeks.Today(clock, configuration)) errors["frozen_on"] = "That date is in the future.";
        if (input.Note.Length > 500) errors["note"] = "Keep the note under 500 characters.";
        CheckContainers(input.PortionsPerContainer, input.Part, "portions_per_container", "part", errors);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        entity.Name = name;
        entity.RecipeId = recipeId;
        entity.Portions = input.Portions;
        entity.PortionsPerContainer = input.PortionsPerContainer;
        entity.Part = input.Part.Trim();
        entity.FinishRecipeId = finishId;
        entity.FinishRecipe = finish;
        entity.FrozenOn = frozenOn;
        entity.Note = input.Note.Trim();
        entity.UpdatedAt = clock.GetUtcNow();
    }

    /// <summary>Checks a batch's portions per container and frozen part, adding violations under the caller's field names.</summary>
    public static void CheckContainers(int perContainer, string part, string perContainerField, string partField, Dictionary<string, string> errors)
    {
        if (perContainer is < 0 or > 100) errors[perContainerField] = "Portions in each container must be between 1 and 100.";
        if (part.Trim().Length > MaxPart) errors[partField] = $"Keep what's frozen under {MaxPart} characters.";
    }

    public static bool IsStale(DateOnly frozenOn, DateOnly today) => frozenOn < today.AddMonths(-StaleAfterMonths);

    private static FreezerBatch ToContract(FreezerBatchEntity b, DateOnly today) => new()
    {
        Id = b.Id.ToString(),
        Name = b.Name,
        RecipeId = b.RecipeId?.ToString() ?? "",
        Portions = b.Portions,
        PortionsPerContainer = b.PortionsPerContainer,
        Part = b.Part,
        FinishRecipeId = b.FinishRecipeId?.ToString() ?? "",
        FinishRecipeTitle = b.FinishRecipe?.Title ?? "",
        FrozenOn = Weeks.ToText(b.FrozenOn),
        Note = b.Note,
        Stale = IsStale(b.FrozenOn, today),
        CreateTime = Timestamp.FromDateTimeOffset(b.CreatedAt),
    };
}
