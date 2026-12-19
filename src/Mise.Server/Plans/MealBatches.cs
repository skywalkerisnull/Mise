using System.Globalization;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>A day and slot one meal is planned on.</summary>
public sealed record BatchDay(DateOnly Date, MealSlot Slot);

/// <summary>What a day of a batch is: the day it's cooked, leftovers of that, or a meal from the freezer.</summary>
public enum BatchRole { Cook, Leftovers, Freezer }

/// <summary>One day of a planned batch.</summary>
/// <param name="PastFridge">Leftovers more than 3 days after the cooking day: some portions should be frozen.</param>
public sealed record BatchPlanDay(BatchDay Day, BatchRole Role, bool PastFridge);

/// <summary>
/// One meal (a recipe or a freezer batch) planned on several days at once. A recipe is cooked once (the first day and
/// slot, with every later one its leftovers, up to <see cref="LeftoversRules.MaxDays"/> on) or cooked each time; a
/// freezer batch is a freezer meal each day, taking its portions. Pure.
/// </summary>
public static class MealBatches
{
    public const int MaxDays = 14;

    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>The days by date then slot, each once.</summary>
    public static IReadOnlyList<BatchDay> Order(IEnumerable<BatchDay> days) =>
        days.Distinct().OrderBy(d => d.Date).ThenBy(d => d.Slot).ToList();

    /// <summary>Null when the days can be planned; else why not.</summary>
    public static string? CheckDays(IReadOnlyCollection<BatchDay> days) => days.Count switch
    {
        0 => "Tick at least one day.",
        > MaxDays => $"That's a lot of days: keep it to {MaxDays}.",
        _ => null,
    };

    /// <summary>Each of the <paramref name="ordered"/> days and what it is.</summary>
    public static IReadOnlyList<BatchPlanDay> Plan(MealKind kind, bool cookOnce, IReadOnlyList<BatchDay> ordered)
    {
        if (kind == MealKind.Freezer) return ordered.Select(d => new BatchPlanDay(d, BatchRole.Freezer, false)).ToList();
        if (!cookOnce || ordered.Count == 0) return ordered.Select(d => new BatchPlanDay(d, BatchRole.Cook, false)).ToList();
        var cooked = ordered[0].Date;
        return ordered.Select((d, i) => i == 0
            ? new BatchPlanDay(d, BatchRole.Cook, false)
            : new BatchPlanDay(d, BatchRole.Leftovers, LeftoversRules.PastFridge(cooked, d.Date))).ToList();
    }

    /// <summary>
    /// Null when the <paramref name="ordered"/> days can be cooked once on the first: every other day comes after it
    /// (leftovers never share the cooking day) and at most <see cref="LeftoversRules.MaxDays"/> on. Else why not.
    /// </summary>
    public static string? CookOnceProblem(IReadOnlyList<BatchDay> ordered)
    {
        if (ordered.Count < 2) return null;
        var cooked = ordered[0].Date;
        if (ordered.Skip(1).Any(d => d.Date == cooked))
        {
            return $"Cook once: the other days have to come after the day it's cooked ({cooked.ToString("dddd", Au)}). Pick other days or cook each time.";
        }

        var last = ordered[^1].Date;
        var days = last.DayNumber - cooked.DayNumber;
        return days > LeftoversRules.MaxDays
            ? $"Cook once covers up to {LeftoversRules.MaxDays} days after it's cooked: {last.ToString("dddd d", Au)} is {days} days on. Pick fewer days or cook each time."
            : null;
    }

    /// <summary>What a meal cooked once is cooked (and bought) for: every day's servings plus extra to freeze.</summary>
    public static int CookServings(IEnumerable<int> servingsPerDay, int extraToFreeze) => servingsPerDay.Sum() + extraToFreeze;

    /// <summary>
    /// Null when a freezer batch with <paramref name="portionsLeft"/> covers every day's <paramref name="needed"/>
    /// portions; else the refusal, saying how many days it would cover ("nights" when they are all dinners).
    /// </summary>
    public static string? FreezerShort(string name, int portionsLeft, IReadOnlyList<int> needed, bool allDinners)
    {
        if (portionsLeft <= 0) return $"There's no {name} left in the freezer.";
        if (needed.Sum() <= portionsLeft) return null;
        var covered = 0;
        var used = 0;
        foreach (var n in needed)
        {
            if (used + n > portionsLeft) break;
            used += n;
            covered++;
        }

        var portions = portionsLeft == 1 ? "1 portion" : $"{portionsLeft} portions";
        var enough = covered == 0 ? "not enough for one meal"
            : allDinners ? $"enough for {covered} {(covered == 1 ? "night" : "nights")}"
            : $"enough for {covered} {(covered == 1 ? "meal" : "meals")}";
        return $"Only {portions} of {name} left — {enough}.";
    }
}
