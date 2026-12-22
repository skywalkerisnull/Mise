using System.Globalization;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Notifications;

/// <summary>When thaw reminders come: <paramref name="DaysBefore"/> the meal's day, at <paramref name="Time"/> local.</summary>
public sealed record ThawLeadSetting(int DaysBefore, TimeOnly Time)
{
    public const int MaxDays = 7;

    public static ThawLeadSetting Default { get; } = new(1, new TimeOnly(17, 0));
}

/// <summary>Something a cook session has to say at a moment: a heat change, a roast going in or coming out.</summary>
/// <param name="Key">Names it within the session, so the same moment is sent once.</param>
public sealed record CookAlert(string Key, DateTimeOffset At, string Title, string Body);

/// <summary>What a push says: kept small, as the service worker shows it (sw.js).</summary>
/// <param name="Tag">Replaces an earlier notification with the same tag (the same timer, the same meal).</param>
public sealed record PushPayload(string Title, string Body, string Url, string Tag);

/// <summary>The pure rules of notifications: when each is due, who gets it, and what a person has turned on.</summary>
public static class NotificationRules
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>How long before the start-by time the heads-up comes.</summary>
    public static readonly TimeSpan HeadsUp = TimeSpan.FromMinutes(15);

    /// <summary>
    /// How late a notification is still worth sending (after a restart, or with the server busy): a timer or the oven
    /// minutes, a start-by a little longer, a thaw reminder hours.
    /// </summary>
    public static TimeSpan Grace(NotificationKind kind) =>
        kind == NotificationKinds.CookTimers ? TimeSpan.FromMinutes(5)
        : kind == NotificationKinds.StartBy ? TimeSpan.FromMinutes(10)
        : kind == NotificationKinds.Thaw ? TimeSpan.FromHours(12)
        : TimeSpan.FromHours(1);

    /// <summary>Due at or before <paramref name="now"/>, and not so long ago it's no use.</summary>
    public static bool IsDue(DateTimeOffset due, DateTimeOffset now, TimeSpan grace) => due <= now && now - due <= grace;

    /// <summary>The start-by notifications for a meal that should start at <paramref name="start"/>: the heads-up, then the start.</summary>
    public static IReadOnlyList<(DateTimeOffset Due, bool HeadsUp)> StartByTimes(DateTimeOffset start) => [(start - HeadsUp, true), (start, false)];

    /// <summary>When to say to thaw a freezer meal on <paramref name="mealDate"/>, by a person's lead: days before, at a time of day.</summary>
    public static DateTimeOffset ThawAt(DateOnly mealDate, ThawLeadSetting lead, TimeZoneInfo zone) =>
        ServeTimes.At(mealDate.AddDays(-lead.DaysBefore), lead.Time, zone);

    /// <summary>Whether a kind is on: what the person set, else the kind's default.</summary>
    public static bool IsOn(NotificationKind kind, IReadOnlyDictionary<string, bool> set) => set.TryGetValue(kind.Id, out var on) ? on : kind.DefaultOn;

    /// <summary>
    /// Who gets a notification: the people named for it (a meal's cooks) who have it on, or, when nobody's named,
    /// everyone who has it on. Never the person who caused it.
    /// </summary>
    public static IReadOnlyList<Guid> Recipients(IReadOnlyCollection<Guid> named, IEnumerable<Guid> haveItOn, Guid? actor = null)
    {
        var on = haveItOn.ToHashSet();
        var to = named.Count > 0 ? named.Where(on.Contains) : on;
        return [.. to.Where(p => p != actor).Distinct()];
    }

    /// <summary>
    /// The moments a cook session's plan calls for: each heat change (oven on, up, down, off), and a roast's own stages
    /// (oven on, into the oven, turned down, out to rest), which the heat changes leave to it.
    /// </summary>
    public static IReadOnlyList<CookAlert> CookAlerts(CookPlan plan, RoastProfile? profile)
    {
        var alerts = new List<CookAlert>();
        foreach (var heat in plan.Heat)
        {
            if (heat.Time is null) continue;
            alerts.Add(new CookAlert($"heat:{(int)heat.Appliance}:{heat.Celsius}", heat.Time.ToDateTimeOffset(), Web.CookPlanText.HeatTitle(heat), heat.Dish));
        }

        if (plan.Roast is { } roast && profile is not null)
        {
            var dish = plan.Steps.FirstOrDefault()?.Dish is { Length: > 0 } d ? d : "The roast";
            foreach (var step in roast.Steps)
            {
                if (step.StartTime is null) continue;
                var at = step.StartTime.ToDateTimeOffset();
                var title = step.Kind switch
                {
                    // The timeline's own words (CookPlanText.Rows).
                    RoastStepKind.Preheat => $"Turn the oven on to {(profile.InitialMinutes > 0 ? Web.CookPlanText.InitialHeat(profile) : $"{profile.OvenC} °C")}",
                    RoastStepKind.Initial => $"Into the oven at {Web.CookPlanText.InitialHeat(profile)}",
                    RoastStepKind.Roast => profile.InitialMinutes > 0 ? $"Turn the oven down to {profile.OvenC} °C" : $"Into the oven at {profile.OvenC} °C",
                    RoastStepKind.Rest => "Out to rest",
                    _ => null,
                };
                if (title is not null) alerts.Add(new CookAlert($"roast:{(int)step.Kind}", at, title, dish));
            }
        }

        return [.. alerts.OrderBy(a => a.At)];
    }

    /// <summary>"tonight", "tomorrow", "on Tuesday" or "on Tue 5 Jan": how far off a meal's day is, said plainly.</summary>
    public static string When(DateOnly date, MealSlot slot, DateOnly today)
    {
        var meal = SlotWord(slot);
        if (date == today) return slot == MealSlot.Dinner ? "tonight" : $"today's {meal}";
        if (date == today.AddDays(1)) return $"tomorrow's {meal}";
        if (date > today && date <= today.AddDays(6)) return $"{date.ToString("dddd", Au)}'s {meal}";
        return $"{meal} on {date.ToString("ddd d MMM", Au)}";
    }

    public static string SlotWord(MealSlot slot) => slot switch
    {
        MealSlot.Breakfast => "breakfast",
        MealSlot.Lunch => "lunch",
        MealSlot.Snacks => "snacks",
        MealSlot.Supper => "supper",
        _ => "dinner",
    };

    /// <summary>"lasagne" from "Lasagne", for the middle of a sentence; an acronym ("BBQ ribs") is left alone.</summary>
    public static string InSentence(string name) =>
        name.Length >= 2 && char.IsUpper(name[0]) && !char.IsUpper(name[1]) ? char.ToLower(name[0], Au) + name[1..] : name;

    /// <summary>"5:10 pm", in the household's zone.</summary>
    public static string Clock(DateTimeOffset at, TimeZoneInfo zone) => Web.CookPlanText.Clock(at, zone);
}
