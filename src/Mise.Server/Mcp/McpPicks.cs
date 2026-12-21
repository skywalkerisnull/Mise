using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Mcp;

/// <summary>A tool's picks argument: null leaves the choice to the meal or the recipe.</summary>
internal static class McpPicks
{
    public const string Description = "For a recipe with \"pick from these\" groups (ingredients with a pickGroup): the names to use, e.g. [\"pumpkin\", \"parsnip\"]. Leave out for the meal's picks, else the recipe's defaults; [] picks none.";

    public static IngredientPicks? Of(string[]? names)
    {
        if (names is null) return null;
        var picks = new IngredientPicks();
        picks.Names.AddRange(names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()));
        return picks;
    }
}
