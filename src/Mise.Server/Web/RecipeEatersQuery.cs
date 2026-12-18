using Mise.Contracts.Household.V1;

namespace Mise.Server.Web;

/// <summary>The recipe page's <c>?eaters=</c> query: absent means everyone, "none" (or empty) nobody, else comma-separated ids. Pure.</summary>
public static class RecipeEatersQuery
{
    /// <summary>The value a toggle submits when it leaves nobody eating.</summary>
    public const string Nobody = "none";

    /// <summary>Who's eating, in household order; unknown ids are dropped.</summary>
    public static IReadOnlyList<string> Parse(string? eaters, IReadOnlyList<Person> people)
    {
        if (eaters is null) return people.Select(p => p.Id).ToList();
        var ids = eaters.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        return people.Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToList();
    }

    /// <summary>What the recipe serves for <paramref name="eating"/>: their portions rounded up, or the recipe's own servings with nobody.</summary>
    public static int Serves(IReadOnlyList<Person> people, IReadOnlyCollection<string> eating, int recipeServings)
    {
        var serves = HomeText.Serves(people.Where(p => eating.Contains(p.Id)));
        return serves >= 1 ? serves : Math.Max(recipeServings, 1);
    }
}
