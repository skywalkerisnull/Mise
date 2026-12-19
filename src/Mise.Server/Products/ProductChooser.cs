using Mise.Contracts.Products.V1;
using Mise.Server.Data;
using Mise.Server.Plans;

namespace Mise.Server.Products;

/// <summary>A product as the shopping list groups by it; <see cref="Identity"/> is the same for the same product wherever it's linked.</summary>
public sealed record ChosenProduct(ProductLinkEntity Link)
{
    public string Identity => Link.Stockcode.Length > 0 ? $"{Link.Store}:{Link.Stockcode}" : $"{Link.Store}:{Link.Url}";
}

/// <summary>Which product a recipe's ingredient is bought as: the recipe's own link, else the household's default. Pure.</summary>
public sealed class ProductChooser
{
    private readonly Dictionary<(Guid? Recipe, string Key), ChosenProduct> chosen;

    public ProductChooser(IEnumerable<ProductLinkEntity> links) =>
        chosen = links.GroupBy(l => (l.RecipeId, l.IngredientKey))
            .ToDictionary(g => g.Key, g => new ChosenProduct(g.OrderByDescending(l => l.Usual).ThenBy(l => l.Store).ThenBy(l => l.Id).First()));

    public static ProductChooser None { get; } = new([]);

    public ChosenProduct? For(Guid? recipe, string ingredient)
    {
        var key = ShoppingListBuilder.Key(ingredient);
        return recipe is not null && chosen.TryGetValue((recipe, key), out var own) ? own : chosen.GetValueOrDefault((null, key));
    }

    /// <summary>Whether links to this store may be used: Coles ones only while its integration is on.</summary>
    public static bool Allowed(Store store, Coles.ColesOptions coles) => store != Store.Coles || coles.Enabled;

    public static string StoreName(Store store) => store switch
    {
        Store.Coles => "Coles",
        Store.Woolworths => "Woolworths",
        Store.Aldi => "Aldi",
        Store.Iga => "IGA",
        _ => "",
    };
}
