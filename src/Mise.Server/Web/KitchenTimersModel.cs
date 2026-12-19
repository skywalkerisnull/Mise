using System.Globalization;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;

namespace Mise.Server.Web;

/// <summary>A step's offer on the add form: "Time step 7 · 10 min", or just its name for the label list.</summary>
public sealed record TimerSuggestion(int StepNumber, string Label, int Seconds);

/// <summary>
/// What a kitchen timers area shows: the household's timers as the API listed them, the server's clock they are
/// counted against (sent to the page as <c>data-kt-now</c>, so a phone whose clock is off still agrees), and where its
/// forms go. On a cook screen it holds the session's timers and the standalone ones, its forms answer with
/// <c>#cook-live</c>; on the Cook tab it holds them all and its forms answer with <c>#kitchen-timers</c>.
/// </summary>
public sealed record KitchenTimersModel(IReadOnlyList<KitchenTimer> Timers, DateTimeOffset Now, TimeZoneInfo Zone, long Stamp)
{
    public const string CookTabUrl = "/cook";

    /// <summary>The fragment kitchen-timers.js re-fetches on the Cook tab.</summary>
    public const string LiveUrl = "/cook/timers/_live";

    public IReadOnlyList<Person> People { get; init; } = [];

    public string MeId { get; init; } = "";

    /// <summary>The cook session this screen is in: new timers belong to it. Null on the Cook tab.</summary>
    public string? SessionId { get; init; }

    /// <summary>The address every form comes back to.</summary>
    public string Back { get; init; } = CookTabUrl;

    /// <summary>The element an htmx answer replaces: <c>#cook-live</c> in cook mode, else <c>#kitchen-timers</c>.</summary>
    public string Target => SessionId is null ? "#kitchen-timers" : "#cook-live";

    /// <summary>The current step's offer on the add form, in cook mode.</summary>
    public TimerSuggestion? Suggestion { get; init; }

    /// <summary>A refused action's message, on the Cook tab (cook mode shows it in #cook-live's alert).</summary>
    public string? Error { get; init; }

    /// <summary>Where a timer is up to now: RUNNING past its end is DONE, even between the API's read and this render.</summary>
    public KitchenTimerState StateOf(KitchenTimer t) =>
        t.State == KitchenTimerState.Running && t.EndsAt is { } end && end.ToDateTimeOffset() <= Now ? KitchenTimerState.Done : t.State;

    /// <summary>Whole seconds left (rounded up) while running, as kept while paused, 0 once done.</summary>
    public int SecondsLeft(KitchenTimer t) => StateOf(t) switch
    {
        KitchenTimerState.Running => Math.Max(0, (int)Math.Ceiling((t.EndsAt.ToDateTimeOffset() - Now).TotalSeconds)),
        KitchenTimerState.Paused => t.PausedRemainingSeconds,
        _ => 0,
    };

    /// <summary>The done timers, whose alarms are sounding, longest ringing first.</summary>
    public IReadOnlyList<KitchenTimer> Alarms => Timers.Where(t => StateOf(t) == KitchenTimerState.Done).OrderBy(t => t.EndsAt.ToDateTimeOffset()).ToList();

    /// <summary>The running timers, soonest to end first, then the paused, least left first.</summary>
    public IReadOnlyList<KitchenTimer> Counting => Timers
        .Where(t => StateOf(t) is KitchenTimerState.Running or KitchenTimerState.Paused)
        .OrderBy(t => StateOf(t) == KitchenTimerState.Running ? 0 : 1)
        .ThenBy(t => SecondsLeft(t))
        .ToList();

    public bool Any => Alarms.Count > 0 || Counting.Count > 0;

    /// <summary>"Ends 6:42 pm" while running; "Paused" while paused; "Ended 6:42 pm" once done.</summary>
    public string When(KitchenTimer t) => StateOf(t) switch
    {
        KitchenTimerState.Running => $"Ends {CookPlanText.Clock(t.EndsAt.ToDateTimeOffset(), Zone)}",
        KitchenTimerState.Paused => "Paused",
        KitchenTimerState.Done => $"Ended {CookPlanText.Clock(t.EndsAt.ToDateTimeOffset(), Zone)}",
        _ => "",
    };

    /// <summary>"Set by Dad", "Set by you"; empty when whoever set it has gone.</summary>
    public string SetBy(KitchenTimer t)
    {
        if (t.CreatedByPersonId.Length == 0) return "";
        if (t.CreatedByPersonId == MeId) return "Set by you";
        return SetterName(t) is { } name ? $"Set by {name}" : "";
    }

    /// <summary>The name of whoever set it when that's someone else ("Pasta · Dad"); null for you or someone gone.</summary>
    public string? SetterName(KitchenTimer t) =>
        t.CreatedByPersonId.Length == 0 || t.CreatedByPersonId == MeId ? null : People.FirstOrDefault(p => p.Id == t.CreatedByPersonId)?.Name;

    /// <summary>The server's clock for <c>data-kt-now</c>, in milliseconds since 1970.</summary>
    public string NowAttribute => Now.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);

    /// <summary>A timer's end for <c>data-kt-end</c> (milliseconds since 1970); null when it has none.</summary>
    public static string? EndAttribute(KitchenTimer t) =>
        t.EndsAt is { } end ? end.ToDateTimeOffset().ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>What kitchen-timers.js counts by (<c>data-kt-state</c>).</summary>
    public string DataState(KitchenTimer t) => StateOf(t) switch
    {
        KitchenTimerState.Running => "running",
        KitchenTimerState.Paused => "paused",
        KitchenTimerState.Done => "done",
        _ => "dismissed",
    };

    public string? StateClass(KitchenTimer t) => StateOf(t) switch
    {
        KitchenTimerState.Running => "timer--running",
        KitchenTimerState.Paused => "timer--paused",
        KitchenTimerState.Done => "timer--done",
        _ => null,
    };

    /// <summary>"/cook/timers/{id}/{action}".</summary>
    public static string ActionUrl(KitchenTimer t, string action) => $"/cook/timers/{Uri.EscapeDataString(t.Id)}/{action}";

    /// <summary>The timers a cook screen shows: this session's and the standalone ones.</summary>
    public static IReadOnlyList<KitchenTimer> ForSession(IEnumerable<KitchenTimer> timers, string sessionId) =>
        timers.Where(t => t.CookSessionId.Length == 0 || t.CookSessionId == sessionId).ToList();

    /// <summary>Builds the model from a List answer.</summary>
    public static KitchenTimersModel From(ListKitchenTimersResponse list, DateTimeOffset fallbackNow, TimeZoneInfo zone, string? sessionId = null)
    {
        var now = list.Now is { } n ? n.ToDateTimeOffset() : fallbackNow;
        var timers = sessionId is null ? list.Timers.ToList() : ForSession(list.Timers, sessionId);
        return new KitchenTimersModel(timers, now, zone, list.Stamp) { SessionId = sessionId };
    }

    /// <summary>A step's offer: its first clause as the label, and its minutes when it has a duration.</summary>
    public static TimerSuggestion? Suggest(CookStep? step)
    {
        if (step is null) return null;
        var label = CookText.Clause(step.Text);
        if (label.EndsWith('…')) label = label[..^1].TrimEnd();
        if (label.Length > 40) label = label[..40].TrimEnd();
        return label.Length == 0 ? null : new TimerSuggestion(step.Number, label, Math.Max(0, step.Minutes) * 60);
    }
}

/// <summary>
/// Reads the add-a-timer form: a step's offer ("use=step"), a quick preset (its seconds in "preset"), a typed "time"
/// ("10", "10:00", "1:05:00"), or the minutes stepper, in that order.
/// </summary>
public static class KitchenTimerInput
{
    /// <summary>The quick presets, in minutes.</summary>
    public static readonly IReadOnlyList<int> PresetMinutes = [1, 3, 5, 8, 10, 12, 15, 20];

    /// <summary>"10" (minutes), "10:00" (m:ss), "1:05:00" (h:mm:ss); null when it isn't one of those.</summary>
    public static int? ParseTime(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return null;
        var parts = t.Split(':');
        if (parts.Length > 3 || parts.Any(p => p.Length == 0 || p.Length > 4 || !p.All(char.IsAsciiDigit))) return null;
        var n = parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray();
        return n.Length switch
        {
            1 => n[0] * 60,
            2 when n[1] < 60 => n[0] * 60 + n[1],
            3 when n[1] < 60 && n[2] < 60 => n[0] * 3600 + n[1] * 60 + n[2],
            _ => null,
        };
    }

    /// <summary>The label and seconds the form asks for, or an error to show when the time can't be read.</summary>
    public static (string Label, int Seconds, string? Error) Read(Func<string, string?> field)
    {
        if (field("use") == "step")
        {
            var stepSeconds = int.TryParse(field("step_seconds"), NumberStyles.None, CultureInfo.InvariantCulture, out var ss) ? ss : 0;
            return ((field("step_label") ?? "").Trim(), stepSeconds, null);
        }

        var label = (field("label") ?? "").Trim();
        if (int.TryParse(field("preset"), NumberStyles.None, CultureInfo.InvariantCulture, out var preset)) return (label, preset, null);

        var typed = field("time");
        if (!string.IsNullOrWhiteSpace(typed))
        {
            return ParseTime(typed) is { } seconds
                ? (label, seconds, null)
                : (label, 0, "Type the time as minutes, like 10, or minutes and seconds, like 2:30.");
        }

        return int.TryParse(field("minutes"), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var minutes)
            ? (label, Math.Clamp(minutes, 0, 1440) * 60, null)
            : (label, 0, "Choose how long the timer runs.");
    }
}
