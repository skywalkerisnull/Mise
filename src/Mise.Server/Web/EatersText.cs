using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Web;

/// <summary>Who's eating copy for the plan: the day sheet's line and stacked meals (en-AU). Pure.</summary>
public static class EatersText
{
    /// <summary>
    /// "Everyone's eating" (all who are home), "Mum, Dad and Sam", "Nobody's home", "Nobody's eating", or "No one yet" for a
    /// meal with nobody named (<paramref name="noneNamed"/>) that another meal in its slot took everyone from.
    /// </summary>
    public static string Line(IReadOnlyList<Person> eating, IReadOnlyList<Person> home, bool noneNamed = false)
    {
        if (eating.Count == 0) return home.Count == 0 ? "Nobody's home" : noneNamed ? NoOneYet : "Nobody's eating";
        if (home.Count > 0 && home.All(h => eating.Any(e => e.Id == h.Id)) && eating.Count == home.Count) return "Everyone's eating";
        return HomeText.JoinAnd(eating.Select(p => p.Name));
    }

    /// <summary>
    /// A planned meal's title where several share its slot: with people in the household, each names who's eating it
    /// (<see cref="StackLine"/>); otherwise just the title.
    /// </summary>
    public static string Title(MealEntry entry, int mealsInSlot, IReadOnlyList<Person> people) =>
        mealsInSlot > 1 && people.Count > 0 ? StackLine(entry.RecipeTitle, Eaters.Of(entry, people)) : entry.RecipeTitle;

    /// <summary>A stacked meal nobody is eating yet: who's eating it still has to be set.</summary>
    public const string NoOneYet = "No one yet";

    /// <summary>One of several meals in a slot: "Pasta · Ella, Sam", "Curry · No one yet".</summary>
    public static string StackLine(string title, IReadOnlyList<Person> eating) =>
        $"{title} · {(eating.Count == 0 ? NoOneYet : string.Join(", ", eating.Select(p => p.Name)))}";
}

/// <summary>Who's eating a meal, and who it would default to. Mirrors the API's rule (empty eaters on the slot's first such
/// planned meal = everyone home not named on another planned meal in that slot; on later ones, nobody), so the add and eaters sheets can tick the defaults and send an empty list for them. Pure.</summary>
public static class Eaters
{
    /// <summary>The people eating <paramref name="entry"/> (its <c>eating_ids</c>), in the household's order.</summary>
    public static IReadOnlyList<Person> Of(MealEntry entry, IReadOnlyList<Person> people) =>
        people.Where(p => entry.EatingIds.Contains(p.Id)).ToList();

    /// <summary>
    /// The ids an empty eater list stands for on <paramref name="date"/>'s <paramref name="slot"/>: everyone home, minus anyone
    /// named on another planned meal there (<paramref name="except"/> is the meal being changed), in the household's order;
    /// none when an earlier planned meal there (or, for a new meal or an option, any planned meal) already has nobody named
    /// and so takes them. <paramref name="entries"/> are in the API's order, which is the slot's order.
    /// </summary>
    public static IReadOnlyList<string> Defaults(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, IEnumerable<MealEntry> entries,
        DateOnly date, MealSlot slot, string? except = null)
    {
        var day = Plans.Weeks.ToText(date);
        var inSlot = entries.Where(e => e.Date == day && e.Slot == slot).ToList();
        var self = inSlot.FirstOrDefault(e => e.Id == except);
        // A dish feeds whoever the meal it's served with does, and takes nobody from the others.
        if (self is { WithEntryId.Length: > 0 } && inSlot.FirstOrDefault(e => e.Id == self.WithEntryId) is { } main) return [.. main.EatingIds];
        inSlot.RemoveAll(e => e.WithEntryId.Length > 0);
        var ahead = self is { Status: MealEntryStatus.Planned } ? inSlot.TakeWhile(e => e.Id != except) : inSlot.Where(e => e.Id != except);
        if (ahead.Any(e => e.Status == MealEntryStatus.Planned && e.EaterIds.Count == 0)) return [];
        var named = inSlot
            .Where(e => e.Status == MealEntryStatus.Planned && e.Id != except)
            .SelectMany(e => e.EaterIds)
            .ToHashSet(StringComparer.Ordinal);
        return HomeText.Home(people, absences, date, slot).Select(p => p.Id).Where(id => !named.Contains(id)).ToList();
    }

    /// <summary>The eater ids to send: none when the ticked set is the default (comma-separated), so the meal keeps following who's home.</summary>
    public static IReadOnlyList<string> ToSend(IEnumerable<string> ticked, string? defaults)
    {
        var posted = ticked.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct(StringComparer.Ordinal).ToList();
        if (defaults is null) return posted;
        var standing = Split(defaults);
        return standing.SetEquals(posted) ? [] : posted;
    }

    /// <summary>Nothing ticked, though the default has people: the form must say who's eating.</summary>
    public static bool NoneTicked(IEnumerable<string>? ticked, string? defaults) =>
        !(ticked ?? []).Any(id => !string.IsNullOrWhiteSpace(id)) && defaults is not null && Split(defaults).Count > 0;

    public static string Join(IEnumerable<string> ids) => string.Join(',', ids);

    private static HashSet<string> Split(string ids) =>
        ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
}
