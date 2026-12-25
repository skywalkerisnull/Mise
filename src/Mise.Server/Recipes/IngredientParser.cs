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

    // A leading amount: "2", "1.5", "1/2", "2 1/2", "½", "1½", optionally a range "1-2" / "1 to 2" / "1/2 - 2/3", whose top end takes the same forms.
    // Alternatives are ordered so "2 1/2" and "1/2" win over a bare leading "2" or "1".
    [GeneratedRegex(@"^\s*(?<qty>\d+\s+\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?(?:\s*[½⅓⅔¼¾⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞])?|[½⅓⅔¼¾⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞])(?:\s*(?:-|–|to)\s*(?<max>\d+\s+\d+/\d+|\d+/\d+|\d+(?:[.,]\d+)?(?:\s*[½⅓⅔¼¾⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞])?|[½⅓⅔¼¾⅕⅖⅗⅘⅙⅚⅛⅜⅝⅞]))?\s*(?<rest>.*)$", RegexOptions.CultureInvariant)]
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
        var text = NormaliseFractions(original).TrimStart('-', '*', '•', ' ');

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

        var asWritten = notes.Count;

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

        (ingredient.Name, var preparation) = IngredientPreparation.Split(Collapse(text), ingredient.Unit);
        notes.Insert(asWritten, preparation);
        if (ingredient.Name.Length == 0)
        {
            // Nothing left to call it: fall back to the whole line rather than lose it.
            ingredient.Name = original;
        }

        ingredient.Note = string.Join("; ", notes.Where(n => n.Length > 0));
        return ingredient;
    }

    // "Pick from Vegetables:" on a line of its own starts a pick group; "Pick one from Chicken:" one that only one line of is used.
    [GeneratedRegex(@"^\s*pick\s+(?<one>one\s+)?from\s+(?<group>\S.*?)\s*:\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex PickHeading();

    /// <summary>
    /// The ingredients box's lines, one ingredient each. A line <c>Pick from &lt;Group&gt;:</c> starts a pick group (it isn't
    /// an ingredient itself): the lines after it belong to the group until a blank line or the next heading. In a group a line
    /// starting <c>?</c> is offered but not picked by default; the others are picked by default. Outside a group blank lines are
    /// skipped and a <c>?</c> means nothing. Group names match ignoring case and take their first spelling.
    /// In a <c>Pick one from &lt;Group&gt;:</c> group only one line is picked by default: the first without a <c>?</c>, else the first.
    /// </summary>
    public static IReadOnlyList<Ingredient> ParseLines(IEnumerable<string> lines)
    {
        var result = new List<Ingredient>();
        var spellings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var group = "";
        var one = false;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                group = "";
                continue;
            }

            if (HeadingOf(line) is { } heading)
            {
                group = spellings.TryGetValue(heading, out var first) ? first : spellings[heading] = heading;
                one = PickHeading().Match(line).Groups["one"].Success;
                continue;
            }

            if (group.Length == 0)
            {
                result.Add(Parse(line));
                continue;
            }

            var text = line.TrimStart();
            var offered = text.StartsWith('?');
            if (offered) text = text[1..];
            if (string.IsNullOrWhiteSpace(text)) continue;
            var ingredient = Parse(text);
            ingredient.PickGroup = group;
            ingredient.PickedByDefault = !offered;
            ingredient.PickOne = one;
            result.Add(ingredient);
        }

        foreach (var choice in result.Where(i => i.PickOne).GroupBy(i => i.PickGroup).ToList())
        {
            var usual = choice.FirstOrDefault(i => i.PickedByDefault) ?? choice.First();
            foreach (var i in choice) i.PickedByDefault = ReferenceEquals(i, usual);
        }

        return result;
    }

    /// <summary>The group a <c>Pick from &lt;Group&gt;:</c> line starts, or null for any other line.</summary>
    public static string? HeadingOf(string line)
    {
        var m = PickHeading().Match(line);
        return m.Success ? Collapse(m.Groups["group"].Value) : null;
    }

    /// <summary>
    /// The recipe's lines as the ingredients box shows them, so <see cref="ParseLines"/> reads them back the same: a group's
    /// lines come out together under one heading where the group first appears, <c>?</c> before those not picked by
    /// default, with a blank line around each group.
    /// </summary>
    public static string ToText(IEnumerable<Ingredient> lines)
    {
        var text = new List<string>();
        foreach (var (group, members) in Sections(lines))
        {
            if (group.Length == 0)
            {
                // A group before it already ended with a blank line.
                text.AddRange(members.Select(LineOf));
                continue;
            }

            if (text.Count > 0 && text[^1].Length > 0) text.Add("");
            text.Add(members[0].PickOne ? $"Pick one from {group}:" : $"Pick from {group}:");
            text.AddRange(members.Select(i => i.PickedByDefault ? LineOf(i) : "? " + LineOf(i)));
            text.Add("");
        }

        while (text.Count > 0 && text[^1].Length == 0) text.RemoveAt(text.Count - 1);
        return string.Join('\n', text);
    }

    /// <summary>
    /// The lines in sections, in the recipe's order: a run of lines outside any group is one section with group "", and each
    /// group is one section where it first appears, holding all its lines (names matched ignoring case).
    /// </summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<Ingredient> Lines)> Sections(IEnumerable<Ingredient> lines)
    {
        var all = lines.ToList();
        var sections = new List<(string Group, IReadOnlyList<Ingredient> Lines)>();
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<Ingredient>? run = null;
        foreach (var line in all)
        {
            if (line.PickGroup.Length == 0)
            {
                if (run is null)
                {
                    run = [];
                    sections.Add(("", run));
                }

                run.Add(line);
                continue;
            }

            run = null;
            if (!done.Add(line.PickGroup)) continue;
            sections.Add((line.PickGroup, all.Where(l => string.Equals(l.PickGroup, line.PickGroup, StringComparison.OrdinalIgnoreCase)).ToList()));
        }

        return sections;
    }

    /// <summary>One line of the ingredients box: as written, else rebuilt from its parts.</summary>
    public static string LineOf(Ingredient i)
    {
        if (!string.IsNullOrWhiteSpace(i.OriginalText)) return i.OriginalText;
        var parts = new List<string>();
        if (i.HasQuantity) parts.Add(QuantityFormatter.Format(i.Quantity));
        if (i.Unit.Length > 0) parts.Add(i.Unit);
        parts.Add(i.Name);
        var line = string.Join(' ', parts);
        return i.Note.Length > 0 ? $"{line}, {i.Note}" : line;
    }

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

    /// <summary>
    /// Recipe sites write "1⁄4" with the fraction slash (U+2044) or the division slash (U+2215), sometimes in superscript and
    /// subscript digits ("¹⁄₄"): read as "1/4" so the amount isn't split into "1" and a name starting "⁄4".
    /// </summary>
    private static string NormaliseFractions(string text)
    {
        if (!text.AsSpan().ContainsAny(FractionChars)) return text;
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var c = chars[i];
            if (c is '\u2044' or '\u2215') chars[i] = '/';
            else if (c is >= '\u2070' and <= '\u2079' && c is not ('\u2071' or '\u2072' or '\u2073')) chars[i] = (char)('0' + (c - '\u2070'));
            else if (c is '\u00b9') chars[i] = '1';
            else if (c is '\u00b2') chars[i] = '2';
            else if (c is '\u00b3') chars[i] = '3';
            else if (c is >= '\u2080' and <= '\u2089') chars[i] = (char)('0' + (c - '\u2080'));
        }

        return new string(chars);
    }

    private static readonly System.Buffers.SearchValues<char> FractionChars = System.Buffers.SearchValues.Create("\u2044\u2215");

    // "2 T" is tablespoons but "2 c" alone is ambiguous with names like "c. 3 eggs": only accept single
    // letters when something follows them.
    private static bool IsAmbiguousSingleLetter(string unit, string rest) => unit.Length == 1 && rest.Length == 0;

    private static string Collapse(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
