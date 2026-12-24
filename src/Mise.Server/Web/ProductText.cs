using System.Globalization;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Products.V1;
using Mise.Server.Plans;
using Mise.Server.Products;

namespace Mise.Server.Web;

/// <summary>Product links in words, and the addresses of their pages.</summary>
public static class ProductText
{
    /// <summary>"Coles · Beef mince 500g", or just the name at a shop we have no name for.</summary>
    public static string Named(Store store, string name) =>
        ProductChooser.StoreName(store) is { Length: > 0 } shop ? $"{shop} · {name}" : name;

    /// <summary>The links by ingredient, as the shopping list chooses between them (they're listed usual first).</summary>
    public static ProductLookup<ProductLink> Lookup(IEnumerable<ProductLink> links) =>
        new(links.Select(l => (Guid.TryParse(l.RecipeId, out var recipe) ? recipe : (Guid?)null, l.Ingredient, l)));

    /// <summary>The shopping list's line: the product, and how many packs when that's known.</summary>
    public static string ToBuy(ShoppingProduct product) =>
        Named(product.Store, product.Name) + (product.Packs > 0 ? $" × {product.Packs}" : "");

    /// <summary>To pick a product for one recipe only: from Coles' when that's on, else by its address.</summary>
    public static string Only(string ingredient, string recipe, bool coles) =>
        coles ? Search(ingredient, recipe) + "&only=true" : New(ingredient, recipe) + "&everywhere=false";

    /// <summary>The products suggested for an ingredient without one.</summary>
    public static IReadOnlyList<ProductLink> Similar(UnlinkedIngredient? item, IReadOnlyList<ProductLink> links) =>
        item is null ? [] : [.. item.SimilarLinkIds.Select(id => links.FirstOrDefault(l => l.Id == id)).OfType<ProductLink>()];

    /// <summary>"Sea salt flakes": recipes write ingredients every which way.</summary>
    public static string Sentence(string name) => name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>"1 recipe", "12 recipes".</summary>
    public static string Recipes(int count) => count == 1 ? "1 recipe" : $"{count} recipes";

    /// <summary>The other ways an ingredient is written: "melted butter, softened butter", and how many more after four.</summary>
    public static string AlsoWritten(IEnumerable<string> names, string name)
    {
        var others = names.Where(n => ShoppingListBuilder.Key(n) != ShoppingListBuilder.Key(name)).Select(n => n.ToLowerInvariant()).ToList();
        return string.Join(", ", others.Take(4)) + (others.Count > 4 ? $" and {others.Count - 4} more" : "");
    }

    /// <summary>"500 g a pack", "12 a pack", or what's missing.</summary>
    public static string Pack(ProductLink link) => link.PackQuantity <= 0 ? "Pack size not set"
        : $"{link.PackQuantity.ToString("0.###", CultureInfo.InvariantCulture)}{(link.PackUnit.Length > 0 ? " " + link.PackUnit : "")} a pack";

    /// <summary>The shops a link can be to, for the hint under the address.</summary>
    public const string Shops = "From Coles, Woolworths, Aldi, IGA or any other shop's website.";

    /// <summary>The page to link <paramref name="ingredient"/> on, for a recipe or the household, remembering the list it came from.</summary>
    public static string New(string ingredient, string? recipe = null, string? week = null) =>
        "/products/new?ingredient=" + Uri.EscapeDataString(ingredient) + Extra(recipe, week);

    /// <summary>Coles' own search for <paramref name="ingredient"/>. It opens in the family's browser: Mise never asks Coles itself.</summary>
    public static string ColesSearch(string ingredient) => "https://www.coles.com.au/search/products?q=" + Uri.EscapeDataString(ingredient);

    /// <summary>"Find on Coles": the products for <paramref name="ingredient"/>, in Mise, to pick one from.</summary>
    public static string Search(string ingredient, string? recipe = null, string? week = null) =>
        "/products/search?ingredient=" + Uri.EscapeDataString(ingredient) + Extra(recipe, week);

    /// <summary>"$5.00", or nothing when the price isn't known.</summary>
    public static string Price(int cents) => cents <= 0 ? "" : "$" + (cents / 100m).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Goes to Coles' own search, remembering what it's for (<see cref="FindingProduct"/>).</summary>
    public static string Find(string ingredient, string? recipe = null, string? week = null) =>
        "/products/find?ingredient=" + Uri.EscapeDataString(ingredient) + Extra(recipe, week);

    public static string Edit(string id, string? recipe = null, string? week = null)
    {
        var extra = Extra(recipe, week);
        return $"/products/{Uri.EscapeDataString(id)}/edit" + (extra.Length > 0 ? "?" + extra[1..] : "");
    }

    /// <summary>Where a saved link goes back to: the shopping list, the recipe's products, or all the products.</summary>
    public static string Back(string? recipe, string? week) =>
        Weeks.TryParse(week, out var date) ? $"/shopping/{Weeks.ToText(Weeks.StartOf(date))}"
        : Guid.TryParse(recipe, out var id) ? $"/recipes/{id}/products"
        : "/products";

    private static string Extra(string? recipe, string? week) =>
        (string.IsNullOrEmpty(recipe) ? "" : "&recipe=" + Uri.EscapeDataString(recipe)) + (string.IsNullOrEmpty(week) ? "" : "&week=" + Uri.EscapeDataString(week));
}
