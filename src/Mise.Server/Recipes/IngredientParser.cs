using System.Globalization;
using System.Text.RegularExpressions;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Recipes;

/// <summary>
/// Turns a free-text ingredient line ("2 1/2 cups plain flour, sifted") into a structured
/// <see cref="Ingredient"/>. Best effort: whatever it cannot read stays in the name, and the
/// original line is always kept.
/// </summary>
public static partial class IngredientParser
{
    // Spellings → canonical unit. Count words keep their singular form as the unit.
    private static readonly Dictionary<string, string> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["g"] = "g", ["gm"] = "g", ["gms"] = "g", ["gram"] = "g", ["grams"] = "g", ["gramme"] = "g", ["grammes"] = "g",
        ["kg"] = "kg", ["kgs"] = "kg", ["kilo"] = "kg", ["kilos"] = "kg", ["kilogram"] = "kg", ["kilograms"] = "kg",
        ["mg"] = "mg",
        ["ml"] = "ml", ["mls"] = "ml", ["millilitre"] = "ml", ["millilitres"] = "ml", ["milliliter"] = "ml", ["milliliters"] = "ml",
        ["l"] = "l", ["litre"] = "l", ["litres"] = "l", ["liter"] = "l", ["liters"] = "l",
        ["tsp"] = "tsp", ["tsps"] = "tsp", ["teaspoon"] = "tsp", ["teaspoons"] = "tsp", ["t"] = "tsp",
        ["tbsp"] = "tbsp", ["tbsps"] = "tbsp", ["tbs"] = "tbsp", ["tablespoon"] = "tbsp", ["tablespoons"] = "tbsp", ["T"] = "tbsp",
        ["cup"] = "cup", ["cups"] = "cup", ["c"] = "cup",
        ["oz"] = "oz", ["ounce"] = "oz", ["ounces"] = "oz",
        ["lb"] = "lb", ["lbs"] = "lb", ["pound"] = "lb", ["pounds"] = "lb",
        ["clove"] = "clove", ["cloves"] = "clove",
        ["can"] = "can", ["cans"] = "can", ["tin"] = "can", ["tins"] = "can",
        ["pinch"] = "pinch", ["pinches"] = "pinch",
        ["bunch"] = "bunch", ["bunches"] = "bunch",
        ["slice"] = "slice", ["slices"] = "slice",
        ["sprig"] = "sprig", ["sprigs"] = "sprig",
        ["handful"] = "handful", ["handfuls"] = "handful",
        ["packet"] = "packet", ["packets"] = "packet", ["pkt"] = "packet", ["pkts"] = "packet",
        ["stalk"] = "stalk", ["stalks"] = "stalk",
        ["sheet"] = "sheet", ["sheets"] = "sheet",
    };

    private static readonly Dictionary<char, decimal> VulgarFractions = new()
    {
        ['½'] = 0.5m, ['⅓'] = 1m / 3, ['⅔'] = 2m / 3, ['¼'] = 0.25m, ['¾'] = 0.75m,
        ['⅕'] = 0.2m, ['⅖'] = 0.4m, ['⅗'] = 0.6m, ['⅘'] = 0.8m, ['⅙'] = 1m / 6, ['⅚'] = 5m / 6,
        ['⅛'] = 0.125m, ['⅜'] = 0.375m, ['⅝'] = 0.625m, ['⅞'] = 0.875m,
    };

    // A leading amount: "2", "1.5", "1/2", "2 1/2", "½", "1½", optionally a range "1-2" / "1 to 2".
    // Alternatives are ordered so "2 1/2" and "1/2" win over a bare leading "2" or "1".
    [GeneratedRegex(@"^\s*(?<qty>\d+\s+\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?(?:\s*[½⅓⅔¼¾⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞])?|[½⅓⅔¼¾⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞])(?:\s*(?:-|–|to)\s*(?<max>\d+(?:[.,]\d+)?(?:\s*\d+/\d+)?|[½⅓⅔¼¾⅛]))?\s*(?<rest>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingAmount();

    // "200g", "500ml": a number fused to its unit.
    [GeneratedRegex(@"^(?<unit>[a-zA-Z]+)\.?(?:\s+|$)(?<rest>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingWord();

    [GeneratedRegex(@"\s*\((?<note>[^)]*)\)\s*", RegexOptions.CultureInvariant)]
    private static partial Regex Parenthetical();

    public static Ingredient Parse(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var original = Collapse(line);
        var ingredient = new Ingredient { OriginalText = original };
        var text = original.TrimStart('-', '*', '•', ' ');

        var notes = new List<string>();
        var amount = LeadingAmount().Match(text);
        var qtyText = amount.Success ? amount.Groups["qty"].Value.Trim() : "";
        if (qtyText.Length > 0 && TryParseQuantity(qtyText, out var qty))
        {
            ingredient.Quantity = (double)Math.Round(qty, 4);
            text = amount.Groups["rest"].Value;
            if (amount.Groups["max"].Success)
            {
                notes.Add($"{qtyText}–{amount.Groups["max"].Value.Trim()}");
            }

            var word = LeadingWord().Match(text);
            if (word.Success && Units.TryGetValue(word.Groups["unit"].Value, out var unit)
                && !IsAmbiguousSingleLetter(word.Groups["unit"].Value, word.Groups["rest"].Value))
            {
                ingredient.Unit = unit;
                text = word.Groups["rest"].Value;
            }

            if (text.StartsWith("of ", StringComparison.OrdinalIgnoreCase))
            {
                text = text[3..];
            }
        }

        // Parenthetical asides become notes: "butter (softened)".
        text = Parenthetical().Replace(text, m =>
        {
            notes.Add(m.Groups["note"].Value.Trim());
            return " ";
        });

        // Everything after the first comma is preparation: "onion, finely diced".
        var comma = text.IndexOf(',');
        if (comma >= 0)
        {
            notes.Add(text[(comma + 1)..].Trim());
            text = text[..comma];
        }

        ingredient.Name = Collapse(text);
        if (ingredient.Name.Length == 0)
        {
            // Nothing left to call it: fall back to the whole line rather than lose it.
            ingredient.Name = original;
        }

        ingredient.Note = string.Join("; ", notes.Where(n => n.Length > 0));
        return ingredient;
    }

    public static IReadOnlyList<Ingredient> ParseLines(IEnumerable<string> lines) =>
        lines.Where(l => !string.IsNullOrWhiteSpace(l)).Select(Parse).ToList();

    internal static bool TryParseQuantity(string text, out decimal value)
    {
        value = 0;
        var parts = text.Replace(',', '.').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in parts)
        {
            var part = raw;
            // "1½" → whole number then vulgar fraction.
            if (part.Length > 1 && VulgarFractions.TryGetValue(part[^1], out var trailing))
            {
                if (!decimal.TryParse(part[..^1], NumberStyles.Number, CultureInfo.InvariantCulture, out var whole))
                {
                    return false;
                }

                value += whole + trailing;
                continue;
            }

            if (part.Length == 1 && VulgarFractions.TryGetValue(part[0], out var vulgar))
            {
                value += vulgar;
                continue;
            }

            var slash = part.IndexOf('/');
            if (slash > 0)
            {
                if (!decimal.TryParse(part[..slash], NumberStyles.Number, CultureInfo.InvariantCulture, out var num)
                    || !decimal.TryParse(part[(slash + 1)..], NumberStyles.Number, CultureInfo.InvariantCulture, out var den)
                    || den == 0)
                {
                    return false;
                }

                value += num / den;
                continue;
            }

            if (!decimal.TryParse(part, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
            {
                return false;
            }

            value += number;
        }

        return value > 0;
    }

    // "2 T" is tablespoons but "2 c" alone is ambiguous with names like "c. 3 eggs": only accept single
    // letters when something follows them.
    private static bool IsAmbiguousSingleLetter(string unit, string rest) => unit.Length == 1 && rest.Length == 0;

    private static string Collapse(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
