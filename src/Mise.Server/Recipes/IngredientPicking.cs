using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Recipes;

/// <summary>
/// "Pick from these": which of a recipe's lines are used. A line outside a pick group always is; one in a group is used when
/// picked, or, with no picks given, when it's picked by default. A "pick one" group always gives exactly one: its usual, unless
/// another is picked (so picks made before the group existed still buy it, and both ticked means the change). Names match ignoring case and surrounding space. Pure: the
/// shopping list, the cook planner (and <c>js/cook-calc.js</c>'s copy) and the pickers all go through it.
/// </summary>
public static class IngredientPicking
{
    public const int MaxPicks = 100;
    public const int MaxGroupLength = 50;

    /// <summary>Whether the recipe has any pick group at all.</summary>
    public static bool HasGroups(IEnumerable<Ingredient> lines) => lines.Any(l => l.PickGroup.Length > 0);

    /// <summary>Whether <paramref name="line"/>, one of <paramref name="lines"/> (the recipe's, or at least its group's), is used, given <paramref name="picks"/> (null: the defaults).</summary>
    public static bool Uses(Ingredient line, IEnumerable<Ingredient> lines, IngredientPicks? picks)
    {
        if (line.PickGroup.Length == 0) return true;
        if (!line.PickOne) return picks is null ? line.PickedByDefault : Named(line, picks);
        var group = lines.Where(l => Same(l.PickGroup, line.PickGroup)).ToList();
        var usual = group.Find(l => l.PickedByDefault) ?? group[0];
        var chosen = picks is null ? usual : group.Find(l => !Same(l.Name, usual.Name) && Named(l, picks)) ?? usual;
        return ReferenceEquals(line, chosen);
    }

    /// <summary>The lines used, in the recipe's order.</summary>
    public static List<Ingredient> Used(IEnumerable<Ingredient> lines, IngredientPicks? picks)
    {
        var all = lines as IReadOnlyCollection<Ingredient> ?? [.. lines];
        return all.Where(l => Uses(l, all, picks)).ToList();
    }

    /// <summary>The picks as names actually in the recipe's groups (defaults when null), in the recipe's order; null when it has no groups.</summary>
    public static IngredientPicks? Resolve(IEnumerable<Ingredient> lines, IngredientPicks? picks)
    {
        var grouped = lines.Where(l => l.PickGroup.Length > 0).ToList();
        if (grouped.Count == 0) return null;
        var resolved = new IngredientPicks();
        resolved.Names.AddRange(grouped.Where(l => Uses(l, grouped, picks)).Select(l => l.Name).Distinct(StringComparer.OrdinalIgnoreCase));
        return resolved;
    }

    /// <summary>The groups in the recipe's order, each with its lines.</summary>
    public static IReadOnlyList<(string Group, IReadOnlyList<Ingredient> Lines)> Groups(IEnumerable<Ingredient> lines) =>
        lines.Where(l => l.PickGroup.Length > 0).GroupBy(l => l.PickGroup, StringComparer.OrdinalIgnoreCase)
            .Select(g => (g.First().PickGroup, (IReadOnlyList<Ingredient>)g.ToList())).ToList();

    /// <summary>Stored form: null for the defaults, else the names.</summary>
    public static string[]? Store(IngredientPicks? picks) => picks is null ? null : [.. picks.Names.Select(n => n.Trim()).Where(n => n.Length > 0).Take(MaxPicks)];

    /// <summary>From the stored form.</summary>
    public static IngredientPicks? Load(string[]? stored)
    {
        if (stored is null) return null;
        var picks = new IngredientPicks();
        picks.Names.AddRange(stored);
        return picks;
    }

    private static bool Named(Ingredient line, IngredientPicks picks) => picks.Names.Any(n => Same(n, line.Name));

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
