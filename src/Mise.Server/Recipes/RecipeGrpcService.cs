using System.Text;
using Google.Rpc;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Status = Grpc.Core.Status;

namespace Mise.Server.Recipes;

/// <summary>Hand-written handlers behind the generated <c>RecipeService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class RecipeGrpcService(MiseDbContext db, RecipeImporter importer, TimeProvider clock) : RecipeService.RecipeServiceBase
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 200;

    public override async Task<ListRecipesResponse> ListRecipes(ListRecipesRequest request, ServerCallContext context)
    {
        var pageSize = request.PageSize switch { <= 0 => DefaultPageSize, > MaxPageSize => MaxPageSize, var n => n };
        var offset = DecodePageToken(request.PageToken);

        IQueryable<RecipeEntity> query = db.Recipes.AsNoTracking();
        var term = request.Query.Trim();
        if (term.Length > 0)
        {
            var pattern = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(r =>
                EF.Functions.ILike(r.Title, pattern)
                || EF.Functions.ILike(r.Description, pattern)
                || EF.Functions.ILike(MiseDbContext.ArrayToString(r.Tags, " "), pattern)
                || r.Ingredients.Any(i => EF.Functions.ILike(i.Name, pattern)));
        }

        var page = await query
            .OrderByDescending(r => r.UpdatedAt).ThenBy(r => r.Id)
            .Skip(offset).Take(pageSize + 1)
            .ToListAsync(context.CancellationToken);

        var response = new ListRecipesResponse();
        response.Recipes.AddRange(page.Take(pageSize).Select(r => r.ToContract(includeDetail: false)));
        if (page.Count > pageSize)
        {
            response.NextPageToken = EncodePageToken(offset + pageSize);
        }

        return response;
    }

    public override async Task<GetRecipeResponse> GetRecipe(GetRecipeRequest request, ServerCallContext context)
    {
        var entity = await LoadAsync(request.Id, tracking: false, context.CancellationToken);
        return new GetRecipeResponse { Recipe = entity.ToContract() };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateRecipeResponse> CreateRecipe(CreateRecipeRequest request, ServerCallContext context)
    {
        var recipe = request.Recipe ?? throw Invalid(new() { ["recipe"] = "A recipe is required." });
        ThrowIfInvalid(recipe);

        var now = clock.GetUtcNow();
        var entity = new RecipeEntity { Id = Guid.CreateVersion7(), Title = "", CreatedAt = now, UpdatedAt = now };
        entity.Apply(recipe);
        db.Recipes.Add(entity);
        await db.SaveChangesAsync(context.CancellationToken);
        return new CreateRecipeResponse { Recipe = entity.ToContract() };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UpdateRecipeResponse> UpdateRecipe(UpdateRecipeRequest request, ServerCallContext context)
    {
        var recipe = request.Recipe ?? throw Invalid(new() { ["recipe"] = "A recipe is required." });
        ThrowIfInvalid(recipe);

        var entity = await LoadAsync(recipe.Id, tracking: true, context.CancellationToken);
        // Lines are replaced wholesale: drop the old ones before adding the new set.
        db.RemoveRange(entity.Ingredients);
        db.RemoveRange(entity.Steps);
        await db.SaveChangesAsync(context.CancellationToken);

        entity.Apply(recipe);
        entity.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(context.CancellationToken);
        return new UpdateRecipeResponse { Recipe = entity.ToContract() };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteRecipeResponse> DeleteRecipe(DeleteRecipeRequest request, ServerCallContext context)
    {
        var id = ParseId(request.Id);
        var deleted = await db.Recipes.Where(r => r.Id == id).ExecuteDeleteAsync(context.CancellationToken);
        if (deleted == 0)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "Recipe not found."));
        }

        return new DeleteRecipeResponse();
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<ImportRecipeResponse> ImportRecipe(ImportRecipeRequest request, ServerCallContext context)
    {
        try
        {
            var draft = await importer.ImportAsync(request.Url, context.CancellationToken);
            return new ImportRecipeResponse { Draft = draft };
        }
        catch (RecipeImportException ex)
        {
            throw Invalid(new() { ["url"] = ex.Message });
        }
    }

    public override Task<ParseIngredientsResponse> ParseIngredients(ParseIngredientsRequest request, ServerCallContext context)
    {
        if (request.Lines.Count > 200 || request.Lines.Any(l => l.Length > 500))
        {
            throw Invalid(new() { ["lines"] = "Send at most 200 lines of up to 500 characters." });
        }

        var response = new ParseIngredientsResponse();
        response.Ingredients.AddRange(IngredientParser.ParseLines(request.Lines));
        return Task.FromResult(response);
    }

    private async Task<RecipeEntity> LoadAsync(string id, bool tracking, CancellationToken ct)
    {
        var guid = ParseId(id);
        var query = db.Recipes.Include(r => r.Ingredients).Include(r => r.Steps).AsSplitQuery();
        if (!tracking) query = query.AsNoTracking();
        return await query.FirstOrDefaultAsync(r => r.Id == guid, ct)
            ?? throw new RpcException(new Status(StatusCode.NotFound, "Recipe not found."));
    }

    private static Guid ParseId(string id) =>
        Guid.TryParse(id, out var guid) ? guid : throw new RpcException(new Status(StatusCode.NotFound, "Recipe not found."));

    private static void ThrowIfInvalid(Recipe recipe)
    {
        var errors = RecipeValidator.Validate(recipe);
        if (errors.Count > 0) throw Invalid(errors);
    }

    /// <summary>INVALID_ARGUMENT carrying google.rpc.BadRequest field violations, so clients can show them per field.</summary>
    private static RpcException Invalid(Dictionary<string, string> errors)
    {
        var badRequest = new BadRequest();
        badRequest.FieldViolations.AddRange(errors.Select(e => new BadRequest.Types.FieldViolation { Field = e.Key, Description = e.Value }));
        var status = new Google.Rpc.Status
        {
            Code = (int)Code.InvalidArgument,
            Message = string.Join(" ", errors.Values),
            Details = { Google.Protobuf.WellKnownTypes.Any.Pack(badRequest) },
        };
        return status.ToRpcException();
    }

    private static int DecodePageToken(string token)
    {
        if (string.IsNullOrEmpty(token)) return 0;
        try
        {
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(token));
            return text.StartsWith("o:", StringComparison.Ordinal) && int.TryParse(text[2..], out var n) && n >= 0
                ? n
                : throw new FormatException();
        }
        catch (FormatException)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid page token."));
        }
    }

    private static string EncodePageToken(int offset) => Convert.ToBase64String(Encoding.UTF8.GetBytes($"o:{offset}"));
}
