using System.Text;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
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
        await ThrowIfInvalidAsync(recipe, context.CancellationToken);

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
        await ThrowIfInvalidAsync(recipe, context.CancellationToken);

        var entity = await LoadAsync(recipe.Id, tracking: true, context.CancellationToken);
        // Lines are replaced wholesale: drop the old ones before adding the new set. The old steps are kept
        // in hand so a steps-only update can carry their timers over.
        var previousSteps = entity.Steps.ToList();
        db.RemoveRange(entity.Ingredients);
        db.RemoveRange(entity.Steps);
        await db.SaveChangesAsync(context.CancellationToken);

        entity.Apply(recipe, previousSteps);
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

    public override async Task<MatchRecipesResponse> MatchRecipes(MatchRecipesRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var wanted = request.Ingredients
            .Select(i => (Text: i.Trim(), Words: Pantry.IngredientMatch.Words(i)))
            .Where(i => i.Words.Length > 0)
            .DistinctBy(i => string.Join(' ', i.Words))
            .ToList();
        if (wanted.Count == 0) throw Invalid(new() { ["ingredients"] = "Choose at least one ingredient." });
        if (wanted.Count > 20) throw Invalid(new() { ["ingredients"] = "Choose at most 20 ingredients." });
        var size = request.PageSize <= 0 ? 20 : Math.Min(request.PageSize, 100);

        var onHand = (await Pantry.PantryGrpcService.OnHand(db).Select(p => p.Name).ToListAsync(ct))
            .Select(Pantry.IngredientMatch.Words).ToList();
        var recipes = await db.Recipes.AsNoTracking()
            .Select(r => new { r.Id, r.Title, Names = r.Ingredients.OrderBy(i => i.Position).Select(i => i.Name).ToList() })
            .ToListAsync(ct);

        var matches = recipes
            .Select(r =>
            {
                var lines = r.Names.Select(n => (Name: n, Words: Pantry.IngredientMatch.Words(n))).Where(l => l.Words.Length > 0).ToList();
                var used = wanted.Where(w => lines.Any(l => Pantry.IngredientMatch.Matches(w.Words, l.Words))).Select(w => w.Text).ToList();
                var missing = lines
                    .Where(l => !wanted.Any(w => Pantry.IngredientMatch.Matches(w.Words, l.Words)) && !onHand.Any(h => Pantry.IngredientMatch.Matches(h, l.Words)))
                    .Select(l => l.Name)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return (r.Id, r.Title, Used: used, Missing: missing, Count: lines.Count);
            })
            .Where(m => m.Used.Count > 0)
            .OrderByDescending(m => m.Used.Count).ThenBy(m => m.Missing.Count).ThenBy(m => m.Title, StringComparer.OrdinalIgnoreCase)
            .Take(size);

        var response = new MatchRecipesResponse();
        foreach (var m in matches)
        {
            var match = new RecipeMatch { RecipeId = m.Id.ToString(), Title = m.Title, IngredientCount = m.Count };
            match.Used.AddRange(m.Used);
            match.Missing.AddRange(m.Missing);
            response.Matches.Add(match);
        }

        return response;
    }

    public override Task<ParseIngredientsResponse> ParseIngredients(ParseIngredientsRequest request, ServerCallContext context)
    {
        // Blank lines end a pick group, so they don't count towards the 200.
        if (request.Lines.Count(l => !string.IsNullOrWhiteSpace(l)) > 200 || request.Lines.Count > 400 || request.Lines.Any(l => l.Length > 500))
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

    private async Task ThrowIfInvalidAsync(Recipe recipe, CancellationToken ct)
    {
        var errors = RecipeValidator.Validate(recipe);
        if (recipe.RoastProfileId.Length > 0
            && !(Guid.TryParse(recipe.RoastProfileId, out var roast) && await db.RoastProfiles.AnyAsync(p => p.Id == roast, ct)))
        {
            errors["roast_profile_id"] = "That roasting profile doesn't exist.";
        }

        if (errors.Count > 0) throw Invalid(errors);
    }

    private static RpcException Invalid(Dictionary<string, string> errors) => RpcErrors.Invalid(errors);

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
