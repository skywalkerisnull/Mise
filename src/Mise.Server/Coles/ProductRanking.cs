using System.Text.RegularExpressions;

namespace Mise.Server.Coles;

/// <summary>
/// Puts what an ingredient most likely means first: the search gives its products by name, so "butter" starts with croissants.
/// A product that is just the ingredient ("Butter unsalted") beats one that only mentions it ("Butter chicken").
/// </summary>
public static partial class ProductRanking
{
    // Words that don't make it something else.
    private static readonly HashSet<string> Plain = new(StringComparer.Ordinal)
    {
        "fresh", "large", "medium", "small", "loose", "prepack", "whole", "salted", "unsalted", "slightly", "table", "plain", "australian", "free", "range",
        "pack", "bag", "block", "punnet", "herb", "bunch", "leaf", "leave", "each", "approx", "natural", "classic", "pure", "brushed", "washed",
    };

    public static IEnumerable<FoundProduct> Best(string words, IEnumerable<FoundProduct> products)
    {
        var wanted = Words(words);
        return wanted.Count == 0 ? products : products.OrderByDescending(p => Score(wanted, p)); // a stable sort
    }

    /// <summary>
    /// The words, then plainer ones for when those find nothing: without what comes after "in" or "to" ("peppercorns in brine"),
    /// then one fewer from the front at a time ("canned diced tomatoes"), down to two.
    /// </summary>
    public static IReadOnlyList<string> Tries(string words)
    {
        var tries = new List<string> { words };
        var left = After().Replace(words, "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (; left.Length > 0 && tries.Count < 4; left = left[1..])
        {
            if (left.Length < 2 && tries.Count > 1) break;
            var next = string.Join(' ', left);
            if (!tries.Contains(next, StringComparer.OrdinalIgnoreCase)) tries.Add(next);
            if (left.Length <= 2) break;
        }

        return tries;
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

    private static List<string> Words(string text) => [.. Word().Matches(text.ToLowerInvariant()).Select(m => Singular(m.Value))];

    private static string Singular(string w) =>
        w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal) ? w[..^3] + "y"
        : w.EndsWith("oes", StringComparison.Ordinal) ? w[..^2]
        : w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal) ? w[..^1]
        : w;

    [GeneratedRegex(@"\p{L}[\p{L}\p{N}]*")]
    private static partial Regex Word();

    [GeneratedRegex(@"(?:,|\s+(?:in|to|for|or)\s).*$", RegexOptions.IgnoreCase)]
    private static partial Regex After();
}
