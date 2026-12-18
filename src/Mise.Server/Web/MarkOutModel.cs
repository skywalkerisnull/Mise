using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>
/// The mark-out sheet ("Who's out?") for one day: who is switched out, for which meals, and the note. Opened from a
/// day and meal (<see cref="Start"/>: who's out for it now), or re-rendered from what the form holds (<see cref="Posted"/>).
/// </summary>
/// <param name="Absences">That day's absences.</param>
public sealed record MarkOutModel(string WeekStart, DateOnly Date, MealSlot Slot, IReadOnlyList<Person> People, IReadOnlyList<Absence> Absences,
    bool IsParent)
{
    /// <summary>The people switched out.</summary>
    public IReadOnlySet<string> Out { get; init; } = new HashSet<string>();

    /// <summary>The meals ticked under "Out for".</summary>
    public IReadOnlyList<MealSlot> Slots { get; init; } = [];

    public string Note { get; init; } = "";

    public string? Error { get; init; }

    public string Subtitle => MealText.LongDate(Date);

    public string Action => $"/plan/{WeekStart}/out";

    public string FragmentUrl => $"/plan/{WeekStart}/_out";

    /// <summary>Parents change anyone; a child only themselves (the API refuses the rest).</summary>
    public bool CanChange(Person person) => IsParent || person.IsMe;

    /// <summary>The meal the summary describes: the opened one if ticked, else the first ticked.</summary>
    public MealSlot SummarySlot => Slots.Count == 0 || Slots.Contains(Slot) ? Slot : Slots.Order().First();

    public IReadOnlyList<Person> Home => People.Where(p => !Out.Contains(p.Id)).ToList();

    public string Summary => HomeText.ServesAlert(Date, SummarySlot, Home);

    public string Button => HomeText.MarkOutButton(People.Where(p => Out.Contains(p.Id)).Select(p => p.Name).ToList(), Slots);

    /// <summary>Opened on a day and meal: who's out for it now, that meal ticked, and their note (the first one given).</summary>
    public static MarkOutModel Start(string weekStart, DateOnly date, MealSlot slot, IReadOnlyList<Person> people, IReadOnlyList<Absence> absences,
        bool isParent)
    {
        var away = HomeText.Away(people, absences, date, slot);
        return new MarkOutModel(weekStart, date, slot, people, absences, isParent)
        {
            Out = away.Select(a => a.Person.Id).ToHashSet(),
            Slots = [slot],
            Note = away.Select(a => a.Absence.Note).FirstOrDefault(n => n.Length > 0) ?? "",
        };
    }

    /// <summary>
    /// What the form holds. People the caller can't change keep their stored state for the opened meal, as their
    /// disabled switches show it (a disabled checkbox isn't posted).
    /// </summary>
    public static MarkOutModel Posted(string weekStart, DateOnly date, MealSlot slot, IReadOnlyList<Person> people, IReadOnlyList<Absence> absences,
        bool isParent, IEnumerable<string> outIds, IEnumerable<int> slots, string? note, string? error)
    {
        var posted = outIds.ToHashSet();
        var model = new MarkOutModel(weekStart, date, slot, people, absences, isParent);
        var away = HomeText.Away(people, absences, date, slot).Select(a => a.Person.Id).ToHashSet();
        return model with
        {
            Out = people.Where(p => model.CanChange(p) ? posted.Contains(p.Id) : away.Contains(p.Id)).Select(p => p.Id).ToHashSet(),
            Slots = slots.Where(s => s is >= 1 and <= 3).Distinct().Order().Select(s => (MealSlot)s).ToList(),
            Note = (note ?? "").Trim(),
            Error = error,
        };
    }
}

/// <summary>Loads the mark-out sheet for the page, the fragment and a refused post.</summary>
public static class MarkOutPanels
{
    /// <summary>What a form held (switched out, meals ticked, note) and why it was refused.</summary>
    public sealed record Posted(IReadOnlyList<string> Out, IReadOnlyList<int> Slots, string? Note, string? Error);

    /// <summary>The meal named by a ?slot= (1–3), else dinner.</summary>
    public static MealSlot SlotOf(int? slot) => slot is >= 1 and <= 3 ? (MealSlot)slot.Value : MealSlot.Dinner;

    public static async Task<MarkOutModel> LoadAsync(MiseApiClient api, DateOnly date, int? slot, bool isParent, Posted? posted, CancellationToken ct)
    {
        var meal = SlotOf(slot);
        var weekStart = Weeks.ToText(Weeks.StartOf(date));
        var people = api.ListPeopleAsync(ct);
        var absences = api.ListAbsencesAsync(Weeks.ToText(date), Weeks.ToText(date), ct);
        return posted is null
            ? MarkOutModel.Start(weekStart, date, meal, await people, await absences, isParent)
            : MarkOutModel.Posted(weekStart, date, meal, await people, await absences, isParent, posted.Out, posted.Slots, posted.Note, posted.Error);
    }
}
