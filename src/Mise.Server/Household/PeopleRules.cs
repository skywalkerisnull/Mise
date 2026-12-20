using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Household;

/// <summary>Validation and defaults for the people in the household.</summary>
public static class PeopleRules
{
    public const int NameMax = 40, FoodMax = 40, FoodsMax = 20, AgeMax = 120, Colours = 5;

    /// <summary>The longest note on an absence, e.g. "At Nan's".</summary>
    public const int NoteMax = 80;

    /// <summary>The most days, inclusive, that one list of absences covers.</summary>
    public const int MaxAbsenceRange = 62;

    public const string NotInHousehold = "That person isn't in the household.";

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

    /// <summary>The year someone this old was born, give or take a year; null for an age not given.</summary>
    public static short? BirthYear(int age, int thisYear) => age == 0 ? null : (short)(thisYear - age);

    /// <summary>How old someone born that year turns this year; 0 when it isn't known.</summary>
    public static int Age(short? birthYear, int thisYear) => birthYear is { } born ? Math.Clamp(thisYear - born, 0, AgeMax) : 0;

    /// <summary>Problems with an absence, keyed by proto field name; empty when it's fine. Whether the person exists is the handler's check.</summary>
    public static Dictionary<string, string> ValidateAbsence(Absence a)
    {
        var errors = AbsenceKeyErrors(a.PersonId, a.Date, a.Slot);
        if (a.Note.Trim().Length > NoteMax) errors["note"] = "Keep the note to 80 characters.";
        return errors;
    }

    /// <summary>Problems with the person, date and slot that name one absence.</summary>
    public static Dictionary<string, string> AbsenceKeyErrors(string personId, string date, MealSlot slot)
    {
        var errors = new Dictionary<string, string>();
        if (!Guid.TryParse(personId, out _)) errors["person_id"] = NotInHousehold;
        if (!Weeks.TryParse(date, out _)) errors["date"] = "Give the date as YYYY-MM-DD.";
        if (!Plans.MealSlots.IsSlot(slot)) errors["slot"] = Plans.MealSlots.Choose;
        return errors;
    }

    /// <summary>Why a range of absences can't be listed, or null when it can.</summary>
    public static string? ValidateRange(DateOnly start, DateOnly end) =>
        end < start ? "End the range on or after its start."
        : end.DayNumber - start.DayNumber + 1 > MaxAbsenceRange ? "Give a range of at most 62 days."
        : null;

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
