using Mise.Contracts.Plans.V1;
using Mise.Server.Pantry;

namespace Mise.Server.Household;

/// <summary>A person's name and the foods they must not or won't eat, for <see cref="FoodWarnings"/>.</summary>
public sealed record PersonFoods(Guid Id, string Name, IReadOnlyList<string> Allergies, IReadOnlyList<string> Dislikes);

/// <summary>
/// Finds people's allergies and dislikes in a recipe's ingredients. Warnings never block anything. Dislikes match
/// whole words (<see cref="IngredientMatch"/>: in order, ignoring case and plurals). Allergies match that too, and a
/// one-word allergy also matches the end of a word ("nuts" in "walnuts", "milk" in "buttermilk"): a missed allergen
/// is worse than an extra warning.
/// </summary>
public static class FoodWarnings
{
    /// <summary>
    /// One warning per person and food, listing every ingredient it matched in the recipe's order: allergies before
    /// dislikes, then by person name, then by food. A dislike that is also the person's allergy is left out.
    /// </summary>
    public static IReadOnlyList<FoodWarning> Find(Guid recipeId, IReadOnlyList<string> ingredientNames, IReadOnlyList<PersonFoods> people)
    {
        if (ingredientNames.Count == 0 || people.Count == 0) return [];
        var ingredients = ingredientNames.Select(name => (Name: name, Words: IngredientMatch.Words(name))).ToList();
        var found = new List<FoodWarning>();
        foreach (var person in people)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            AddMatches(found, recipeId, person, FoodWarningKind.Allergy, person.Allergies, AllergyMatches, ingredients, seen);
            AddMatches(found, recipeId, person, FoodWarningKind.Dislike, person.Dislikes, IngredientMatch.Matches, ingredients, seen);
        }

        return found
            .OrderBy(w => w.Kind)
            .ThenBy(w => w.PersonName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(w => w.PersonId, StringComparer.Ordinal)
            .ThenBy(w => w.Food, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AddMatches(
        List<FoodWarning> found, Guid recipeId, PersonFoods person, FoodWarningKind kind, IReadOnlyList<string> foods,
        Func<string[], string[], bool> matches, List<(string Name, string[] Words)> ingredients, HashSet<string> seen)
    {
        foreach (var food in foods)
        {
            var words = IngredientMatch.Words(food);
            // Seen across both lists, so a food that is an allergy isn't also flagged as a dislike.
            if (words.Length == 0 || !seen.Add(string.Join(' ', words))) continue;
            var matched = ingredients.Where(i => matches(words, i.Words)).Select(i => i.Name).ToList();
            if (matched.Count == 0) continue;
            var warning = new FoodWarning
            {
                RecipeId = recipeId.ToString(),
                PersonId = person.Id.ToString(),
                PersonName = person.Name,
                Kind = kind,
                Food = food.Trim(),
            };
            warning.Ingredients.AddRange(matched);
            found.Add(warning);
        }
    }

    /// <summary>Whether an allergy (e.g. "nuts") is in an ingredient name (e.g. "chopped walnuts").</summary>
    public static bool AllergyMatches(string food, string ingredient) => AllergyMatches(IngredientMatch.Words(food), IngredientMatch.Words(ingredient));

    /// <summary>Whether a dislike (e.g. "mushrooms") is in an ingredient name (e.g. "button mushrooms"): whole words only.</summary>
    public static bool DislikeMatches(string food, string ingredient) => IngredientMatch.Matches(food, ingredient);

    private static bool AllergyMatches(string[] food, string[] ingredient) =>
        IngredientMatch.Matches(food, ingredient)
        || (food.Length == 1 && ingredient.Any(word => word.EndsWith(food[0], StringComparison.Ordinal)));
}
