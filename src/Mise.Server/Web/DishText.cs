using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Web;

/// <summary>Words for the dishes of a pick-and-mix meal (en-AU). Pure.</summary>
public static class DishText
{
    /// <summary>In the order they're eaten.</summary>
    public static readonly (Course Course, string Name)[] Courses =
        [(Course.Entree, "Entrée"), (Course.Main, "Main"), (Course.Sauce, "Sauce"), (Course.Side, "Side"), (Course.Dessert, "Dessert")];

    public static string Name(Course course) => Courses.FirstOrDefault(c => c.Course == course).Name ?? "";

    /// <summary>By course, then in the order they were added.</summary>
    public static IEnumerable<MealEntry> Order(IEnumerable<MealEntry> dishes) => dishes.OrderBy(d => d.Course);

    /// <summary>
    /// What's served with a meal, on one line: "with Pepper sauce, Mash and Greens · Entrée: Soup · Dessert: Pavlova"; null with nothing.
    /// </summary>
    public static string? Line(IReadOnlyList<MealEntry> dishes)
    {
        if (dishes.Count == 0) return null;
        static bool Apart(MealEntry d) => d.Course is Course.Entree or Course.Dessert;
        var parts = new List<string>();
        var beside = dishes.Where(d => !Apart(d)).Select(d => d.RecipeTitle).ToList();
        if (beside.Count > 0) parts.Add("with " + HomeText.JoinAnd(beside));
        parts.AddRange(dishes.Where(Apart).GroupBy(d => d.Course).Select(g => $"{Name(g.Key)}: {HomeText.JoinAnd(g.Select(d => d.RecipeTitle))}"));
        return string.Join(" · ", parts);
    }
}
