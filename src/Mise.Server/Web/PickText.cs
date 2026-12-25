using Mise.Contracts.Recipes.V1;
using Mise.Server.Recipes;

namespace Mise.Server.Web;

/// <summary>How a meal's "pick from these" choices read: "Vegetables: Pumpkin, sweet potato, parsnip".</summary>
public static class PickText
{
    /// <summary>One group's picks, the first name capitalised and the rest lower case as a list reads; "none" when nothing is.</summary>
    public static string Group(string group, IEnumerable<Ingredient> lines, IngredientPicks? picks)
    {
        var names = IngredientPicking.Used(lines, picks).Select(l => l.Name.Trim()).ToList();
        return $"{group}: {(names.Count == 0 ? "none" : List(names))}";
    }

    /// <summary>Every group of the recipe, "; " between them; empty when it has none.</summary>
    public static string Summary(IEnumerable<Ingredient> recipeLines, IngredientPicks? picks) =>
        string.Join("; ", IngredientPicking.Groups(recipeLines).Select(g => Group(g.Group, g.Lines, picks)));

    /// <summary>After a group's name: only one of its lines can be used.</summary>
    public static string Hint(IReadOnlyList<Ingredient> lines) => lines[0].PickOne ? " · pick one" : "";

    private static string List(List<string> names)
    {
        var parts = names.Select((n, i) => i == 0 ? Capital(n) : Lower(n));
        return string.Join(", ", parts);
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    // "sweet potato" after the first; an acronym ("BBQ sauce") keeps its capitals.
    private static string Lower(string s) => s.Length == 0 || (s.Length > 1 && char.IsUpper(s[1])) ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
