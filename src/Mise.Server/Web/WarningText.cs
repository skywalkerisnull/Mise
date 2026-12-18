using System.Globalization;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Web;

/// <summary>
/// Allergy and dislike copy (en-AU) for the recipe page, the add sheet and the plan. Allergies are danger alerts,
/// dislikes a muted note; neither ever blocks anything. Pure.
/// </summary>
public static class WarningText
{
    private static readonly CultureInfo AuCulture = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>One per allergen, in the order first warned: "Contains peanuts — Ella and Sam are allergic".</summary>
    public static IReadOnlyList<string> Headlines(IEnumerable<FoodWarning> warnings) =>
        AllergyGroups(warnings).Select(g => Headline(g.Food, g.Warnings)).ToList();

    /// <summary>Allergy warnings grouped by food (case ignored), first-warned first.</summary>
    public static IReadOnlyList<(string Food, IReadOnlyList<FoodWarning> Warnings)> AllergyGroups(IEnumerable<FoodWarning> warnings) =>
        warnings.Where(w => w.Kind == FoodWarningKind.Allergy)
            .GroupBy(w => Key(w.Food))
            .Select(g => (Lower(g.First().Food), (IReadOnlyList<FoodWarning>)g.ToList()))
            .ToList();

    /// <summary>"Contains peanuts — Ella is allergic" for one group of <see cref="AllergyGroups"/>.</summary>
    public static string Headline(string food, IReadOnlyList<FoodWarning> group)
    {
        var names = group.Select(w => w.PersonName).Distinct(StringComparer.Ordinal).ToList();
        return $"Contains {food} — {HomeText.JoinAnd(names)} {(names.Count == 1 ? "is" : "are")} allergic";
    }

    /// <summary>"Peanut butter and crushed peanuts are in this recipe." / "Peanut butter is in this recipe."</summary>
    public static string Detail(FoodWarning warning)
    {
        var ingredients = warning.Ingredients.Where(i => i.Trim().Length > 0).Select(i => i.Trim()).ToList();
        if (ingredients.Count == 0) ingredients.Add(warning.Food.Trim());
        return $"{Capitalise(HomeText.JoinAnd(ingredients))} {(ingredients.Count == 1 ? "is" : "are")} in this recipe.";
    }

    /// <summary>One per person, in the order first warned: "Sam doesn't like mushrooms or olives".</summary>
    public static IReadOnlyList<string> DislikeNotes(IEnumerable<FoodWarning> warnings) =>
        warnings.Where(w => w.Kind == FoodWarningKind.Dislike)
            .GroupBy(w => w.PersonId)
            .Select(g => $"{g.First().PersonName} doesn't like {JoinOr(g.Select(w => Lower(w.Food)).Distinct(StringComparer.OrdinalIgnoreCase))}")
            .ToList();

    /// <summary>The food, capitalised, for a chip: "Peanuts".</summary>
    public static string Chip(FoodWarning warning) => Capitalise(warning.Food.Trim());

    /// <summary>An add-sheet row's danger chips, one per allergen: "Peanuts · Ella", "Peanuts · Ella and Sam".</summary>
    public static IReadOnlyList<string> RowChips(IEnumerable<FoodWarning> warnings) =>
        AllergyGroups(warnings)
            .Select(g => $"{Chip(g.Warnings[0])} · {HomeText.JoinAnd(g.Warnings.Select(w => w.PersonName).Distinct(StringComparer.Ordinal))}")
            .ToList();

    /// <summary>The chips an ingredient line gets: each food that matched it, once, allergies (Danger) first.</summary>
    public static IReadOnlyList<(string Text, bool Danger)> IngredientChips(string ingredient, IEnumerable<FoodWarning> warnings)
    {
        var name = ingredient.Trim();
        return warnings
            .Where(w => w.Ingredients.Any(i => string.Equals(i.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(w => w.Kind == FoodWarningKind.Allergy ? 0 : 1)
            .Select(w => (Text: Chip(w), Danger: w.Kind == FoodWarningKind.Allergy))
            .DistinctBy(c => Key(c.Text))
            .ToList();
    }

    /// <summary>A who's eating toggle: "Ella is eating, allergic to peanuts", "Mum isn't eating".</summary>
    public static string EaterLabel(string name, string personId, bool eating, IEnumerable<FoodWarning> warnings)
    {
        var allergies = warnings.Where(w => w.Kind == FoodWarningKind.Allergy && w.PersonId == personId)
            .Select(w => Lower(w.Food)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var label = $"{name} {(eating ? "is" : "isn't")} eating";
        return allergies.Count == 0 ? label : $"{label}, allergic to {HomeText.JoinAnd(allergies)}";
    }

    /// <summary>Whether <paramref name="personId"/> is allergic to something in the warnings.</summary>
    public static bool IsAllergic(string personId, IEnumerable<FoodWarning> warnings) =>
        warnings.Any(w => w.Kind == FoodWarningKind.Allergy && w.PersonId == personId);

    /// <summary>"mushrooms", "mushrooms or olives", "mushrooms, olives or capers".</summary>
    private static string JoinOr(IEnumerable<string> words)
    {
        var list = words.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " or " + list[^1],
        };
    }

    private static string Key(string food) => food.Trim().ToLower(AuCulture);

    /// <summary>A food read inside a sentence: "Peanuts" → "peanuts" (only the first letter, so "Brazil nuts" would read "brazil nuts" but "pine Nuts" stays).</summary>
    private static string Lower(string food)
    {
        var trimmed = food.Trim();
        return trimmed.Length == 0 ? trimmed : char.ToLower(trimmed[0], AuCulture) + trimmed[1..];
    }

    private static string Capitalise(string text) =>
        text.Length == 0 ? text : char.ToUpper(text[0], AuCulture) + text[1..];
}
