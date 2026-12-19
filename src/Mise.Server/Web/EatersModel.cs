using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>
/// The "Who's eating" panel for one meal (parents): a tile per person, ticked for who's eating it now (out people
/// disabled), and its servings when a parent typed them. Built by <see cref="Build"/> (pure); <see cref="LoadAsync"/> asks the API.
/// </summary>
/// <param name="Ticked">Who's ticked: the meal's <c>eating_ids</c>, or what the form posted.</param>
/// <param name="Default">Who an empty eater list stands for (everyone home not named on another planned meal in the slot).</param>
/// <param name="Servings">The servings box: typed servings, else empty (worked out from who's eating).</param>
public sealed record EatersModel(
    string WeekStart,
    MealEntry Entry,
    DateOnly Date,
    IReadOnlyList<Person> People,
    IReadOnlyList<Absence> Absences,
    IReadOnlyList<string> Ticked,
    IReadOnlyList<string> Default,
    int? Servings,
    string? Error)
{
    public string Title => $"Who's eating {Entry.RecipeTitle}?";

    /// <summary>"Friday 25 dinner".</summary>
    public string Subtitle => $"{MealText.DayAndDate(Date)} {HomeText.SlotWord(Entry.Slot)}";

    public string PostUrl => $"/plan/entries/{Uri.EscapeDataString(Entry.Id)}/eaters";

    public string PlanUrl => FromShopping ? $"/shopping/{WeekStart}" : $"/plan/{WeekStart}";

    /// <summary>Opened from the shopping list: the form swaps the list back in (or redirects there) and Cancel goes there.</summary>
    public bool FromShopping { get; init; }

    /// <summary>What the saved form replaces under htmx: the plan, or the shopping list.</summary>
    public string Target => FromShopping ? "#shopping-list" : "#plan";

    public bool IsOut(Person person) => HomeText.AbsenceOf(Absences, person.Id, Date, Entry.Slot) is not null;

    /// <summary>People named on the meal who are out: kept on it (as hidden fields) so saving doesn't drop them for good.</summary>
    public IReadOnlyList<string> KeptWhileOut => People.Where(p => Entry.EaterIds.Contains(p.Id) && IsOut(p)).Select(p => p.Id).ToList();

    /// <summary>What an empty Servings box works out to: the ticked people at home, their portions rounded up.</summary>
    public int BlankServings => HomeText.Serves(People.Where(p => Ticked.Contains(p.Id) && !IsOut(p)));

    /// <summary>The servings to send for <paramref name="posted"/>: 0 (work them out) when blank or just <see cref="BlankServings"/>.</summary>
    public int TypedServings(int? posted) => posted is { } n && n != BlankServings ? n : 0;

    public static EatersModel Build(string weekStart, MealEntry entry, IReadOnlyList<Person> people, IReadOnlyList<Absence> absences,
        IEnumerable<MealEntry> day, IReadOnlyList<string>? posted, int? servings, string? error)
    {
        var date = Weeks.TryParse(entry.Date, out var d) ? d : default;
        var defaults = Eaters.Defaults(people, absences, day, date, entry.Slot, except: entry.Id);
        return new EatersModel(weekStart, entry, date, people, absences, posted ?? entry.EatingIds.ToList(), defaults,
            servings ?? (entry.ServingsFixed ? entry.Servings : null), error);
    }

    /// <summary>Null when the meal isn't planned or up for a vote in <paramref name="weekText"/>'s week or the one before.</summary>
    public static async Task<EatersModel?> LoadAsync(MiseApiClient api, string id, string? weekText, DateOnly today, IReadOnlyList<string>? posted,
        int? servings, string? error, CancellationToken ct)
    {
        var weekStart = Weeks.StartOf(Weeks.TryParse(weekText, out var w) ? w : today);
        var cache = new WeekCache(api, today, ct);
        var entry = await cache.FindAsync(id, weekStart);
        if (entry is not { Status: MealEntryStatus.Planned or MealEntryStatus.Candidate } || !Weeks.TryParse(entry.Date, out var date)) return null;

        var people = api.ListPeopleAsync(ct);
        var absences = api.ListAbsencesAsync(entry.Date, entry.Date, ct);
        var day = (await cache.GetAsync(date)).Entries.Where(e => e.Date == entry.Date);
        return Build(Weeks.ToText(weekStart), entry, await people, await absences, day, posted, servings, error);
    }
}
