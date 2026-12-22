using System.Globalization;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Ui;

namespace Mise.Server.Web;

/// <summary>
/// Words the plan screens use for meals (en-AU, sentence case). Pure: no services, no clock.
/// </summary>
public static class MealText
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>How often a takeaway place has been ordered from: "Not ordered yet", "Ordered once", "Ordered twice", "Ordered 6 times".</summary>
    public static string Ordered(int count) => count switch
    {
        <= 0 => "Not ordered yet",
        1 => "Ordered once",
        2 => "Ordered twice",
        _ => $"Ordered {count} times",
    };

    /// <summary>The kind's colour. An unspecified kind reads as a recipe (entries made before kinds existed).</summary>
    public static KindTone Tone(MealKind kind) => kind switch
    {
        MealKind.Freezer => KindTone.Freezer,
        MealKind.Leftovers => KindTone.Leftovers,
        MealKind.Takeaway => KindTone.Takeaway,
        _ => KindTone.Recipe,
    };

    public static IconName Icon(MealKind kind) => kind switch
    {
        MealKind.Freezer => IconName.Freezer,
        MealKind.Leftovers => IconName.Leftovers,
        MealKind.Takeaway => IconName.Takeaway,
        MealKind.Note => IconName.Leaf,
        _ => IconName.Recipe,
    };

    /// <summary>"Recipe", "Freezer", "Leftovers", "Takeaway" or "Quick" (no recipe).</summary>
    public static string Word(MealKind kind) => kind switch
    {
        MealKind.Freezer => "Freezer",
        MealKind.Leftovers => "Leftovers",
        MealKind.Takeaway => "Takeaway",
        MealKind.Note => "Quick",
        _ => "Recipe",
    };

    /// <summary>The meal's colour: a meal cooked just for the freezer takes the freezer's.</summary>
    public static KindTone Tone(MealEntry entry) => entry.FreezerCook ? KindTone.Freezer : Tone(entry.Kind);

    public static IconName Icon(MealEntry entry) => entry.FreezerCook ? IconName.Freezer : Icon(entry.Kind);

    /// <summary>The kind's word, or "Freezer cook" for a meal cooked just for the freezer.</summary>
    public static string Word(MealEntry entry) => entry.FreezerCook ? "Freezer cook" : Word(entry.Kind);

    /// <summary>"6:00 pm" for a meal's serve time ("18:00"); null when it has none.</summary>
    public static string? ServeClock(MealEntry entry) =>
        ServeTimes.TryParse(entry.ServeTime, out var t) && t is { } time ? time.ToString("h:mm tt", Au).ToLowerInvariant() : null;

    /// <summary>"Serve 6:00 pm"; null when the meal has no serve time.</summary>
    public static string? Serve(MealEntry entry) => ServeClock(entry) is { } clock ? $"Serve {clock}" : null;

    /// <summary>"2.9 kg · medium" for a planned roast's weight and doneness, "1.2 kg" with no doneness; null when no weight is kept.</summary>
    public static string? Roast(MealEntry entry) => entry.WeightGrams <= 0 ? null
        : entry.Doneness == Mise.Contracts.Cooking.V1.Doneness.Unspecified ? $"{MealRoasts.KgText(entry.WeightGrams)} kg"
        : $"{MealRoasts.KgText(entry.WeightGrams)} kg · {Cooking.RoastCalculator.DonenessName(entry.Doneness).ToLowerInvariant()}";

    /// <summary>"Monday".</summary>
    public static string DayName(DateOnly date) => date.ToString("dddd", Au);

    /// <summary>"Friday 25".</summary>
    public static string DayAndDate(DateOnly date) => date.ToString("dddd d", Au);

    /// <summary>"Friday 25 December".</summary>
    public static string LongDate(DateOnly date) => date.ToString("dddd d MMMM", Au);

    /// <summary>
    /// The line under a meal's title: "Recipe · serves 6 + 4 for Monday, 2 extra to freeze", "Leftovers from Sunday",
    /// "Freezer · frozen 3 October", "Takeaway · Two large, one garlic bread". A freezer meal the batch ran short for says
    /// "Freezer · 3 portions for 4"; with people in the household (<paramref name="people"/>), a meal nobody's eating says
    /// "Recipe · nobody's home".
    /// </summary>
    public static string Detail(MealEntry entry, int people = 0)
    {
        if (entry.FreezerCook) return $"Freezer cook · {(entry.ExtraToFreeze == 1 ? "1 portion" : $"{entry.ExtraToFreeze} portions")}";
        if (people > 0 && entry.Servings == 0) return $"{Word(entry.Kind)} · nobody's home";
        // Only part of the meal may be in the freezer, so say which: the rest still has to be made.
        var part = entry.FrozenPart.Length > 0 ? $" · {entry.FrozenPart}" : "";
        switch (entry.Kind)
        {
            case MealKind.Leftovers:
                return Weeks.TryParse(entry.LeftoversSourceDate, out var source) ? $"Leftovers from {DayName(source)}" : "Leftovers";
            case MealKind.Freezer when entry.Servings < entry.ServingsNeeded:
                return $"Freezer · {(entry.Servings == 1 ? "1 portion" : $"{entry.Servings} portions")} for {entry.ServingsNeeded}{part}";
            case MealKind.Freezer:
                return $"Freezer{part}" + (Weeks.TryParse(entry.FrozenOn, out var frozen) ? $" · frozen {frozen.ToString("d MMMM", Au)}" : "");
            case MealKind.Note:
                return "Quick · no recipe";
            case MealKind.Takeaway:
                return entry.Note.Length > 0 ? $"Takeaway · {entry.Note}" : "Takeaway";
            default:
                var text = $"Recipe · serves {entry.Servings}";
                var leftovers = entry.Leftovers.Sum(l => l.Servings);
                if (leftovers > 0)
                {
                    var first = entry.Leftovers
                        .Select(l => Weeks.TryParse(l.Date, out var d) ? d : (DateOnly?)null)
                        .Where(d => d is not null)
                        .Min();
                    text += first is { } day ? $" + {leftovers} for {DayName(day)}" : $" + {leftovers} for leftovers";
                }

                if (entry.ExtraToFreeze > 0) text += $", {entry.ExtraToFreeze} extra to freeze";
                return text;
        }
    }

    /// <summary>
    /// <see cref="Detail"/> beside the meal's kind chip, which already says the kind: "Serves 4 + 4 for Monday", not
    /// "Recipe · serves 4 + 4 for Monday"; "" when the kind is all it would say.
    /// </summary>
    public static string DetailBesideKind(MealEntry entry, int people = 0)
    {
        var detail = Detail(entry, people);
        var word = Word(entry);
        if (detail == word) return "";
        if (!detail.StartsWith(word + " · ", StringComparison.Ordinal)) return detail;
        var rest = detail[(word.Length + 3)..];
        return rest.Length == 0 ? rest : char.ToUpper(rest[0], Au) + rest[1..];
    }

    /// <summary>The add panel's main button: "Plan Rosso's Pizza for Friday" once the choice and day are known, else "Plan it".</summary>
    public static string PlanButton(MealKind kind, string? choiceTitle, DateOnly? date) =>
        !string.IsNullOrWhiteSpace(choiceTitle) && date is { } d ? $"Plan {choiceTitle} for {DayName(d)}" : "Plan it";

    /// <summary>The button for <paramref name="count"/> ticked rows: one names it, several count them ("Plan 2 dishes for Friday").</summary>
    public static string PlanButton(MealKind kind, int count, string? firstTitle, DateOnly? date) =>
        count > 1 ? PlanMany(date).Replace("{n}", count.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
            : count == 1 ? PlanButton(kind, firstTitle, date) : PlanButton(kind, null, date);

    /// <summary>The several-rows button with <c>{n}</c> for the count, which panel.js fills in as rows are ticked.</summary>
    public static string PlanMany(DateOnly? date) => date is { } d ? $"Plan {{n}} dishes for {DayName(d)}" : "Plan {n} dishes";
}
