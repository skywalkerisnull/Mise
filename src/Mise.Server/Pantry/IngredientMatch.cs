namespace Mise.Server.Pantry;

/// <summary>
/// Matches an ingredient we have ("zucchinis") against recipe ingredient names ("large zucchini"):
/// every word of what we have must appear, in order, in the recipe's name, ignoring case and plurals. What we have may end
/// in the form it's kept in ("garlic cloves", "basil leaves"): those words needn't be in the recipe's name, so "garlic"
/// still finds it, but anything else must ("garlic bread" isn't garlic).
/// </summary>
public static class IngredientMatch
{
    private static readonly char[] Separators = [' ', '\t', ',', '(', ')', '/', '-', '.', ';', ':'];

    public static string[] Words(string name) =>
        name.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(Plans.ShoppingListBuilder.Singular)
            .ToArray();

    // Singular forms, as Words gives them ("leaves" → "leave").
    private static readonly HashSet<string> FormWords = new(StringComparer.Ordinal)
    {
        "clove", "bulb", "head", "sprig", "stalk", "leaf", "leave", "bunch", "rasher", "knob",
    };

    public static bool Matches(string[] have, string[] ingredient)
    {
        if (Contains(ingredient, have)) return true;
        // "garlic cloves" for "garlic": let go of the form words at the end, keeping at least one word.
        var food = have.Length;
        while (food > 1 && FormWords.Contains(have[food - 1])) food--;
        return food < have.Length && Contains(ingredient, have[..food]);
    }

    /// <summary>Whether every word of <paramref name="have"/> appears, in order and together, in <paramref name="ingredient"/>.</summary>
    private static bool Contains(string[] ingredient, string[] have)
    {
        if (have.Length == 0 || have.Length > ingredient.Length) return false;
        for (var start = 0; start + have.Length <= ingredient.Length; start++)
        {
            var all = true;
            for (var i = 0; i < have.Length && all; i++) all = ingredient[start + i] == have[i];
            if (all) return true;
        }

        return false;
    }

    public static bool Matches(string have, string ingredient) => Matches(Words(have), Words(ingredient));
}
