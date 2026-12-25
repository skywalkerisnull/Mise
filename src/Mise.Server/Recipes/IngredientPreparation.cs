using System.Text.RegularExpressions;

namespace Mise.Server.Recipes;

/// <summary>
/// Tells what's done to an ingredient in the kitchen from the ingredient: "chopped almonds" is almonds, chopped. A form it's bought in
/// stays in the name: ground cumin, shredded coconut, roasted peanuts, a can of chopped tomatoes, diced beef. Pure.
/// </summary>
public static partial class IngredientPreparation
{
    private const string How = @"(?:(?:finely|roughly|coarsely|thinly|thickly|lightly|stiffly|freshly|well)\s+)";
    private const string Done = "chopped|diced|grated|melted|softened|beaten|sifted|peeled|mashed|cubed";

    /// <summary>The name without its preparation, and the preparation ("" when there's none, and the name is as given).</summary>
    public static (string Name, string Preparation) Split(string name, string unit = "")
    {
        if (unit is "can" or "packet" || Packed().IsMatch(name)) return (name, "");
        var rest = name;
        var found = new List<string>();
        var purpose = Purpose().Match(rest);
        if (purpose.Success) rest = rest[..purpose.Index];

        // "pitted chopped green olives": a word that stays may come first.
        while (Leading().Match(rest) is { Success: true } m && !BoughtSo(m.Groups["what"].Value, rest))
        {
            found.Add(m.Groups["what"].Value);
            rest = m.Groups["before"].Value + rest[m.Length..];
        }

        if (Trailing().Match(rest) is { Success: true } end)
        {
            found.Add(end.Groups["what"].Value);
            rest = rest[..end.Index];
        }

        if (purpose.Success) found.Add(purpose.Groups["what"].Value);
        rest = rest.Trim();
        // "chopped or sliced almonds" says two things at once: left as written.
        return found.Count == 0 || rest.Length == 0 || Joined().IsMatch(rest) ? (name, "") : (rest, string.Join(", ", found).ToLowerInvariant());
    }

    private static bool BoughtSo(string done, string name) =>
        (done.Contains("diced", StringComparison.OrdinalIgnoreCase) && Meat().IsMatch(name)) || (done.Contains("peeled", StringComparison.OrdinalIgnoreCase) && PeeledFood().IsMatch(name));

    // Slicing, crushing and mincing are often how it's sold (sliced bread, crushed tomatoes, minced beef), so only where it's clearly the cook's doing.
    [GeneratedRegex(@"^(?<before>(?:pitted|stoned|cm)\s+)?(?<what>to taste|" + How + @"?(?:" + Done + @")|(?:thinly|finely|thickly)\s+sliced|(?:finely\s+)?(?:crushed|minced)(?=\s+(?:fresh\s+)?garlic\b))\s+(?=\S)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Leading();

    [GeneratedRegex(@"\s+(?<what>" + How + "?(?:" + Done + @"|sliced|crushed|minced))$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Trailing();

    [GeneratedRegex(@"\s+(?<what>for (?:dusting|greasing|frying|brushing|topping|rolling|sprinkling|serving|garnish))$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Purpose();

    [GeneratedRegex(@"^(?:cans?|canned|tins?|tinned|frozen)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Packed();

    [GeneratedRegex(@"^(?:or|and|&|/|\+)(?:\s|$)|(?:^|\s)(?:or|and|&|/|\+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Joined();

    [GeneratedRegex(@"\b(?:beef|lamb|pork|veal|chicken|turkey|bacon|ham|steak|meat)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Meat();

    [GeneratedRegex(@"\b(?:prawns?|shrimps?|tomato(?:es)?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PeeledFood();
}
