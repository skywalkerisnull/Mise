using System.Text.RegularExpressions;
using Mise.Server.Plans;

namespace Mise.Server.Products;

/// <summary>
/// An ingredient's name as you'd shop for it: "225g plain flour", "melted butter for greasing" and "sprinkle of nut-meg" are plain
/// flour, butter and nutmeg. Only amounts, preparation and spelling go. Words that change what's bought stay (brown, unsalted, dried).
/// </summary>
public static partial class IngredientNames
{
    // Other names and spellings of the same thing, over the whole name or part of it.
    private static readonly (Regex Pattern, string Name)[] Same =
    [
        (Of(@"nut meg"), "nutmeg"),
        (Of(@"corn flour"), "cornflour"),
        (Of(@"(?:s r|sr) flour"), "self raising flour"),
        (Of(@"wholemeal self raising flour"), "self raising wholemeal flour"),
        (Of(@"fetta"), "feta"),
        (Of(@"yogh?urts?"), "yoghurt"),
        (Of(@"^(?:\d+ )?(?:cans?|tins?|tinned)(?: of)?\b"), "canned"),
        (Of(@"canned coconut (milk|cream)"), "coconut $1"),
        (Of(@"canned (?:diced|crushed) tomatoe?s?"), "canned tomatoes"),
        (Of(@"^(?:(?:bicarb(?:onate)?|baking) (?:of )?soda|soda bi ?carb(?:onate)?|bi carb(?:onate)? (?:of )?soda)$"), "bicarb soda"),
        (Of(@"^(?:(?:crushed|minced|fresh|raw) )*garlic(?: (?:cloves?|crushed|minced))*$"), "garlic"),
        (Of(@"^(?:cloves?) (?:of )?garlic$"), "garlic"),
        (Of(@"^granulated sugar$"), "white sugar"),
        (Of(@"^condensed milk$"), "sweetened condensed milk"),
        (Of(@"^unsweetened cocoa powder$"), "cocoa powder"),
        (Of(@"^scotch fingers?$"), "scotch finger biscuits"),
    ];

    /// <summary>The name without amounts or preparation, in words worth searching a shop for.</summary>
    public static string Clean(string name)
    {
        var text = Amounts().Replace(name.Trim().ToLowerInvariant(), " ");
        text = Purpose().Replace(text, "");
        text = Join(Marks().Replace(text, " "));
        text = Join(Measures().Replace(text, ""));
        text = Join(Preparation().Replace(text, " "));
        foreach (var (pattern, same) in Same) text = Join(pattern.Replace(text, same));
        return text;
    }

    /// <summary>What two names have in common when they're the same thing to buy: <see cref="Clean"/>, with every word singular.</summary>
    public static string Plain(string name) => string.Join(' ', Clean(name).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(ShoppingListBuilder.Singular));

    private static string Join(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static Regex Of(string words) => new(words[0] == '^' ? words : $@"\b(?:{words})\b", RegexOptions.CultureInvariant);

    // "225g", "x 340ml", "6.5 tablespoons"; not the 70% of a chocolate, or five spice's 5.
    [GeneratedRegex(@"(?:\bx\s*)?(?<![\p{L}\d.,/])\d+(?:[.,/]\d+)?\s*(?:kg|g|mg|ml|l|cm|cups?|tbsps?|tablespoons?|tsps?|teaspoons?)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Amounts();

    [GeneratedRegex(@"\s+(?:for (?:deep |shallow )?(?:dusting|greasing|frying|brushing|topping|rolling|sprinkling|serving|garnish)|to (?:serve|taste|garnish)|in batches)\b.*$", RegexOptions.CultureInvariant)]
    private static partial Regex Purpose();

    // "/" and "&" stay: "brown/caster" and "salt & pepper" are more than one thing.
    [GeneratedRegex(@"[\s\-–—,.;:()*]+", RegexOptions.CultureInvariant)]
    private static partial Regex Marks();

    [GeneratedRegex(@"^(?:to taste |as needed |(?:a )?(?:pinch|dash|sprinkle|splash|drops?|knob|cups?|cartons?|packets?|punnets?|jars?|bottles?|bags?)(?: of)? )+(?=\S)", RegexOptions.CultureInvariant)]
    private static partial Regex Measures();

    [GeneratedRegex(@"\b(?:melted|softened|chopped|beaten|sifted|peeled|juiced|finely|roughly|coarsely|stiffly|lightly|large|medium)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Preparation();
}
