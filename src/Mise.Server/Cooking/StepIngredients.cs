using Mise.Contracts.Recipes.V1;
using Mise.Server.Pantry;

namespace Mise.Server.Cooking;

/// <summary>
/// Which method step each ingredient belongs to. An ingredient goes to the first step whose text contains, as a
/// whole word with plurals folded (<see cref="IngredientMatch.Words"/>), any word of its name that is 3 or more
/// letters long and not a joining word ("and", "the" …). An ingredient no step names belongs to no step. Pure.
/// </summary>
public static class StepIngredients
{
    private const int MinimumLetters = 3;

    // Joining words in an ingredient's name ("salt and pepper") say nothing about which step uses it.
    private static readonly HashSet<string> JoiningWords = new(StringComparer.Ordinal) { "and", "the", "for", "with", "plus" };

    /// <summary>One list per step, in step order, of the 0-based indexes of the ingredients it uses, in ingredient
    /// order.</summary>
    public static IReadOnlyList<int>[] Assign(IReadOnlyList<Ingredient> ingredients, IReadOnlyList<string> stepTexts)
    {
        var stepWords = stepTexts.Select(t => IngredientMatch.Words(t).ToHashSet(StringComparer.Ordinal)).ToArray();
        var result = new List<int>[stepTexts.Count];
        for (var s = 0; s < result.Length; s++) result[s] = [];

        for (var i = 0; i < ingredients.Count; i++)
        {
            var words = IngredientMatch.Words(ingredients[i].Name)
                .Where(w => w.Length >= MinimumLetters && !JoiningWords.Contains(w))
                .ToArray();
            if (words.Length == 0) continue;
            for (var s = 0; s < stepWords.Length; s++)
            {
                if (!words.Any(stepWords[s].Contains)) continue;
                result[s].Add(i);
                break;
            }
        }

        return result;
    }
}
