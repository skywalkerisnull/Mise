using System.Globalization;
using Mise.Contracts.Household.V1;

namespace Mise.Server.Web;

/// <summary>
/// Reads the person form's text (posted, or carried back in the query after a refused plain post) onto a
/// <see cref="Person"/>. A value left null keeps what the person has. Validation stays with the API: an age that is
/// not a number becomes -1 so the API's age message comes back.
/// </summary>
public static class PersonFormValues
{
    private static readonly char[] FoodSeparators = [',', '\n', '\r', ';'];

    public static void Apply(Person person, string? name, string? role, string? portion, string? age, string? allergies, string? dislikes)
    {
        if (name is not null) person.Name = name.Trim();
        if (role is not null) person.Role = role.Trim() switch { "1" => HouseholdRole.Parent, "2" => HouseholdRole.Child, _ => HouseholdRole.Unspecified };
        if (portion is not null) person.Portion = double.TryParse(portion, NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : 0;
        if (age is not null)
        {
            var text = age.Trim();
            person.Age = text.Length == 0 ? 0 : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var a) ? a : -1;
        }

        if (allergies is not null) Replace(person.Allergies, allergies);
        if (dislikes is not null) Replace(person.Dislikes, dislikes);
    }

    /// <summary>Comma-separated foods: "peanuts, sesame" → ["peanuts", "sesame"]. The API trims and de-duplicates.</summary>
    public static IReadOnlyList<string> Foods(string text) =>
        text.Split(FoodSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void Replace(Google.Protobuf.Collections.RepeatedField<string> field, string text)
    {
        field.Clear();
        field.AddRange(Foods(text));
    }
}
