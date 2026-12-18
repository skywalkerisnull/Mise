namespace Mise.Server.Pantry;

/// <summary>
/// Matches an ingredient we have ("zucchinis") against recipe ingredient names ("large zucchini"):
/// every word of what we have must appear, in order, in the recipe's name, ignoring case and plurals.
/// </summary>
public static class IngredientMatch
{
    private static readonly char[] Separators = [' ', '\t', ',', '(', ')', '/', '-', '.', ';', ':'];

    public static string[] Words(string name) =>
        name.ToLowerInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(Plans.ShoppingListBuilder.Singular)
            .ToArray();

    public static bool Matches(string[] have, string[] ingredient)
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
