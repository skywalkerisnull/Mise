using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Ui;

namespace Mise.Server.Web;

/// <summary>A night a meal can move to, and what is there: "Tonight", "Swap" (a planned meal), "Vote" (only options) or "Free".</summary>
public sealed record NightOption(DateOnly Date, string State);

/// <summary>
/// Words for moving a meal that didn't happen: the nights to choose from, the panel's title and button, and the
/// consequences shown before the move. Pure: no services, no clock.
/// </summary>
public static class MoveText
{
    public const string Tonight = "Tonight";
    public const string Swap = "Swap";
    public const string Vote = "Vote";
    public const string Free = "Free";

    /// <summary>Freshness: moving a bought meal more than this many days later warns about use-by dates.</summary>
    public const int FreshDays = 3;

    /// <summary>
    /// Seven nights from the later of today and the day after <paramref name="from"/>, each with what is in
    /// <paramref name="slot"/> there. Days not in <paramref name="days"/> read as free. Leftovers of
    /// <paramref name="movingId"/> don't count: they move along with it.
    /// </summary>
    public static IReadOnlyList<NightOption> Nights(IReadOnlyList<DayPlan> days, DateOnly from, DateOnly today, MealSlot slot, string? movingId = null)
    {
        var start = from.AddDays(1) > today ? from.AddDays(1) : today;
        return Enumerable.Range(0, 7).Select(i => Night(days, start.AddDays(i), today, slot, movingId)).ToList();
    }

    /// <summary>The seven days of the week starting <paramref name="weekStart"/>, with what is in <paramref name="slot"/> on each.</summary>
    public static IReadOnlyList<NightOption> Week(IReadOnlyList<DayPlan> days, DateOnly weekStart, DateOnly today, MealSlot slot, string? movingId = null) =>
        Weeks.Days(weekStart).Select(d => Night(days, d, today, slot, movingId)).ToList();

    private static NightOption Night(IReadOnlyList<DayPlan> days, DateOnly date, DateOnly today, MealSlot slot, string? movingId)
    {
        if (date == today) return new NightOption(date, Tonight);
        var day = days.FirstOrDefault(d => d.Date == date);
        if (day is null) return new NightOption(date, Free);
        if (day.Planned(slot).Any(e => e.Id != movingId && (movingId is null || e.LeftoversOfEntryId != movingId))) return new NightOption(date, Swap);
        if (day.Options(slot).Any(e => e.Id != movingId)) return new NightOption(date, Vote);
        return new NightOption(date, Free);
    }

    /// <summary>The short name: a recipe's last word lower-cased ("roast"), else the title (a takeaway's is the place's name).</summary>
    public static string Short(MealEntry e)
    {
        if (e.Kind is not (MealKind.Recipe or MealKind.Unspecified)) return e.RecipeTitle;
        var words = e.RecipeTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0 ? e.RecipeTitle : words[^1].ToLowerInvariant();
    }

    /// <summary>"Sunday's roast didn't happen".</summary>
    public static string Title(MealEntry e) => $"{DayName(e.Date)}'s {Short(e)} didn't happen";

    /// <summary>"Move roast to Thursday 24", or "Swap roast and bolognese".</summary>
    public static string MoveButton(MealEntry e, DateOnly to, MealEntry? swapWith) =>
        swapWith is null ? $"Move {Short(e)} to {MealText.DayAndDate(to)}" : $"Swap {Short(e)} and {Short(swapWith)}";

    /// <summary>
    /// What a move changes, in order: the leftovers that follow it; a freshness warning more than
    /// <see cref="FreshDays"/> days later; where it is bought (a shopped week keeps it, else it follows into another
    /// week); and the vote it closes. Only recipe meals are bought, so only they get the freshness and shopping lines.
    /// </summary>
    public static IReadOnlyList<(AlertTone Tone, string Text)> Consequences(MealEntry e, DateOnly to, IReadOnlyList<MealEntry> leftovers,
        bool weekShopped, bool closesVote)
    {
        var lines = new List<(AlertTone, string)>();
        if (!Weeks.TryParse(e.Date, out var from)) return lines;
        var offset = to.DayNumber - from.DayNumber;

        foreach (var l in leftovers)
        {
            if (!Weeks.TryParse(l.Date, out var day)) continue;
            lines.Add((AlertTone.Info, $"{MealText.DayName(day)}'s {l.RecipeTitle} depend on this meal. They'll move to {MealText.DayAndDate(day.AddDays(offset))} too."));
        }

        if (e.Kind is MealKind.Recipe or MealKind.Unspecified)
        {
            if (offset > FreshDays)
            {
                lines.Add((AlertTone.Warn, $"That's {offset} days later. It was bought for {MealText.DayName(from)}: check the use-by dates, or freeze it today."));
            }

            if (weekShopped) lines.Add((AlertTone.Info, "Already on this week's shopping. It won't be bought again."));
            else if (Weeks.StartOf(to) != Weeks.StartOf(from)) lines.Add((AlertTone.Info, "It moves to that week's shopping list."));
        }

        if (closesVote) lines.Add((AlertTone.Info, $"{MealText.DayName(to)}'s vote closes."));
        return lines;
    }

    private static string DayName(string date) => Weeks.TryParse(date, out var d) ? MealText.DayName(d) : date;
}
