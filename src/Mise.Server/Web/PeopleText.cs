using System.Globalization;
using Mise.Contracts.Household.V1;

namespace Mise.Server.Web;

/// <summary>Words the People screens use (en-AU, sentence case). Pure: no services.</summary>
public static class PeopleText
{
    private static readonly string[] NumberWords = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    /// <summary>A portion or a sum of them, to the nearest quarter: "½", "¾", "1", "1½", "3¼".</summary>
    public static string Portion(double portion)
    {
        var quarters = (int)Math.Round(portion * 4, MidpointRounding.AwayFromZero);
        var whole = quarters / 4;
        var fraction = (quarters % 4) switch { 1 => "¼", 2 => "½", 3 => "¾", _ => "" };
        if (whole == 0 && fraction.Length > 0) return fraction;
        return whole.ToString(CultureInfo.InvariantCulture) + fraction;
    }

    /// <summary>"Parent, full portion", "Child, 9, ¾ portion", "Parent, 1½ portions".</summary>
    public static string RowSub(Person person)
    {
        var portion = person.Portion == 1 ? "full portion" : Portions(person.Portion);
        return $"{RoleText(person)}, {portion}";
    }

    /// <summary>The role, with the age when given: "Parent", "Child, 9".</summary>
    public static string RoleText(Person person)
    {
        var role = person.Role == HouseholdRole.Parent ? "Parent" : "Child";
        return person.Age > 0 ? $"{role}, {person.Age.ToString(CultureInfo.InvariantCulture)}" : role;
    }

    /// <summary>How much the household eats, and so what recipes cook for.</summary>
    public static string Summary(IReadOnlyList<Person> people)
    {
        if (people.Count == 0) return "Add who eats here and Mise works out how much to cook.";
        var total = people.Sum(p => (decimal)p.Portion);
        var cookFor = ((int)Math.Ceiling(total)).ToString(CultureInfo.InvariantCulture);
        if (people.Count == 1) return $"Just one of us: {Portions((double)total)}, so recipes cook for {cookFor}.";
        var count = people.Count < NumberWords.Length ? NumberWords[people.Count] : people.Count.ToString(CultureInfo.InvariantCulture);
        return $"All {count} of us is {Portions((double)total)}, so recipes cook for {cookFor}.";
    }

    /// <summary>What a portion means, under the portion picker.</summary>
    public static string PortionHint(double portion) => portion switch
    {
        0.5 => "About half an adult serve.",
        0.75 => "About three-quarters of an adult serve.",
        1 => "An adult serve.",
        1.5 => "One and a half adult serves.",
        _ => "Leave it unset for their usual: an adult serve for a parent, three-quarters for a child.",
    };

    public static string AllergyChip(string food) => $"Allergic to {food}";

    public static string DislikeChip(string food) => $"Doesn't like {food}";

    /// <summary>"½ portion", "1 portion", "1½ portions", "3¼ portions".</summary>
    private static string Portions(double portion) => $"{Portion(portion)} {(portion > 1 ? "portions" : "portion")}";
}
