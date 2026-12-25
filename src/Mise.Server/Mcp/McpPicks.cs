using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Mcp;

/// <summary>A tool's picks argument: null leaves the choice to the meal or the recipe.</summary>
internal static class McpPicks
{
    public const string Description = "For a recipe with \"pick from these\" groups (ingredients with a pickGroup): the names to use, e.g. [\"pumpkin\", \"parsnip\"]. Leave out for the meal's picks, else the recipe's defaults; [] picks none. A group marked pickOne always uses exactly one: name another to swap it for the usual.";

    public const string WithDescription = "Other recipes to cook with it though the plan doesn't serve them together (sides, a saved meal's other recipes from list_saved_meals), as recipe ids: all ready at the same time. Nothing is planned or bought for them.";
    public const string WithWeightsDescription = "The weight in grams of each of withRecipeIds, in the same order, for those that are roasts or per-kilo recipes; 0 for the rest.";

    /// <summary>Recipes cooked alongside (<c>extra_dishes</c>), each with its weight when given.</summary>
    public static IReadOnlyList<AdHocDish> With(string[]? recipeIds, int[]? weightGrams) =>
        [.. (recipeIds ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select((id, i) => new AdHocDish
        {
            RecipeId = id.Trim(), WeightGrams = weightGrams is { } w && i < w.Length ? w[i] : 0,
        })];

    public static IngredientPicks? Of(string[]? names)
    {
        if (names is null) return null;
        var picks = new IngredientPicks();
        picks.Names.AddRange(names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()));
        return picks;
    }
}
