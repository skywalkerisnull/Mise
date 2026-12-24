using Mise.Contracts.Products.V1;
using Mise.Server.Data;
using Mise.Server.Plans;

namespace Mise.Server.Products;

/// <summary>A product as the shopping list groups by it; <see cref="Identity"/> is the same for the same product wherever it's linked.</summary>
public sealed record ChosenProduct(ProductLinkEntity Link)
{
    public string Identity => Link.Stockcode.Length > 0 ? $"{Link.Store}:{Link.Stockcode}" : $"{Link.Store}:{Link.Url}";
}

/// <summary>
/// Which product a recipe's ingredient is bought as: the recipe's own link, else the household's. Each is looked for by the exact name
/// first, then by what it plainly is (<see cref="IngredientNames"/>), so butter's product is melted butter's too. Pure.
/// </summary>
public sealed class ProductChooser
{
    private readonly ProductLookup<ChosenProduct> links;

    public ProductChooser(IEnumerable<ProductLinkEntity> links) => this.links = new(
        links.OrderByDescending(l => l.Usual).ThenBy(l => l.Store).ThenBy(l => l.Id).Select(l => (l.RecipeId, l.Ingredient, new ChosenProduct(l))));

    public static ProductChooser None { get; } = new([]);

    public ChosenProduct? For(Guid? recipe, string ingredient) => links.For(recipe, ingredient);

    public static string StoreName(Store store) => store switch
    {
        Store.Coles => "Coles",
        Store.Woolworths => "Woolworths",
        Store.Aldi => "Aldi",
        Store.Iga => "IGA",
        _ => "",
    };
}

/// <summary>Links by the ingredient they're for, given the usual ones first.</summary>
public sealed class ProductLookup<T> where T : class
{
    private readonly Dictionary<(Guid? Recipe, string Key), T> exact = [];
    private readonly Dictionary<(Guid? Recipe, string Plain), T> plain = [];

    public ProductLookup(IEnumerable<(Guid? Recipe, string Ingredient, T Link)> links)
    {
        // Of several names for one thing, the plainest speaks for the rest: "butter" before "melted butter".
        foreach (var (recipe, ingredient, link) in links.OrderBy(l => ShoppingListBuilder.Key(l.Ingredient).Length))
        {
            exact.TryAdd((recipe, ShoppingListBuilder.Key(ingredient)), link);
            if (IngredientNames.Plain(ingredient) is { Length: > 0 } name) plain.TryAdd((recipe, name), link);
        }
    }

    public T? For(Guid? recipe, string ingredient)
    {
        var (key, name) = (ShoppingListBuilder.Key(ingredient), IngredientNames.Plain(ingredient));
        return (recipe is null ? null : Find(recipe)) ?? Find(null);

        T? Find(Guid? of) => exact.GetValueOrDefault((of, key)) ?? plain.GetValueOrDefault((of, name));
    }
}
