using System.Text;
using System.Text.RegularExpressions;
using Mise.Server.Products;

namespace Mise.Server.Coles;

/// <summary>
/// Puts what an ingredient most likely means first: the search gives its products by name, so "butter" starts with croissants.
/// A product that is just the ingredient ("Butter unsalted") beats one that only mentions it ("Butter chicken").
/// </summary>
public static partial class ProductRanking
{
    private const int MostTries = 6;

    // Words that don't make it something else.
    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal)
    {
        "fresh", "large", "medium", "small", "loose", "prepack", "whole", "salted", "unsalted", "slightly", "table", "plain", "australian", "free", "range",
        "pack", "bag", "block", "punnet", "herb", "bunch", "leaf", "leave", "each", "approx", "natural", "classic", "pure", "brushed", "washed",
    };

    /// <param name="asked">Everything typed, when <paramref name="words"/> are the plainer ones that found something: a brand in it goes first.</param>
    public static IEnumerable<FoundProduct> Best(string words, IEnumerable<FoundProduct> products, string? asked = null)
    {
        var wanted = Words(words);
        if (wanted.Count == 0) return products;
        var dropped = Words(asked ?? "").Except(wanted).ToList();
        return products.OrderByDescending(p => Score(wanted, p) + (4 * dropped.Count(Words($"{p.Brand} {p.Title}").Contains))); // a stable sort
    }

    /// <summary>
    /// The words, then plainer ones for when those find nothing: as you'd shop for it (<see cref="IngredientNames"/>), without what
    /// comes after "in" or "to" ("peppercorns in brine"), then fewer words, from the front ("canned diced tomatoes") and the end
    /// ("dark chocolate nestle"), down to two.
    /// </summary>
    public static IReadOnlyList<string> Tries(string words)
    {
        var tries = new List<string> { words };
        Add(IngredientNames.Clean(words));
        var left = IngredientNames.Clean(After().Replace(words, "")).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Add(string.Join(' ', left));
        for (var count = left.Length - 1; count >= 2; count--)
        {
            for (var start = left.Length - count; start >= 0; start--) Add(string.Join(' ', left.Skip(start).Take(count)));
        }

        return tries;

        void Add(string next)
        {
            if (next.Length > 0 && tries.Count < MostTries && !tries.Contains(next, StringComparer.OrdinalIgnoreCase)) tries.Add(next);
        }
    }

    private static double Score(List<string> wanted, FoundProduct product)
    {
        var brand = Words(product.Brand);
        var title = Words(product.Title).Where(w => wanted.Contains(w) || !brand.Contains(w)).ToList();
        var grocery = Words(product.Grocery);
        var isIt = grocery.Count > 0 && wanted.TrueForAll(grocery.Contains) && Others(grocery) == 0;
        return (2 * Covered(title)) + (2 * Covered(grocery)) + (isIt ? 1.5 : 0) - Math.Min(1.2, 0.2 * Others(grocery)) - Math.Min(1.5, 0.3 * Others(title));

        double Covered(List<string> found) => (double)wanted.Count(found.Contains) / wanted.Count;
        int Others(List<string> found) => found.Count(w => !wanted.Contains(w) && !Plain.Contains(w));
    }

    private static List<string> Words(string text) =>
        [.. Word().Matches(Accents().Replace(text.Normalize(NormalizationForm.FormD), "").ToLowerInvariant()).Select(m => Singular(m.Value))];

    private static string Singular(string w) =>
        w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal) ? w[..^3] + "y"
        : w.EndsWith("oes", StringComparison.Ordinal) ? w[..^2]
        : w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w[..^1]
        : w;

    // Nestlé is as often typed Nestle.
    [GeneratedRegex(@"\p{Mn}")]
    private static partial Regex Accents();

    [GeneratedRegex(@"\p{L}[\p{L}\p{N}]*")]
    private static partial Regex Word();

    [GeneratedRegex(@"(?:,|\s+(?:in|to|for|or)\s).*$", RegexOptions.IgnoreCase)]
    private static partial Regex After();
}
