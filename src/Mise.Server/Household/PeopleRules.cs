using Mise.Contracts.Household.V1;

namespace Mise.Server.Household;

/// <summary>Validation and defaults for the people in the household.</summary>
public static class PeopleRules
{
    public const int NameMax = 40, FoodMax = 40, FoodsMax = 20, AgeMax = 120, Colours = 5;

    /// <summary>The portions a person can eat, in adult portions.</summary>
    public static readonly decimal[] Portions = [0.5m, 0.75m, 1m, 1.5m];

    /// <summary>Problems with a person, keyed by proto field name; empty when it's fine.</summary>
    public static Dictionary<string, string> Validate(Person p)
    {
        var errors = new Dictionary<string, string>();
        var name = p.Name.Trim();
        if (name.Length == 0) errors["name"] = "Give the person a name.";
        else if (name.Length > NameMax) errors["name"] = "Keep the name to 40 characters.";

        if (p.Role is not (HouseholdRole.Parent or HouseholdRole.Child)) errors["role"] = "Choose parent or child.";
        if (ToPortion(p.Portion) is null) errors["portion"] = "Choose a portion: ½, ¾, 1 or 1½.";
        if (FoodsError(p.Allergies) is { } allergies) errors["allergies"] = allergies;
        if (FoodsError(p.Dislikes) is { } dislikes) errors["dislikes"] = dislikes;
        if (p.Age is < 0 or > AgeMax) errors["age"] = "Give an age from 0 to 120, or leave it blank.";
        if (p.AvatarColour is < 0 or > Colours) errors["avatar_colour"] = "Choose a colour from 1 to 5.";
        return errors;
    }

    /// <summary>The portion as stored, or null when it isn't one of the four.</summary>
    public static decimal? ToPortion(double portion) =>
        double.IsFinite(portion) && portion is > 0 and < 10 && Portions.Contains((decimal)portion) ? (decimal)portion : null;

    private static string? FoodsError(IEnumerable<string> foods)
    {
        var clean = CleanFoods(foods);
        if (clean.Any(f => f.Length > FoodMax)) return "Keep each one to 40 characters.";
        return clean.Count > FoodsMax ? "That's a lot: keep it to 20." : null;
    }

    /// <summary>Trimmed, single-spaced, without empties, de-duplicated ignoring case (the first spelling wins).</summary>
    public static IReadOnlyList<string> CleanFoods(IEnumerable<string> foods)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var clean = new List<string>();
        foreach (var food in foods)
        {
            var tidy = Collapse(food);
            if (tidy.Length > 0 && seen.Add(tidy)) clean.Add(tidy);
        }

        return clean;
    }

    /// <summary>The name as compared for uniqueness: trimmed, lower case, single spaces.</summary>
    public static string NameKey(string name) => Collapse(name).ToLowerInvariant();

    public static decimal DefaultPortion(HouseholdRole role) => role == HouseholdRole.Child ? 0.75m : 1m;

    /// <summary>The least used of colours 1 to 5, lowest first.</summary>
    public static int NextColour(IEnumerable<int> used)
    {
        var counts = used.Where(c => c is >= 1 and <= Colours).GroupBy(c => c).ToDictionary(g => g.Key, g => g.Count());
        return Enumerable.Range(1, Colours).MinBy(c => counts.GetValueOrDefault(c));
    }

    private static string Collapse(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
