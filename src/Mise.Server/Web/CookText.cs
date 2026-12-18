using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;

namespace Mise.Server.Web;

/// <summary>Cook session copy (pure): the Cook tab's "Cooking now" card, and later cook mode (m-cook, m-cook-step).</summary>
public static class CookText
{
    /// <summary>"Join Dad", "Join Dad and Ella", "Join Dad, Ella and Sam"; "Join in" with nobody to name.</summary>
    public static string JoinLabel(IReadOnlyList<string> names) => names.Count == 0 ? "Join in" : $"Join {Names(names)}";

    /// <summary>"Dad", "Dad and Ella", "Dad, Ella and Sam".</summary>
    public static string Names(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => $"{string.Join(", ", names.Take(names.Count - 1))} and {names[^1]}",
    };

    /// <summary>"Live · 2 cooking".</summary>
    public static string Live(int cooks) => $"Live · {cooks} cooking";

    /// <summary>"Started by Dad · serves 5 + 4 to freeze", or "Started by Dad · serves 5" with nothing to freeze.</summary>
    public static string Started(string startedBy, int servings, int extra) =>
        $"Started by {startedBy} · serves {servings}{(extra > 0 ? $" + {extra} to freeze" : "")}";

    /// <summary>The step the session is on: the first not done, else the last (0 for a recipe with no steps).</summary>
    public static int CurrentStep(CookSession session)
    {
        var steps = session.Plan?.Steps;
        if (steps is null || steps.Count == 0) return 0;
        return steps.OrderBy(s => s.Number).FirstOrDefault(s => s.DoneByPersonId.Length == 0)?.Number ?? steps.Max(s => s.Number);
    }

    /// <summary>"Step 4 of 9"; "No steps" for a recipe without a method.</summary>
    public static string StepOf(CookSession session)
    {
        var count = session.Plan?.Steps.Count ?? 0;
        return count == 0 ? "No steps" : $"Step {CurrentStep(session)} of {count}";
    }

    /// <summary>The session's cooks as people, in the order they joined (anyone no longer in the household is left out).</summary>
    public static IReadOnlyList<Person> Cooks(CookSession session, IReadOnlyList<Person> people) =>
        session.Cooks.Select(c => people.FirstOrDefault(p => p.Id == c.PersonId)).OfType<Person>().ToList();

    /// <summary>The name of whoever started it, or "Someone".</summary>
    public static string StarterName(CookSession session, IReadOnlyList<Person> people) =>
        people.FirstOrDefault(p => p.Id == session.StartedByPersonId)?.Name ?? "Someone";
}
