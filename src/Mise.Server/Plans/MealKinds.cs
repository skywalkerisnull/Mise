using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>
/// What sort of meal an entry is: a recipe, a freezer meal, leftovers or takeaway. Exactly one id
/// matching the kind is set (a note has none and must say its kind); an unspecified kind is inferred from that id, so older clients keep working.
/// </summary>
public static class MealKinds
{
    public const int NoteMax = 200;
    public const string OneMeal = "Choose one meal: a recipe, a freezer meal, leftovers or a takeaway place.";

    /// <summary>The entry's kind, and any problems keyed by proto field name.</summary>
    public static (MealKind Kind, Dictionary<string, string> Errors) Resolve(MealEntry input)
    {
        var errors = new Dictionary<string, string>();
        var set = new List<MealKind>(4);
        if (input.RecipeId.Length > 0) set.Add(MealKind.Recipe);
        if (input.FreezerBatchId.Length > 0) set.Add(MealKind.Freezer);
        if (input.LeftoversOfEntryId.Length > 0) set.Add(MealKind.Leftovers);
        if (input.TakeawayPlaceId.Length > 0) set.Add(MealKind.Takeaway);

        var kind = MealKind.Unspecified;
        if (input.Kind == MealKind.Note && set.Count == 0)
        {
            kind = MealKind.Note;
            if (input.Note.Trim().Length == 0) errors["note"] = "Say what it is.";
        }
        else if (set.Count != 1 || input.Kind is not (MealKind.Unspecified or MealKind.Recipe or MealKind.Freezer or MealKind.Leftovers or MealKind.Takeaway)
            || (input.Kind != MealKind.Unspecified && input.Kind != set[0]))
        {
            errors["kind"] = OneMeal;
        }
        else
        {
            kind = set[0];
        }

        if (input.ExtraToFreeze > 0 && kind is not (MealKind.Recipe or MealKind.Unspecified))
        {
            errors["extra_to_freeze"] = "Only a recipe you cook can have extra to freeze.";
        }

        if (input.Note.Trim().Length > NoteMax) errors["note"] = "Keep the note under 200 characters.";
        return (kind, errors);
    }
}
