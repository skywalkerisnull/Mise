using System.Globalization;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>
/// The add sheet's "Which days?": one meal ticked on several days and slots. A day is posted as <c>days=YYYY-MM-DD:slot</c>
/// (slot 1 breakfast, 2 lunch, 3 dinner). The quick picks and the week steps are submit buttons (<c>mode=quick:…</c>,
/// <c>mode=week:…</c>) that re-render the sheet with the days changed, so they work without JavaScript. Pure.
/// </summary>
public static class BulkDays
{
    /// <summary>How many weeks past the opened day's week the day picker can step.</summary>
    public const int WeeksAhead = 3;

    public const string TwoNights = "quick:2";
    public const string ThreeNights = "quick:3";
    public const string WeekdayLunches = "quick:lunch";
    public const string NextWeek = "week:next";
    public const string PreviousWeek = "week:previous";

    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>"2026-12-20:3".</summary>
    public static string Format(BatchDay day) => $"{Weeks.ToText(day.Date)}:{(int)day.Slot}";

    /// <summary>The posted days that name a real day and slot, in order, each once.</summary>
    public static IReadOnlyList<BatchDay> Parse(IEnumerable<string?>? posted)
    {
        var days = new List<BatchDay>();
        foreach (var text in posted ?? [])
        {
            var parts = (text ?? "").Split(':');
            if (parts.Length == 2 && Weeks.TryParse(parts[0], out var date)
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var slot) && MealSlots.Parse(slot) is not null)
            {
                days.Add(new BatchDay(date, (MealSlot)slot));
            }
        }

        return MealBatches.Order(days);
    }

    /// <summary>Whether <paramref name="mode"/> is a quick pick or a week step (re-render, don't plan).</summary>
    public static bool IsStep(string? mode) =>
        mode is not null && (mode.StartsWith("quick:", StringComparison.Ordinal) || mode.StartsWith("week:", StringComparison.Ordinal));

    /// <summary>The days a quick pick ticks: consecutive dinners from <paramref name="start"/>, or the weekday lunches of the week shown.</summary>
    /// <param name="weekShown">The Saturday of the week the picker shows.</param>
    /// <param name="today">Lunches already past aren't ticked.</param>
    public static IReadOnlyList<BatchDay>? Quick(string? mode, DateOnly start, DateOnly weekShown, DateOnly today) => mode switch
    {
        TwoNights => Nights(start, 2),
        ThreeNights => Nights(start, 3),
        WeekdayLunches => Lunches(weekShown, today),
        _ => null,
    };

    /// <summary><paramref name="count"/> dinners in a row from <paramref name="start"/>.</summary>
    public static IReadOnlyList<BatchDay> Nights(DateOnly start, int count) =>
        Enumerable.Range(0, count).Select(i => new BatchDay(start.AddDays(i), MealSlot.Dinner)).ToList();

    /// <summary>Monday to Friday lunches of the Saturday–Friday week from <paramref name="weekStart"/>, from today on.</summary>
    public static IReadOnlyList<BatchDay> Lunches(DateOnly weekStart, DateOnly today) =>
        Enumerable.Range(2, 5).Select(i => weekStart.AddDays(i)).Where(d => d >= today).Select(d => new BatchDay(d, MealSlot.Lunch)).ToList();

    /// <summary>The week the picker shows after a week step, kept within the opened day's week and <see cref="WeeksAhead"/> after.</summary>
    public static DateOnly StepWeek(string? mode, DateOnly shown, DateOnly openedWeek) => Clamp(mode switch
    {
        NextWeek => shown.AddDays(7),
        PreviousWeek => shown.AddDays(-7),
        _ => shown,
    }, openedWeek);

    /// <summary>A shown week within the opened day's week and <see cref="WeeksAhead"/> weeks after it.</summary>
    public static DateOnly Clamp(DateOnly shown, DateOnly openedWeek)
    {
        var week = Weeks.StartOf(shown);
        var last = openedWeek.AddDays(7 * WeeksAhead);
        return week < openedWeek ? openedWeek : week > last ? last : week;
    }

    /// <summary>"3 nights" when every day is a dinner, else "3 days".</summary>
    public static string Count(IReadOnlyCollection<BatchDay> days) =>
        days.All(d => d.Slot == MealSlot.Dinner)
            ? days.Count == 1 ? "1 night" : $"{days.Count} nights"
            : days.Count == 1 ? "1 day" : $"{days.Count} days";

    /// <summary>"Mon 28 dinner": a day outside the week shown, listed so it isn't forgotten.</summary>
    public static string Short(BatchDay day) => $"{day.Date.ToString("ddd d", Au)} {PlanView.SlotName(day.Slot).ToLowerInvariant()}";
}
