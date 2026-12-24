using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Mise.Contracts.Products.V1;
using Mise.Server.Auth;
using Mise.Server.Coles;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Mise.Server.Plans;
using Npgsql;

namespace Mise.Server.Products;

/// <summary>Hand-written handlers behind the generated <c>ProductLinkService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class ProductLinkGrpcService(MiseDbContext db, TimeProvider clock, ProductCache search, IOptions<ColesOptions> coles) : ProductLinkService.ProductLinkServiceBase
{
    public override async Task<ListProductLinksResponse> ListProductLinks(ListProductLinksRequest request, ServerCallContext context)
    {
        var links = db.ProductLinks.AsNoTracking().Include(l => l.Recipe).AsQueryable();
        if (request.RecipeId.Length > 0)
        {
            var recipe = Guid.TryParse(request.RecipeId, out var id) ? id : throw RpcErrors.NotFound("Recipe");
            links = links.Where(l => l.RecipeId == recipe);
        }

        var found = await links.ToListAsync(context.CancellationToken);
        var response = new ListProductLinksResponse();
        response.Links.AddRange(found
            .OrderBy(l => l.IngredientKey, StringComparer.Ordinal)
            .ThenBy(l => l.RecipeId is not null).ThenBy(l => l.Recipe?.Title, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(l => l.Usual).ThenBy(l => l.Store).ThenBy(l => l.Id)
            .Select(ToContract));
        return response;
    }

    public override async Task<GetProductCoverageResponse> GetProductCoverage(GetProductCoverageRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var links = await db.ProductLinks.AsNoTracking().ToListAsync(ct);
        var lines = await db.Recipes.AsNoTracking().SelectMany(r => r.Ingredients.Select(i => new { r.Id, r.Title, i.Name, i.OriginalText })).ToListAsync(ct);
        var notSame = await db.ProductsNotSame.AsNoTracking().ToListAsync(ct);
        return ProductCoverage.Of(lines.Select(l => new RecipeLine(l.Id, l.Title, l.Name, l.OriginalText)), links, notSame.Select(n => (n.Ingredient, n.Other)).ToHashSet());
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SetProductNotSameResponse> SetProductNotSame(SetProductNotSameRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var ingredient = IngredientNames.Plain(request.Ingredient);
        if (ingredient.Length is 0 or > 200) throw RpcErrors.Invalid("ingredient", "Name the ingredient, in 200 characters or fewer.");
        var other = IngredientNames.Plain((await FindAsync(request.LinkId, ct)).Ingredient);
        if (request.NotSame)
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO products_not_same (ingredient, other) VALUES ({ingredient}, {other}) ON CONFLICT DO NOTHING", ct);
        }
        else
        {
            await db.ProductsNotSame.Where(n => n.Ingredient == ingredient && n.Other == other).ExecuteDeleteAsync(ct);
        }

        return new SetProductNotSameResponse();
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateProductLinkResponse> CreateProductLink(CreateProductLinkRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var input = request.Link ?? throw RpcErrors.Invalid("link", "A product link is required.");
        var ingredient = input.Ingredient.Trim();
        var key = ShoppingListBuilder.Key(ingredient);
        var (address, errors) = Check(input);
        if (key.Length == 0 || ingredient.Length > 200) errors["ingredient"] = "Name the ingredient, in 200 characters or fewer.";

        RecipeEntity? recipe = null;
        if (input.RecipeId.Length > 0)
        {
            recipe = Guid.TryParse(input.RecipeId, out var id) ? await db.Recipes.FirstOrDefaultAsync(r => r.Id == id, ct) : null;
            if (recipe is null) errors["recipe_id"] = "That recipe doesn't exist.";
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var store = (short)address!.Store;
        var recipeId = recipe?.Id;
        var siblings = await db.ProductLinks.Where(l => l.RecipeId == recipeId && l.IngredientKey == key).ToListAsync(ct);
        // One per known store; any number of other shops, told apart by their address.
        var entity = siblings.FirstOrDefault(l => l.Store == store && (address.Store != Store.Other || l.Url == address.Url));
        if (entity is null)
        {
            entity = new ProductLinkEntity { Id = Guid.CreateVersion7(), RecipeId = recipeId, Ingredient = ingredient, IngredientKey = key };
            db.ProductLinks.Add(entity);
            siblings.Add(entity);
        }

        Apply(entity, input, address);
        MakeUsual(entity, siblings, input.Usual || !siblings.Any(l => l != entity && l.Usual));
        await SaveAsync(ct);
        entity.Recipe = recipe;
        return new CreateProductLinkResponse { Link = ToContract(entity) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UpdateProductLinkResponse> UpdateProductLink(UpdateProductLinkRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var input = request.Link ?? throw RpcErrors.Invalid("link", "A product link is required.");
        var entity = await FindAsync(input.Id, ct);
        var (address, errors) = Check(input);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var siblings = await db.ProductLinks.Where(l => l.RecipeId == entity.RecipeId && l.IngredientKey == entity.IngredientKey).ToListAsync(ct);
        if (siblings.Any(l => l.Id != entity.Id && l.Store == (short)address!.Store && (address.Store != Store.Other || l.Url == address.Url)))
        {
            throw RpcErrors.Invalid("url", "This ingredient already has a product at that store.");
        }

        Apply(entity, input, address!);
        MakeUsual(entity, siblings, input.Usual);
        await SaveAsync(ct);
        return new UpdateProductLinkResponse { Link = ToContract(entity) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteProductLinkResponse> DeleteProductLink(DeleteProductLinkRequest request, ServerCallContext context)
    {
        db.ProductLinks.Remove(await FindAsync(request.Id, context.CancellationToken));
        await db.SaveChangesAsync(context.CancellationToken);
        return new DeleteProductLinkResponse();
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SearchProductsResponse> SearchProducts(SearchProductsRequest request, ServerCallContext context)
    {
        var query = request.Query.Trim();
        if (query.Length is 0 or > 200) throw RpcErrors.Invalid("query", "Say what to look for, in 200 characters or fewer.");
        if (!coles.Value.CanSearch) throw RpcErrors.FailedPrecondition("No product search is set up.");

        var response = new SearchProductsResponse { Query = query };
        foreach (var words in ProductRanking.Tries(query))
        {
            IReadOnlyList<FoundProduct> found;
            try
            {
                found = await search.SearchAsync(words, context.CancellationToken);
            }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException && !context.CancellationToken.IsCancellationRequested)
            {
                throw RpcErrors.Unavailable("The product search isn't answering.");
            }

            if (found.Count == 0) continue;
            response.Query = words;
            response.Products.AddRange(ProductRanking.Best(words, found, query).Take(30).Select(p => p.ToContract()));
            break;
        }

        return response;
    }

    private async Task<ProductLinkEntity> FindAsync(string text, CancellationToken ct)
    {
        var entity = Guid.TryParse(text, out var id) ? await db.ProductLinks.Include(l => l.Recipe).FirstOrDefaultAsync(l => l.Id == id, ct) : null;
        return entity ?? throw RpcErrors.NotFound("Product link");
    }

    private (ProductAddress? Address, Dictionary<string, string> Errors) Check(ProductLink input)
    {
        var errors = new Dictionary<string, string>();
        var address = ProductAddress.Read(input.Url);
        if (address is null || address.Url.Length > 2000) errors["url"] = "Paste the product's full web address.";
        else if (address.Store is Store.Coles or Store.Woolworths && address.Stockcode.Length is 0 or > 20)
            errors["url"] = $"That isn't a {ProductChooser.StoreName(address.Store)} product page.";

        if (input.Name.Trim().Length > 200) errors["name"] = "Keep the name to 200 characters.";
        if (input.PackQuantity is not (>= 0 and <= 100_000)) errors["pack_quantity"] = "A pack holds between 0 and 100,000.";
        if (input.PackUnit.Trim().ToLowerInvariant() is not ("" or "g" or "kg" or "ml" or "l")) errors["pack_unit"] = "Give the pack size in g, kg, ml or l, or as a count.";
        return (address, errors);
    }

    private void Apply(ProductLinkEntity entity, ProductLink input, ProductAddress address)
    {
        var name = input.Name.Trim();
        entity.Store = (short)address.Store;
        entity.Url = address.Url;
        entity.Stockcode = address.Stockcode;
        entity.Name = name.Length > 0 ? name : address.Name.Length > 0 ? address.Name : entity.Ingredient;
        // A new link with nothing typed takes the size from the address, or from the name typed; an edit keeps what was typed.
        var (quantity, unit) = name.Length > 0 && address.PackQuantity is null ? ProductAddress.PackOf(name) : (address.PackQuantity, address.PackUnit);
        if (input.PackQuantity > 0) (quantity, unit) = (Math.Round((decimal)input.PackQuantity, 3), input.PackUnit.Trim().ToLowerInvariant());
        else if (input.Id.Length > 0) (quantity, unit) = (null, "");
        entity.PackQuantity = quantity is > 0 ? quantity : null;
        entity.PackUnit = unit;
        entity.UpdatedAt = clock.GetUtcNow();
    }

    private static void MakeUsual(ProductLinkEntity entity, List<ProductLinkEntity> siblings, bool usual)
    {
        if (usual) foreach (var other in siblings) other.Usual = false;
        entity.Usual = usual;
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw RpcErrors.FailedPrecondition("Someone else just linked that: have another look.");
        }
    }

    private static ProductLink ToContract(ProductLinkEntity l) => new()
    {
        Id = l.Id.ToString(),
        Ingredient = l.Ingredient,
        IngredientKey = l.IngredientKey,
        RecipeId = l.RecipeId?.ToString() ?? "",
        RecipeTitle = l.Recipe?.Title ?? "",
        Store = (Store)l.Store,
        Url = l.Url,
        Stockcode = l.Stockcode,
        Name = l.Name,
        PackQuantity = (double)(l.PackQuantity ?? 0),
        PackUnit = l.PackUnit,
        Usual = l.Usual,
    };
}
