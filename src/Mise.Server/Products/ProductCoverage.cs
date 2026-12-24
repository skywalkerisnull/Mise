using Mise.Contracts.Products.V1;
using Mise.Server.Data;

namespace Mise.Server.Products;

/// <summary>A line of a recipe: the ingredient's name, and the whole of it as written.</summary>
public sealed record RecipeLine(Guid Recipe, string Title, string Name, string Text);

/// <summary>Which of the recipes' ingredients have a product, which don't, and what those might be another name for. Pure.</summary>
public static class ProductCoverage
{
    private const int MostSimilar = 3;

    // In front of another ingredient these make a different one: coconut milk isn't a kind of milk.
    private static readonly HashSet<string> Different = new(StringComparer.Ordinal)
    {
        "almond", "cashew", "chickpea", "coconut", "condensed", "evaporated", "ice", "icing", "nut", "oat", "peanut", "rice", "sour", "soy", "sun", "sweet",
    };

    private static readonly HashSet<string> Waters = new(StringComparer.Ordinal) { "water", "tap water", "boiling water", "hot water", "warm water", "cold water", "iced water" };

    public static GetProductCoverageResponse Of(IEnumerable<RecipeLine> ingredients, IReadOnlyList<ProductLinkEntity> links,
        IReadOnlySet<(string Ingredient, string Other)>? notSame = null)
    {
        var chooser = new ProductChooser(links);
        var lines = ingredients.Select(i => (Line: i, i.Recipe, Name: i.Name.Trim(), Plain: IngredientNames.Plain(i.Name), Link: chooser.For(i.Recipe, i.Name)?.Link)).ToList();
        var shared = links.Where(l => l.RecipeId is null)
            .OrderByDescending(l => l.Usual).ThenBy(l => l.Store).ThenBy(l => l.Id)
            .Select(l => (Link: new ChosenProduct(l), Plain: IngredientNames.Plain(l.Ingredient), Words: Split(IngredientNames.Plain(l.Ingredient)))).ToList();

        var response = new GetProductCoverageResponse();
        response.Linked.AddRange(lines.Where(l => l.Link is not null).GroupBy(l => l.Link!.Id).Select(g =>
        {
            var linked = new LinkedIngredient { LinkId = g.Key.ToString(), RecipeCount = Recipes(g.Select(l => l.Recipe)) };
            linked.Names.AddRange(Names(g.Select(l => l.Name)));
            linked.Uses.AddRange(Uses(g.Select(l => l.Line)));
            return linked;
        }));
        response.Unlinked.AddRange(lines.Where(l => l.Link is null && l.Plain.Length > 0 && !Waters.Contains(l.Plain)).GroupBy(l => l.Plain, StringComparer.Ordinal).Select(g =>
        {
            var names = Names(g.Select(l => l.Name));
            var unlinked = new UnlinkedIngredient { Ingredient = names[0], RecipeCount = Recipes(g.Select(l => l.Recipe)) };
            unlinked.Names.AddRange(names);
            unlinked.Uses.AddRange(Uses(g.Select(l => l.Line)));
            var words = Split(g.Key);
            // A product turned down isn't offered again under another name it's bought for.
            var refused = shared.Where(s => notSame?.Contains((g.Key, s.Plain)) == true).Select(s => s.Link.Identity).ToHashSet(StringComparer.Ordinal);
            unlinked.SimilarLinkIds.AddRange(shared.Where(s => Similar(words, s.Words) && !refused.Contains(s.Link.Identity)).OrderBy(s => Math.Abs(s.Words.Length - words.Length))
                .DistinctBy(s => s.Link.Identity).Take(MostSimilar).Select(s => s.Link.Link.Id.ToString()));
            return unlinked;
        }).OrderByDescending(u => u.RecipeCount).ThenBy(u => u.Ingredient, StringComparer.OrdinalIgnoreCase));
        return response;
    }

    /// <summary>
    /// Whether one could be a looser or closer name for the other: "sugar" and "white sugar", "full cream milk" and "milk",
    /// "egg yolk" and "egg". Only ever a suggestion for a person to take up.
    /// </summary>
    public static bool Similar(string a, string b) => Similar(Split(IngredientNames.Plain(a)), Split(IngredientNames.Plain(b)));

    private static bool Similar(string[] a, string[] b)
    {
        var (few, many) = a.Length <= b.Length ? (a, b) : (b, a);
        if (few.Length == 0 || !few.All(many.Contains)) return false;
        var extra = many.Except(few).ToList();
        if (extra.Exists(Different.Contains)) return false;
        var end = many.Length;
        while (end > 1 && (many[end - 1].EndsWith('%') || many[end - 1] is "yolk" or "white")) end--; // "egg yolk", "dark chocolate 70%"
        return few[^1] == many[^1] || few[^1] == many[end - 1];
    }

    private static string[] Split(string plain) => plain.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static int Recipes(IEnumerable<Guid> recipes) => recipes.Distinct().Count();

    private static IEnumerable<IngredientUse> Uses(IEnumerable<RecipeLine> lines) =>
        lines.OrderBy(l => l.Title, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Recipe)
            .Select(l => new IngredientUse { RecipeId = l.Recipe.ToString(), RecipeTitle = l.Title, Text = l.Text.Trim() is { Length: > 0 } text ? text : l.Name });

    /// <summary>The ways it's written, the commonest first.</summary>
    private static List<string> Names(IEnumerable<string> names) =>
        [.. names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Length).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).Select(g => g.Key)];
}
