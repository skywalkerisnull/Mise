using System.Globalization;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Web;

/// <summary>
/// A saved meal's form. Each dish travels as a hidden field, "r:{recipe id}" or "n:{what it is}", beside its course; in an address
/// the two are one value, "{course}|r:{id}". Pure.
/// </summary>
public static class SavedMealForm
{
    /// <summary>"Roast beef with Pepper sauce and Mash · Dessert: Pavlova".</summary>
    public static string Line(SavedMeal meal)
    {
        var dishes = Plans.SavedMealRules.MainFirst(meal.Dishes, d => d.Course);
        if (dishes.Count == 0) return "Nothing in it yet";
        var rest = DishText.Line([.. DishText.Order(dishes.Skip(1).Select(d => new MealEntry { RecipeTitle = d.Title, Course = d.Course }))]);
        return rest is null ? dishes[0].Title : rest.StartsWith("with ", StringComparison.Ordinal) ? $"{dishes[0].Title} {rest}" : $"{dishes[0].Title} · {rest}";
    }

    public static string Value(SavedDish dish) => dish.RecipeId.Length > 0 ? "r:" + dish.RecipeId : "n:" + dish.Title;

    public static string ToQuery(SavedDish dish) => ((int)dish.Course).ToString(CultureInfo.InvariantCulture) + "|" + Value(dish);

    /// <summary>The dish a field names, its title looked up in <paramref name="titles"/> (recipe id to title); null when it names nothing.</summary>
    public static SavedDish? Parse(string? value, string? course, IReadOnlyDictionary<string, string>? titles = null)
    {
        if (value is null || value.Length < 3 || value[1] != ':' || value[2..].Trim() is not { Length: > 0 } rest) return null;
        var dish = value[0] switch
        {
            'r' => new SavedDish { RecipeId = rest, Title = titles?.GetValueOrDefault(rest) ?? "" },
            'n' => new SavedDish { Title = rest },
            _ => null,
        };
        if (dish is not null && int.TryParse(course, NumberStyles.None, CultureInfo.InvariantCulture, out var c) && Enum.IsDefined((Course)c)) dish.Course = (Course)c;
        return dish;
    }

    public static SavedDish? FromQuery(string? value, IReadOnlyDictionary<string, string> titles) =>
        value?.Split('|', 2) is [var course, var dish] ? Parse(dish, course, titles) : null;

    /// <summary>The form as posted: the dishes kept, in order, then whatever was chosen to add.</summary>
    public static SavedMeal Read(string? id, string? name, string[]? dishes, string[]? courses, string[]? remove, string? addRecipe, string? addNote, string? addCourse)
    {
        var meal = new SavedMeal { Id = id ?? "", Name = (name ?? "").Trim() };
        meal.Dishes.AddRange((dishes ?? [])
            .Where((_, i) => !(remove ?? []).Contains(i.ToString(CultureInfo.InvariantCulture)))
            .Zip((courses ?? []).Where((_, i) => !(remove ?? []).Contains(i.ToString(CultureInfo.InvariantCulture))).Concat(Enumerable.Repeat("", 50)), (d, c) => Parse(d, c))
            .OfType<SavedDish>());
        meal.Dishes.AddRange(new[] { Parse("r:" + addRecipe, addCourse), Parse("n:" + addNote, addCourse) }.OfType<SavedDish>());
        return meal;
    }

    /// <summary>A planned meal and what's served with it, to save. Only recipes are kept as recipes; a freezer meal or leftovers stay by name.</summary>
    public static SavedMeal From(MealEntry meal, IEnumerable<MealEntry> dishes)
    {
        var saved = new SavedMeal();
        saved.Dishes.AddRange(dishes.Prepend(meal).Select(e => new SavedDish
        {
            RecipeId = e.RecipeId, Title = e.RecipeTitle, Course = e.Id == meal.Id && e.Course == Course.Unspecified ? Course.Main : e.Course,
        }));
        return saved;
    }
}
