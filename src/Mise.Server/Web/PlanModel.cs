using System.Globalization;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Plans;
using Mise.Server.Recipes;

namespace Mise.Server.Web;

/// <summary>One day of the plan: its entries (planned, options and skipped), ordered by slot, status and when they were added.</summary>
public sealed record DayPlan(DateOnly Date, IReadOnlyList<MealEntry> Entries)
{
    public string Id => "d-" + DateText;

    public string DateText => Weeks.ToText(Date);

    public IReadOnlyList<MealEntry> Planned(MealSlot slot) => In(slot, MealEntryStatus.Planned);

    /// <summary>The options up for a vote.</summary>
    public IReadOnlyList<MealEntry> Options(MealSlot slot) => In(slot, MealEntryStatus.Candidate);

    public IReadOnlyList<MealEntry> Skipped(MealSlot slot) => In(slot, MealEntryStatus.Skipped);

    private List<MealEntry> In(MealSlot slot, MealEntryStatus status) =>
        Entries.Where(e => e.Slot == slot && e.Status == status && !IsDish(e)).ToList();

    /// <summary>The dishes served with a planned meal, by course.</summary>
    public IReadOnlyList<MealEntry> Dishes(MealEntry meal) => DishText.Order(Entries.Where(e => e.WithEntryId == meal.Id && e.Status == MealEntryStatus.Planned)).ToList();

    /// <summary>Part of another meal of the day, so not shown as a meal itself.</summary>
    private bool IsDish(MealEntry entry) => entry.WithEntryId.Length > 0 && Entries.Any(e => e.Id == entry.WithEntryId);
}

/// <summary>Everything the plan page renders for one week. Built by <see cref="PlanView.Build"/>; pure.</summary>
public sealed record PlanModel(
    string WeekStart,
    DateOnly Today,
    bool IsParent,
    IReadOnlyList<DayPlan> Days,
    DayPlan? Tonight,
    MealEntry? AskAbout,
    IReadOnlyList<FreezerBatch> UseSoonFreezer,
    DateTimeOffset? ShoppedTime,
    string? Error)
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>The signed-in person's name, as votes carry it ("Mum", their person's name): marks their own vote.</summary>
    public string? MyName { get; init; }

    /// <summary>The desktop shelf ("Add to the week"): parents only, else null.</summary>
    public ShelfModel? Shelf { get; init; }

    /// <summary>Unticked items on this week's shopping list, for the board's "Shopping list" button (null when unknown).</summary>
    public int? ToBuy { get; init; }

    /// <summary>Everyone in the household, in its order (parents first). Empty until people are added.</summary>
    public IReadOnlyList<Person> People { get; init; } = [];

    /// <summary>Who's out for which meals this week.</summary>
    public IReadOnlyList<Absence> Absences { get; init; } = [];

    /// <summary>Someone in the household is out for a meal this week, so the week shows its days even with nothing planned.</summary>
    public bool AnyoneOut => Absences.Any(a => People.Any(p => p.Id == a.PersonId));

    /// <summary>The signed-in person's own person, when they have one.</summary>
    public string? MyPersonId => People.FirstOrDefault(p => p.IsMe)?.Id;

    /// <summary>Whether the caller may mark <paramref name="person"/> in or out: parents anyone, children themselves (the API re-checks).</summary>
    public bool CanMarkOut(Person person) => IsParent || person.IsMe;

    /// <summary>The mark-out sheet for a day and meal.</summary>
    public string OutUrl(DateOnly date, MealSlot slot) => PlanLinks.Out(WeekOf(date), date, slot);

    public string OutFragmentUrl(DateOnly date, MealSlot slot) => PlanLinks.OutFragment(WeekOf(date), date, slot);

    /// <summary>The Saturday of the week in the address. <see cref="Days"/> may hold the weeks either side too (<see cref="Range"/>).</summary>
    public DateOnly Start => Weeks.TryParse(WeekStart, out var start) ? start : Days[0].Date;

    /// <summary>How the days round today are shown; null shows the whole week, and so does a week without today.</summary>
    public PlanRange? Range { get; init; }

    /// <summary>The whole week was asked for, with the days <see cref="PlanRange.Week"/> leaves off ("Earlier this week").</summary>
    public bool Earlier { get; init; }

    /// <summary>The days on the page: at most <see cref="PlanRanges.PastDays"/> before today, unless <see cref="Earlier"/>.</summary>
    public IReadOnlyList<DayPlan> ShownDays
    {
        get
        {
            var (from, to) = Range is { } range && ContainsToday && !(Earlier && range == PlanRange.Week)
                ? PlanRanges.Window(range, Today) : (Start, Start.AddDays(6));
            return [.. Days.Where(d => d.Date >= from && d.Date <= to)];
        }
    }

    /// <summary>Days of this week too far back to show.</summary>
    public bool HidesEarlier => ContainsToday && Range == PlanRange.Week && ShownDays[0].Date > Start;

    public IReadOnlyList<DayPlan> PastDays => ContainsToday ? [.. ShownDays.Where(d => d.Date < Today)] : [];

    /// <summary>A day before today, on the page that holds today.</summary>
    public bool IsPast(DateOnly date) => ContainsToday && date < Today;

    /// <summary>The week a day is in, as its links carry it: a rolling week crosses into the next.</summary>
    public static string WeekOf(DateOnly date) => Weeks.ToText(Weeks.StartOf(date));

    public bool ContainsToday => Today >= Start && Today <= Start.AddDays(6);

    /// <summary>The days shown after today when this week holds today, else all seven.</summary>
    public IReadOnlyList<DayPlan> RestOfWeek => ContainsToday ? [.. ShownDays.Where(d => d.Date > Today)] : ShownDays;

    /// <summary>"19 – 25 December", or "26 December – 1 January" across two months: the week, or the days a rolling range shows.</summary>
    public string WeekTitle => Rolls ? Title(ShownDays) : Title(Start, Start.AddDays(6));

    /// <summary>The days move along with today rather than being one week.</summary>
    public bool Rolls => ContainsToday && Range is PlanRange.Rolling or PlanRange.Fortnight;

    public static string Title(IReadOnlyList<DayPlan> days) => Title(days[0].Date, days[^1].Date);

    private static string Title(DateOnly start, DateOnly end) =>
        $"{(start.Month == end.Month ? start.Day.ToString(Au) : start.ToString("d MMMM", Au))} – {end.ToString("d MMMM", Au)}";

    public string? WeekLabel => (Start.DayNumber - Weeks.StartOf(Today).DayNumber) switch
    {
        0 => "This week",
        7 => "Next week",
        -7 => "Last week",
        _ => null,
    };

    /// <summary>Nothing planned or up for a vote all week (skipped meals don't count).</summary>
    public bool IsEmpty => Days.All(d => d.Entries.All(e => e.Status == MealEntryStatus.Skipped));

    public string ThisWeekUrl => $"/plan/{Weeks.ToText(Weeks.StartOf(Today))}";

    public string WeekUrl(int weeks) => $"/plan/{Weeks.ToText(Start.AddDays(7 * weeks))}";

    public string DayUrl(DateOnly date) => $"/plan/{WeekOf(date)}/day/{Weeks.ToText(date)}";

    public string DayFragmentUrl(DateOnly date) => $"/plan/{WeekOf(date)}/_day/{Weeks.ToText(date)}";

    /// <summary>The add sheet for another dish of a planned meal.</summary>
    public string AddDishUrl(MealEntry meal, bool fragment = false) =>
        $"/plan/{(Weeks.TryParse(meal.Date, out var on) ? WeekOf(on) : WeekStart)}/{(fragment ? "_add" : "add")}?date={meal.Date}&slot={(int)meal.Slot}&with={Uri.EscapeDataString(meal.Id)}";

    public string AddUrl(DateOnly date, MealSlot slot = MealSlot.Dinner) => PlanLinks.Add(WeekOf(date), date, slot);

    public string AddFragmentUrl(DateOnly date, MealSlot slot = MealSlot.Dinner) => PlanLinks.AddFragment(WeekOf(date), date, slot);

    public string ShoppingUrl => $"/shopping/{WeekStart}";

    public bool IsThisWeek => WeekLabel == "This week";

    /// <summary>An entry anywhere in the weeks loaded (to name the leftovers a meal feeds).</summary>
    public MealEntry? Find(string id) => Days.SelectMany(d => d.Entries).FirstOrDefault(e => e.Id == id);
}

/// <summary>Links into the plan's panels.</summary>
public static class PlanLinks
{
    public static string Add(string weekStart, DateOnly date, MealSlot slot) => $"/plan/{weekStart}/add?date={Weeks.ToText(date)}&slot={(int)slot}";

    public static string AddFragment(string weekStart, DateOnly date, MealSlot slot) => $"/plan/{weekStart}/_add?date={Weeks.ToText(date)}&slot={(int)slot}";

    /// <summary>The add panel for a shelf item, with no day chosen yet (leftovers start on today, within their fridge window).</summary>
    public static string AddPick(string path, ShelfItem item, DateOnly today)
    {
        var url = $"{path}?kind={item.KindName}&pick={Uri.EscapeDataString(item.Pick)}";
        return item.Kind == Components.Ui.KindTone.Leftovers ? url + $"&date={Weeks.ToText(today)}&slot={(int)MealSlot.Dinner}" : url;
    }

    public static string Out(string weekStart, DateOnly date, MealSlot slot) => $"/plan/{weekStart}/out?date={Weeks.ToText(date)}&slot={(int)slot}";

    public static string OutFragment(string weekStart, DateOnly date, MealSlot slot) => $"/plan/{weekStart}/_out?date={Weeks.ToText(date)}&slot={(int)slot}";

    public static string DidntHappen(string weekStart, string entryId) => $"/plan/entries/{Uri.EscapeDataString(entryId)}/didnt-happen?week={weekStart}";

    public static string DidntHappenFragment(string weekStart, string entryId) => $"/plan/entries/_didnt-happen?id={Uri.EscapeDataString(entryId)}&week={weekStart}";

    /// <param name="fromShopping">Opened from the shopping list: saving or cancelling goes back there.</param>
    public static string Eaters(string weekStart, string entryId, bool fromShopping = false) =>
        $"/plan/entries/{Uri.EscapeDataString(entryId)}/eaters?week={weekStart}{(fromShopping ? "&from=shopping" : "")}";

    public static string EatersFragment(string weekStart, string entryId, bool fromShopping = false) =>
        $"/plan/entries/_eaters?id={Uri.EscapeDataString(entryId)}&week={weekStart}{(fromShopping ? "&from=shopping" : "")}";

    public static string MoveTo(string weekStart, string entryId) => $"/plan/entries/{Uri.EscapeDataString(entryId)}/move-to?week={weekStart}";

    public static string MoveToFragment(string weekStart, string entryId) => $"/plan/entries/_move-to?id={Uri.EscapeDataString(entryId)}&week={weekStart}";

    /// <summary>"Mum, Sam (your vote)": who voted for an option, marking the caller's own vote.</summary>
    public static string Voters(MealEntry option, string? myName)
    {
        var marked = false;
        return string.Join(", ", option.VoterNames.Select(name =>
        {
            if (marked || !option.VotedByMe || !string.Equals(name, myName, StringComparison.OrdinalIgnoreCase)) return name;
            marked = true;
            return name + " (your vote)";
        }));
    }

    /// <summary>"No votes yet", "1 vote so far", "3 votes so far".</summary>
    public static string VotesSoFar(IEnumerable<MealEntry> options) => options.Sum(o => o.VoterNames.Count) switch
    {
        0 => "No votes yet",
        1 => "1 vote so far",
        var n => $"{n} votes so far",
    };
}

/// <summary>A planned roast's "Meat weight" on the day sheet: its recipe's roast guide, for the donenesses (null: a per-kg step only).</summary>
public sealed record MealRoastChoice(RoastProfile? Profile);

/// <summary>The day sheet: one day's meals by slot, with what the page needs to describe them.</summary>
/// <param name="RoastGuides">Entry id → the name of its recipe's roast guide.</param>
public sealed record DayPanelModel(string WeekStart, DayPlan Day, bool IsParent, string? MyName, PlanModel Plan, IReadOnlyDictionary<string, string> RoastGuides)
{
    /// <summary>"Sunday": the date goes under it with the count, so "20 December" never breaks over two lines on a phone.</summary>
    public string Title => MealText.DayName(Day.Date);

    /// <summary>A refusal from the last change made in the sheet (a who's home toggle).</summary>
    public string? Error { get; init; }

    /// <summary>Entry id → its recipe's roast guide (null: a per-kg step only), for each recipe meal whose recipe asks for a weight:
    /// the sheet offers "Meat weight".</summary>
    public IReadOnlyDictionary<string, MealRoastChoice> Roasts { get; init; } = new Dictionary<string, MealRoastChoice>();

    /// <summary>Entry id → its recipe's lines, for each recipe meal with pick groups ("pick from these").</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Ingredient>> PickLines { get; init; } = new Dictionary<string, IReadOnlyList<Ingredient>>();

    /// <summary>"20 December · 2 meals planned", or "20 December · nothing planned yet".</summary>
    public string Subtitle
    {
        get
        {
            var n = PlanView.Slots.Sum(s => Day.Planned(s.Slot).Count);
            var month = Day.Date.ToString("d MMMM", CultureInfo.GetCultureInfo("en-AU"));
            return n == 0 ? $"{month} · nothing planned yet" : $"{month} · {(n == 1 ? "1 meal" : $"{n} meals")} planned";
        }
    }

    public static DayPanelModel From(PlanModel plan, DateOnly date, IReadOnlyDictionary<string, string> roastGuides) =>
        new(plan.WeekStart, plan.Days.Single(d => d.Date == date), plan.IsParent, plan.MyName, plan, roastGuides);

    /// <summary>Looks up the roast guide of each planned recipe on the day (a day holds a handful at most).</summary>
    public static async Task<DayPanelModel> LoadAsync(MiseApiClient api, PlanModel plan, DateOnly date, CancellationToken ct)
    {
        var guides = new Dictionary<string, string>();
        var picks = new Dictionary<string, IReadOnlyList<Ingredient>>();
        var roasts = new Dictionary<string, MealRoastChoice>();
        foreach (var entry in plan.Days.Single(d => d.Date == date).Entries.Where(e => e.Status == MealEntryStatus.Planned && e.RecipeId.Length > 0))
        {
            var recipe = await api.GetRecipeAsync(entry.RecipeId, ct);
            if (recipe is not null && entry.Kind == MealKind.Recipe && IngredientPicking.HasGroups(recipe.Ingredients)) picks[entry.Id] = [.. recipe.Ingredients];
            var weighed = recipe is not null && entry.Kind == MealKind.Recipe && StartCookingModel.NeedsWeight(recipe);
            if (recipe is null || recipe.RoastProfileId.Length == 0)
            {
                if (weighed) roasts[entry.Id] = new MealRoastChoice(null);
                continue;
            }

            var profile = await api.GetRoastProfileAsync(recipe.RoastProfileId, ct);
            if (profile is not null) guides[entry.Id] = profile.Name;
            if (weighed) roasts[entry.Id] = new MealRoastChoice(profile);
        }

        return From(plan, date, guides) with { PickLines = picks, Roasts = roasts };
    }
}

/// <summary>Loads a week's <see cref="PlanModel"/> from the API: every call that doesn't need another's answer at once, so the
/// page waits for the slowest rather than for them all in turn.</summary>
public static class PlanLoader
{
    public static async Task<PlanModel> LoadAsync(MiseApiClient api, string? weekText, DateOnly today, bool isParent, string? error,
        CancellationToken ct, string? myName = null, string? shelfQuery = null, PlanRange? range = null, bool earlier = false)
    {
        var start = Weeks.StartOf(Weeks.TryParse(weekText, out var w) ? w : today);
        var loading = new Dictionary<DateOnly, Task<Week>>();
        Task<Week> WeekAsync(DateOnly s) => loading.TryGetValue(s, out var task) ? task : loading[s] = api.GetWeekAsync(Weeks.ToText(s), ct);
        var week = WeekAsync(start);
        // A rolling range reaches into the weeks either side of this one.
        var starts = range is { } r && start == Weeks.StartOf(today) ? PlanRanges.WeeksOf(r, today).Append(start).Distinct().Order().ToList() : [start];
        var weeks = starts.Select(WeekAsync).ToList();
        // Saturday morning asks about Friday, which is last week.
        var previous = isParent && today == start ? WeekAsync(start.AddDays(-7)) : null;
        var freezer = isParent ? api.ListFreezerBatchesAsync(false, ct) : null;
        var people = api.ListPeopleAsync(ct);
        var absences = api.ListAbsencesAsync(Weeks.ToText(starts[0]), Weeks.ToText(starts[^1].AddDays(6)), ct);
        var toBuy = ToBuyAsync(api, Weeks.ToText(start), ct);
        var shelf = freezer is null ? null : ShelfAsync(api, today, shelfQuery, freezer, WeekAsync, ct);

        var model = PlanView.Build(await week, previous is null ? null : await previous, today, isParent,
            freezer is null ? [] : await freezer, error) with { People = await people, Absences = await absences };
        model = model with { Range = range, Earlier = earlier, Days = [.. (await Task.WhenAll(weeks)).SelectMany(PlanView.DaysOf)] };
        // Votes carry the voter's person's name, so "(your vote)" matches on the caller's person when they have one.
        model = model with { MyName = model.People.FirstOrDefault(p => p.IsMe)?.Name ?? myName };

        model = model with { ToBuy = await toBuy };
        return shelf is null ? model : model with { Shelf = await shelf };
    }

    /// <summary>The shelf: the stale batches and recent meals to use soon, garden recipes and places, or the search results.</summary>
    public static Task<ShelfModel> LoadShelfAsync(MiseApiClient api, DateOnly today, string? query, IReadOnlyList<FreezerBatch> freezer,
        CancellationToken ct) =>
        ShelfAsync(api, today, query, Task.FromResult(freezer), d => api.GetWeekAsync(Weeks.ToText(d), ct), ct);

    private static async Task<ShelfModel> ShelfAsync(MiseApiClient api, DateOnly today, string? query, Task<IReadOnlyList<FreezerBatch>> freezer,
        Func<DateOnly, Task<Week>> weekOf, CancellationToken ct)
    {
        var q = string.IsNullOrWhiteSpace(query) ? null : query.Trim();
        var places = api.ListTakeawayPlacesAsync(ct);
        if (q is not null)
        {
            var recipes = api.ListRecipesAsync(q, ct);
            return Shelf.Build(q, today, await freezer, [], [], [], await places, (await recipes).Recipes);
        }

        // Meals from the last three days, which may sit in last week.
        var weeks = new[] { Weeks.StartOf(today.AddDays(-LeftoversRules.FridgeDays)), Weeks.StartOf(today.AddDays(-1)) }.Distinct().Select(weekOf).ToList();
        var pantry = await api.ListPantryItemsAsync(ct);
        var garden = Shelf.GardenNames(pantry);
        IReadOnlyList<RecipeMatch> matches = garden.Count == 0 ? [] : await api.MatchRecipesAsync(garden.Take(20), ct);
        var recent = (await Task.WhenAll(weeks)).SelectMany(w => w.Entries).ToList();
        return Shelf.Build(null, today, await freezer, recent, pantry, matches, await places, []);
    }

    /// <summary>A nicety for the board's button: any failure hides the count rather than failing the plan.</summary>
    private static async Task<int?> ToBuyAsync(MiseApiClient api, string weekStart, CancellationToken ct)
    {
        try
        {
            return (await api.GetShoppingListAsync(weekStart, ct)).Items.Count(i => !i.Checked);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
    }
}
