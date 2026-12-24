using System.Globalization;
using System.Security.Claims;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Auth;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Ui;

namespace Mise.Server.Web;

public sealed record RecipeOption(string Id, string Title, int Servings);

/// <summary>What a parent can put on the plan: what's in the freezer, and the recipes.</summary>
public sealed record PlanChoices(IReadOnlyList<FreezerBatch> Freezer, IReadOnlyList<RecipeOption> Recipes)
{
    public static readonly PlanChoices None = new([], []);
}

public static class PlanView
{
    public static readonly (MealSlot Slot, string Name)[] Slots =
        [(MealSlot.Breakfast, "Breakfast"), (MealSlot.Lunch, "Lunch"), (MealSlot.Snacks, "Snacks"), (MealSlot.Dinner, "Dinner"), (MealSlot.Supper, "Supper")];

    /// <summary>Breakfast, lunch and dinner: always on the plan, and what people are marked out for.</summary>
    public static readonly (MealSlot Slot, string Name)[] MainSlots = [.. Slots.Where(s => !IsExtra(s.Slot))];

    /// <summary>Snacks and supper: on the plan only once something is in them.</summary>
    public static bool IsExtra(MealSlot slot) => slot is MealSlot.Snacks or MealSlot.Supper;

    /// <summary>The meals a day or week shows: the main three, and snacks or supper when any of <paramref name="days"/> has some.</summary>
    public static IEnumerable<(MealSlot Slot, string Name)> Shown(params IEnumerable<DayPlan> days) =>
        Slots.Where(s => !IsExtra(s.Slot) || days.Any(d => d.Entries.Any(e => e.Slot == s.Slot)));

    public static string SlotName(MealSlot slot) => Slots.First(s => s.Slot == slot).Name;

    public static bool IsParent(ClaimsPrincipal user) => user.HasClaim(MiseRoles.ClaimType, MiseRoles.Parent);

    public static async Task<PlanChoices> ChoicesAsync(MiseApiClient api, bool isParent, CancellationToken ct)
    {
        if (!isParent) return PlanChoices.None;
        var recipes = api.ListRecipesAsync(null, ct);
        var freezer = api.ListFreezerBatchesAsync(false, ct);
        return new PlanChoices(
            await freezer,
            (await recipes).Recipes.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).Select(r => new RecipeOption(r.Id, r.Title, r.Servings)).ToList());
    }

    /// <summary>
    /// The week as the plan page shows it. Tonight is today's day when the week holds it. AskAbout (parents, this
    /// week only) is last night's first planned dinner not yet marked as had; on a Saturday it comes from
    /// <paramref name="previousWeek"/>. UseSoonFreezer lists the stale freezer batches.
    /// </summary>
    public static PlanModel Build(Week week, Week? previousWeek, DateOnly today, bool isParent, IReadOnlyList<FreezerBatch> freezer, string? error)
    {
        var start = Weeks.TryParse(week.WeekStart, out var s) ? Weeks.StartOf(s) : Weeks.StartOf(today);
        var days = Days(week, start);
        var tonight = days.FirstOrDefault(d => d.Date == today);

        MealEntry? askAbout = null;
        if (isParent && tonight is not null)
        {
            var lastNight = Weeks.ToText(today.AddDays(-1));
            var entries = today == start ? previousWeek?.Entries ?? [] : (IEnumerable<MealEntry>)week.Entries;
            askAbout = Order(entries.Where(e => e.Date == lastNight && e.Slot == MealSlot.Dinner && e.Status == MealEntryStatus.Planned && e.WithEntryId.Length == 0))
                .FirstOrDefault(e => !e.Cooked);
        }

        return new PlanModel(Weeks.ToText(start), today, isParent, days, tonight, askAbout,
            freezer.Where(b => b.Stale).ToList(), week.ShoppedTime?.ToDateTimeOffset(), error);
    }

    /// <summary>A week's seven days, as <see cref="Build"/> makes them.</summary>
    public static IReadOnlyList<DayPlan> DaysOf(Week week) => Weeks.TryParse(week.WeekStart, out var start) ? Days(week, Weeks.StartOf(start)) : [];

    private static List<DayPlan> Days(Week week, DateOnly start) =>
        Weeks.Days(start).Select(d => new DayPlan(d, Order(week.Entries.Where(e => e.Date == Weeks.ToText(d))))).ToList();

    /// <summary>By slot, status and the slot's order (when each was put there, then added), which says whose meal comes first.</summary>
    private static List<MealEntry> Order(IEnumerable<MealEntry> entries) =>
        entries.OrderBy(e => MealSlots.Order(e.Slot)).ThenBy(e => e.Status)
            .ThenBy(e => e.PlaceTime?.ToDateTimeOffset() ?? DateTimeOffset.MinValue)
            .ThenBy(e => e.CreateTime?.ToDateTimeOffset() ?? DateTimeOffset.MinValue).ToList();

    public static string FormatAmounts(ShoppingItem item)
    {
        var parts = item.Amounts.Select(a => (QuantityFormatter(a.Quantity) + (a.Unit.Length > 0 ? " " + a.Unit : "")).Trim()).ToList();
        if (item.HasUnquantified) parts.Add(parts.Count == 0 ? "some" : "a little extra");
        return string.Join(" + ", parts);
    }

    public static string Portions(int n) => n == 1 ? "1 portion" : $"{n} portions";

    /// <summary>
    /// How a batch's portions are packed: "3 containers of 2", "1 container of 2 + 1 portion" when one has been started,
    /// or null when containers weren't recorded or less than a full one is left.
    /// </summary>
    public static string? Containers(FreezerBatch batch)
    {
        var each = batch.PortionsPerContainer;
        if (each <= 0 || batch.Portions < each) return null;
        var (full, loose) = (batch.Portions / each, batch.Portions % each);
        return $"{full} {(full == 1 ? "container" : "containers")} of {each}" + (loose > 0 ? $" + {Portions(loose)}" : "");
    }

    /// <summary>"6 portions (3 containers of 2)", or just "6 portions".</summary>
    public static string Stock(FreezerBatch batch) =>
        Portions(batch.Portions) + (Containers(batch) is { } packed ? $" ({packed})" : "");

    /// <summary>
    /// The total portions of <paramref name="containers"/> holding <paramref name="each"/>. Anything below 1 is 0 and a huge
    /// total is 101, both of which the API refuses.
    /// </summary>
    public static int TotalPortions(int containers, int each) =>
        containers < 1 || each < 1 ? 0 : (int)Math.Min(101L, (long)containers * each);

    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>A Saturday–Friday week as one line: "Sat 19 – Fri 25 December" (both months named when it spans two).</summary>
    public static string WeekRange(DateOnly weekStart)
    {
        var end = weekStart.AddDays(6);
        var first = weekStart.Month == end.Month ? weekStart.ToString("ddd d", Au) : weekStart.ToString("ddd d MMMM", Au);
        return $"{first} – {end.ToString("ddd d MMMM", Au)}";
    }

    /// <summary>How long a batch has been frozen, in whole months: "4 months old".</summary>
    public static string Age(DateOnly frozenOn, DateOnly today)
    {
        var months = (today.Year - frozenOn.Year) * 12 + today.Month - frozenOn.Month;
        if (today.Day < frozenOn.Day) months--;
        months = Math.Max(months, 0);
        return months == 1 ? "1 month old" : $"{months} months old";
    }

    /// <summary>"Frozen 3 October", with the year only when it isn't this year.</summary>
    public static string Frozen(string frozenOn, DateOnly today) =>
        "Frozen " + (Weeks.TryParse(frozenOn, out var d)
            ? d.ToString(d.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Au)
            : frozenOn);

    private static string QuantityFormatter(double q) => Recipes.QuantityFormatter.Format(q);
}

/// <summary>One row the add panel offers: <c>Pick</c> is what the form posts (<c>r:</c>, <c>f:</c>, <c>l:</c> or <c>t:</c> + id).</summary>
/// <param name="Note">A takeaway place's usual order, pre-filled into the entry's note.</param>
/// <param name="Warn">A warning chip, e.g. "4 months old" for a stale freezer batch.</param>
/// <param name="Day">For leftovers: the day the source is cooked ("Tuesday").</param>
/// <param name="Servings">For recipes: what the recipe serves, when the servings are left empty.</param>
/// <param name="Batchable">For recipes: good for batch cooking, so several days default to cooking once.</param>
/// <param name="Course">For recipes: the part of a meal it usually is.</param>
/// <param name="Portions">For freezer batches: the portions left.</param>
public sealed record AddChoice(string Pick, string Title, string Sub, string? Note = null, string? Warn = null, string? Day = null, int? Servings = null,
    bool Batchable = false, int? Portions = null, Course Course = Course.Unspecified)
{
    /// <summary>A saved meal (<c>s:{id}</c>): several dishes planned in one go.</summary>
    public bool IsSaved => Pick.StartsWith(AddMealChoices.SavedPrefix, StringComparison.Ordinal);

    /// <summary>The recipes the row cooks, to ask about allergies: its own, or every dish of a saved meal.</summary>
    public IReadOnlyList<string> RecipeIds { get; init; } = Pick.StartsWith("r:", StringComparison.Ordinal) ? [Pick[2..]] : [];

    /// <summary>The kind of meal the row is, from its pick's prefix.</summary>
    public MealKind Kind => Pick.Length > 0 ? Pick[0] switch
    {
        'f' => MealKind.Freezer,
        'l' => MealKind.Leftovers,
        't' => MealKind.Takeaway,
        'n' => MealKind.Note,
        _ => MealKind.Recipe,
    } : MealKind.Recipe;
}

/// <summary>What the add-meal panel offers for each kind, and how its form maps onto a <see cref="MealEntry"/>. Pure.</summary>
public static class AddMealChoices
{
    /// <summary>The kinds in picker order, with the picker's word for each ("Cook" for a recipe).</summary>
    public static readonly (MealKind Kind, string Label)[] Kinds =
        [(MealKind.Recipe, "Cook"), (MealKind.Freezer, "Freezer"), (MealKind.Leftovers, "Leftovers"), (MealKind.Takeaway, "Takeaway"), (MealKind.Note, "Quick")];

    /// <summary>The one row of a meal that needs no recipe: the panel's text box says what it is.</summary>
    public const string NotePick = "n:note";

    /// <summary>The kind named in the query (recipe, freezer, leftovers, takeaway), else the pick's, else a recipe.</summary>
    public static MealKind Kind(string? kind, string? pick)
    {
        switch (kind?.Trim().ToLowerInvariant())
        {
            case "recipe": return MealKind.Recipe;
            case "freezer": return MealKind.Freezer;
            case "leftovers": return MealKind.Leftovers;
            case "takeaway": return MealKind.Takeaway;
            case "note": return MealKind.Note;
        }

        var probe = new MealEntry();
        return Apply(pick, probe) ? probe.Kind : MealKind.Recipe;
    }

    public static string KindName(MealKind kind) => kind switch
    {
        MealKind.Freezer => "freezer",
        MealKind.Leftovers => "leftovers",
        MealKind.Takeaway => "takeaway",
        MealKind.Note => "note",
        _ => "recipe",
    };

    /// <summary>Whether the panel lets several rows of <paramref name="kind"/> be ticked at once (recipes and freezer meals; a
    /// leftovers source and a takeaway place are one choice).</summary>
    public static bool AllowsSeveral(MealKind kind) => kind is MealKind.Recipe or MealKind.Freezer;

    /// <summary>
    /// The entries one post of the add panel makes: one per distinct pick that names something, in the form's order, each a copy of
    /// <paramref name="template"/>. Only the first keeps the form's who's eating, servings, extra to freeze and note; the rest
    /// join the slot with nobody named, so the first of them with nobody named takes whoever's left (see <see cref="Eaters.Defaults"/>)
    /// and the others show "No one yet" until someone says who's eating them.
    /// </summary>
    public static IReadOnlyList<MealEntry> Entries(IEnumerable<string?> picks, MealEntry template)
    {
        var entries = new List<MealEntry>();
        foreach (var pick in picks.Select(p => p?.Trim()).Distinct(StringComparer.Ordinal))
        {
            var entry = template.Clone();
            entry.Kind = MealKind.Unspecified;
            if (!Apply(pick, entry)) continue;
            if (entries.Count > 0)
            {
                entry.EaterIds.Clear();
                entry.Servings = 0;
                entry.ExtraToFreeze = 0;
                entry.Note = "";
            }
            entries.Add(entry);
        }
        return entries;
    }

    /// <summary>The pick naming <paramref name="entry"/>'s meal (the reverse of <see cref="Apply"/>).</summary>
    public static string PickOf(MealEntry entry) => entry.Kind switch
    {
        MealKind.Freezer => "f:" + entry.FreezerBatchId,
        MealKind.Leftovers => "l:" + entry.LeftoversOfEntryId,
        MealKind.Takeaway => "t:" + entry.TakeawayPlaceId,
        MealKind.Note => NotePick,
        _ => "r:" + entry.RecipeId,
    };

    /// <summary>Sets the entry's kind and id from a pick such as <c>t:{placeId}</c>. False when it names nothing.</summary>
    public static bool Apply(string? pick, MealEntry entry)
    {
        if (pick is null || pick.Length < 3 || pick[1] != ':') return false;
        var id = pick[2..].Trim();
        if (id.Length == 0) return false;
        switch (pick[0])
        {
            case 'r': entry.Kind = MealKind.Recipe; entry.RecipeId = id; return true;
            case 'f': entry.Kind = MealKind.Freezer; entry.FreezerBatchId = id; return true;
            case 'l': entry.Kind = MealKind.Leftovers; entry.LeftoversOfEntryId = id; return true;
            case 't': entry.Kind = MealKind.Takeaway; entry.TakeawayPlaceId = id; return true;
            case 'n': entry.Kind = MealKind.Note; return true;
            default: return false;
        }
    }

    /// <summary>
    /// Several picks as one meal, the one the rest are served with first: the first recipe that's usually a main, else the first
    /// with no usual course (a freezer meal, or a recipe nobody has said for), else the first.
    /// </summary>
    public static IReadOnlyList<string?> MainFirst(IReadOnlyList<string?> picks, IReadOnlyDictionary<string, Course> courses)
    {
        Course Of(string? pick) => courses.GetValueOrDefault(pick?.Trim() ?? "");
        var main = picks.FirstOrDefault(p => Of(p) == Course.Main) ?? picks.FirstOrDefault(p => Of(p) == Course.Unspecified) ?? picks.FirstOrDefault();
        return [.. picks.OrderBy(p => p != main)];
    }

    public static IReadOnlyList<AddChoice> Recipes(IEnumerable<Contracts.Recipes.V1.Recipe> recipes) =>
        recipes.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .Select(r => new AddChoice("r:" + r.Id, r.Title, r.Batchable ? $"Serves {r.Servings} · good for batch cooking" : $"Serves {r.Servings}",
                Servings: r.Servings, Batchable: r.Batchable, Course: r.Course))
            .ToList();

    public const string SavedPrefix = "s:";

    /// <summary>Saved meals by name, found by their own name or a dish's: "Roast beef with Pepper sauce and Mash".</summary>
    public static IReadOnlyList<AddChoice> Saved(IEnumerable<SavedMeal> meals, string? query, IReadOnlyCollection<string> picks) =>
        meals.Where(m => m.Dishes.Count > 0 && (query is null || picks.Contains(SavedPrefix + m.Id) || m.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || m.Dishes.Any(d => d.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase))))
            .Select(m => new AddChoice(SavedPrefix + m.Id, m.Name, SavedMealForm.Line(m)) { RecipeIds = [.. m.Dishes.Select(d => d.RecipeId).Where(id => id.Length > 0)] })
            .ToList();

    /// <summary>Batches with portions left, oldest first: "4 portions left · Frozen 3 October" (the frozen part first, if it isn't all of the meal), stale ones flagged with their age.</summary>
    public static IReadOnlyList<AddChoice> Freezer(IEnumerable<FreezerBatch> batches, DateOnly today) =>
        batches.Where(b => b.Portions > 0)
            .OrderBy(b => b.FrozenOn, StringComparer.Ordinal).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
            .Select(b => new AddChoice("f:" + b.Id, b.Name, $"{(b.Part.Length > 0 ? b.Part + " · " : "")}{PlanView.Portions(b.Portions)} left{(PlanView.Containers(b) is { } packed ? $" ({packed})" : "")} · {PlanView.Frozen(b.FrozenOn, today)}",
                Warn: b.Stale && Weeks.TryParse(b.FrozenOn, out var frozen) ? PlanView.Age(frozen, today) : null, Portions: b.Portions))
            .ToList();

    /// <summary>
    /// Meals leftovers can come from for <paramref name="date"/>: planned recipe meals 1 to 6 days earlier, latest
    /// first; those 4 to 6 days earlier are flagged to freeze some portions. Meals that are leftovers already come back
    /// separately so the panel can say why.
    /// </summary>
    public static (IReadOnlyList<AddChoice> Usable, IReadOnlyList<AddChoice> Unusable) Leftovers(DateOnly date, IEnumerable<MealEntry> entries)
    {
        var usable = new List<AddChoice>();
        var unusable = new List<AddChoice>();
        var earlier = entries
            .Where(e => e.Status == MealEntryStatus.Planned)
            .Select(e => (Entry: e, Date: Weeks.TryParse(e.Date, out var d) ? d : (DateOnly?)null))
            .Where(x => x.Date is { } d && d < date && date.DayNumber - d.DayNumber <= LeftoversRules.MaxDays)
            .OrderByDescending(x => x.Date).ThenBy(x => x.Entry.Slot)
            .ToList();
        foreach (var (entry, day) in earlier)
        {
            var d = day!.Value;
            var days = date.DayNumber - d.DayNumber;
            var when = $"{MealText.DayAndDate(d)} · ";
            var ago = days == 1 ? "1 day earlier" : $"{days} days earlier";
            switch (entry.Kind)
            {
                case MealKind.Recipe when days <= LeftoversRules.FridgeDays:
                    usable.Add(new AddChoice("l:" + entry.Id, entry.RecipeTitle, when + ago + ", within the fridge window", Day: MealText.DayName(d)));
                    break;
                case MealKind.Recipe:
                    usable.Add(new AddChoice("l:" + entry.Id, entry.RecipeTitle, when + ago + ": freeze some portions", Warn: "Freeze some", Day: MealText.DayName(d)));
                    break;
                case MealKind.Leftovers:
                    unusable.Add(new AddChoice("l:" + entry.Id, entry.RecipeTitle, when + "already leftovers"));
                    break;
            }
        }

        return (usable, unusable);
    }

    /// <summary>Saved places, most ordered first, each carrying its usual order.</summary>
    public static IReadOnlyList<AddChoice> Takeaway(IEnumerable<TakeawayPlace> places) =>
        places.OrderByDescending(p => p.OrderCount).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new AddChoice("t:" + p.Id, p.Name, MealText.Ordered(p.OrderCount), Note: p.Note))
            .ToList();
}

/// <summary>The add panel's query (and, after a refused post, the values to put back): <c>/plan/{week}/add?…</c>.</summary>
public sealed class AddMealRequest
{
    public string? Date { get; set; }
    public int? Slot { get; set; }
    public string? Kind { get; set; }
    public string? Q { get; set; }
    /// <summary>The ticked rows (several for recipes and freezer meals, see <see cref="AddMealChoices.AllowsSeveral"/>).</summary>
    public string[]? Pick { get; set; }
    public int? Servings { get; set; }
    public int? ExtraToFreeze { get; set; }
    public string? Note { get; set; }
    public string? Error { get; set; }
    /// <summary>Who's ticked under "Who's eating", when the form was posted (null: tick the defaults).</summary>
    public string[]? Eaters { get; set; }
    /// <summary>The form carried "Who's eating", so no <see cref="Eaters"/> means nobody is ticked (not the defaults).</summary>
    public bool EatersPosted { get; set; }
    /// <summary>The days ticked under "Which days?" (<c>YYYY-MM-DD:slot</c>, see <see cref="BulkDays"/>).</summary>
    public string[]? Days { get; set; }
    /// <summary>The form carried "Which days?", so no <see cref="Days"/> means none ticked (not the opened day).</summary>
    public bool DaysPosted { get; set; }
    /// <summary>The Saturday of the week the day picker shows.</summary>
    public string? BulkWeek { get; set; }
    /// <summary>"once" or "each"; empty follows the recipe's batch cooking flag.</summary>
    public string? Cooking { get; set; }
    /// <summary>"Just for the freezer": the recipe is cooked for its portions to freeze, and nobody eats it.</summary>
    public bool FreezerCook { get; set; }
    /// <summary>The portions to freeze when cooking just for the freezer.</summary>
    public int? FreezerPortions { get; set; }
    /// <summary>The planned meal a dish is being added to.</summary>
    public string? With { get; set; }
    /// <summary>The part of the meal the dish is (<c>Course</c>'s number); empty follows the recipe.</summary>
    public string? Course { get; set; }
    /// <summary>Several ticked rows are separate meals, not one.</summary>
    public bool Separate { get; set; }
}

/// <summary>Everything the add-meal panel renders. <see cref="LoadAsync"/> asks the API; the rest is pure.</summary>
public sealed record AddMealModel(
    string WeekStart,
    DateOnly? Date,
    MealSlot Slot,
    MealKind Kind,
    string? Query,
    string? Pick,
    IReadOnlyList<AddChoice> Choices,
    IReadOnlyList<AddChoice> Unusable,
    int? Servings,
    int? ExtraToFreeze,
    string? Note,
    string? Error)
{
    public IReadOnlyList<DateOnly> Days => Weeks.TryParse(WeekStart, out var start) ? Weeks.Days(start).ToList() : [];

    /// <summary>The planned meal a dish is being added to (its day, slot and eaters go with it); null when adding a meal.</summary>
    public MealEntry? With { get; init; }

    public string? Course { get; init; }

    public bool Separate { get; init; }

    /// <summary>The parts of a meal, as the dish form offers them.</summary>
    public IReadOnlyList<SelectOption> Courses =>
        [.. Kind == MealKind.Recipe ? new[] { new SelectOption("", "Whatever the recipe usually is") } : [],
            .. DishText.Courses.Select(c => new SelectOption(((int)c.Course).ToString(CultureInfo.InvariantCulture), c.Name))];

    /// <summary>The main button for one row: "Plan Pasta for Friday", or "Add Mash".</summary>
    public string RowButton(AddChoice choice) => With is null ? MealText.PlanButton(choice.Kind, choice.Title, Date) : $"Add {choice.Title}";

    /// <summary>The button with nothing ticked, and with several (<c>{n}</c>).</summary>
    public string NoneButton => With is null ? MealText.PlanButton(Kind, null, Date) : "Add it";

    public string ManyButton => With is null ? MealText.PlanMany(Date) : "Add {n} dishes";

    /// <summary>"Just for the freezer" is ticked: nobody eats it, it cooks <see cref="FreezerPortions"/> to freeze.</summary>
    public bool FreezerCook { get; init; }

    /// <summary>The portions a freezer cook makes (8 to begin with).</summary>
    public int FreezerPortions { get; init; } = DefaultFreezerPortions;

    /// <summary>What "Portions to freeze" starts at.</summary>
    public const int DefaultFreezerPortions = 8;

    /// <summary>Everyone in the household, for "Who's eating" (shown once a day is chosen and there are people).</summary>
    public IReadOnlyList<Person> People { get; init; } = [];

    /// <summary>Who's out on the day, so they show unticked and can't be ticked.</summary>
    public IReadOnlyList<Absence> Absences { get; init; } = [];

    /// <summary>The ids ticked under "Who's eating".</summary>
    public IReadOnlyList<string> Eaters { get; init; } = [];

    /// <summary>The ids an empty eater list stands for: posted back so a meal left on the defaults keeps following who's home.</summary>
    public IReadOnlyList<string> EatersDefault { get; init; } = [];

    /// <summary>A dish feeds whoever the meal it goes with does.</summary>
    public bool ShowsEaters => Date is not null && People.Count > 0 && With is null;

    /// <summary>Every ticked row's pick, in the order posted; <see cref="Pick"/> is the first.</summary>
    public IReadOnlyList<string> Picks { get; init; } = Pick is null ? [] : [Pick];

    /// <summary>Rows are checkboxes (tick one or more) rather than one choice.</summary>
    public bool AllowsSeveral => AddMealChoices.AllowsSeveral(Kind);

    /// <summary>Whether <paramref name="choice"/>'s row renders ticked.</summary>
    public bool IsPicked(AddChoice choice) => AllowsSeveral ? Picks.Contains(choice.Pick) : choice == Picked;

    /// <summary>The ticked rows, in the list's order.</summary>
    public IReadOnlyList<AddChoice> PickedChoices => AllowsSeveral ? Choices.Where(c => Picks.Contains(c.Pick)).ToList() : Picked is { } p ? [p] : [];

    /// <summary>"Plan Pasta for Friday", "Plan 2 meals for Friday", "Plan Pasta for 3 nights" or "Plan it".</summary>
    public string PlanButton => With is not null
        ? PickedChoices.Count switch { 0 => NoneButton, 1 => RowButton(PickedChoices[0]), var n => ManyButton.Replace("{n}", n.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) }
        : IsBulk && PickedChoices.Count == 1
        ? $"Plan {PickedChoices[0].Title} for {BulkDays.Count(BulkDaysTicked)}"
        : MealText.PlanButton(Kind, PickedChoices.Count, PickedChoices.FirstOrDefault()?.Title, Date);

    /// <summary>The Saturday of the week "Which days?" shows: the opened day's week unless stepped on.</summary>
    public DateOnly? BulkWeek { get; init; }

    /// <summary>The days ticked under "Which days?" (the opened day and slot until changed), in order.</summary>
    public IReadOnlyList<BatchDay> BulkDaysTicked { get; init; } = Date is { } d ? [new BatchDay(d, Slot)] : [];

    /// <summary>"once", "each" or null (follow the picked recipe's batch cooking flag).</summary>
    public string? Cooking { get; init; }

    /// <summary>
    /// "Which days?" shows for a recipe or freezer meal once a day is chosen: one meal, many days. While several rows are
    /// ticked it is hidden (panel.js marks the form, CSS hides it) and they all go in the one slot, as before.
    /// </summary>
    public bool ShowsDays => Date is not null && With is null && Kind is MealKind.Recipe or MealKind.Freezer && Choices.Count > 0;

    /// <summary>More than the opened day and slot is ticked, for one meal: planned with PlanMealAcrossDays.</summary>
    public bool IsBulk => ShowsDays && Picks.Count <= 1 && (BulkDaysTicked.Count > 1 || (BulkDaysTicked.Count == 1 && Date is { } d && BulkDaysTicked[0] != new BatchDay(d, Slot)));

    /// <summary>The seven days "Which days?" shows.</summary>
    public IReadOnlyList<DateOnly> PickerDays => BulkWeek is { } w ? Weeks.Days(w).ToList() : Days;

    /// <summary>The slots "Which days?" has a row for: lunch and dinner, and any other that is the meal opened or ticked.</summary>
    public IReadOnlyList<MealSlot> PickerSlots =>
        MealSlots.InOrder.Where(s => s is MealSlot.Lunch or MealSlot.Dinner || s == Slot || BulkDaysTicked.Any(b => b.Slot == s)).ToList();

    /// <summary>Ticked days outside the week shown (kept as hidden fields and listed).</summary>
    public IReadOnlyList<BatchDay> TickedElsewhere => BulkDaysTicked.Where(b => !PickerDays.Contains(b.Date) || !PickerSlots.Contains(b.Slot)).ToList();

    public bool IsTicked(DateOnly date, MealSlot slot) => BulkDaysTicked.Contains(new BatchDay(date, slot));

    /// <summary>Whether the picker can step back to an earlier week (not before the opened day's).</summary>
    public bool CanStepBack => BulkWeek is { } w && Date is { } d && w > Weeks.StartOf(d);

    public bool CanStepOn => BulkWeek is { } w && Date is { } d && w < Weeks.StartOf(d).AddDays(7 * BulkDays.WeeksAhead);

    /// <summary>The one ticked row, when it's a recipe (cook once or each time applies).</summary>
    public AddChoice? PickedRecipe => PickedChoices is [{ Kind: MealKind.Recipe, IsSaved: false } one] ? one : null;

    /// <summary>The one ticked row, when it's a freezer batch.</summary>
    public AddChoice? PickedFreezer => PickedChoices is [{ Kind: MealKind.Freezer } one] ? one : null;

    /// <summary>Cook once (the first day is cooked for every day; the rest are leftovers): as chosen, else the recipe's flag.</summary>
    public bool CookOnce => Cooking switch
    {
        "once" => true,
        "each" => false,
        _ => PickedRecipe?.Batchable ?? false,
    };

    /// <summary>Cooked once over the ticked days, some leftovers come 4 or more days after the cooking day.</summary>
    public bool PastFridge => PickedRecipe is not null && CookOnce
        && MealBatches.Plan(MealKind.Recipe, cookOnce: true, BulkDaysTicked).Any(p => p.PastFridge);

    /// <summary>Why cooking once can't cover the ticked days (null when it can, or when cooking each time).</summary>
    public string? CookOnceProblem => PickedRecipe is not null && CookOnce ? MealBatches.CookOnceProblem(BulkDaysTicked) : null;

    /// <summary>The servings each ticked day is reckoned at: typed, else what who's eating on the opened day works out to.</summary>
    public int PerDayServings => Servings ?? BlankServings ?? (Kind == MealKind.Freezer ? MealServings.DefaultServings : 1);

    /// <summary>"Only 4 portions of Lasagne left — enough for 2 nights.", when the ticked freezer meal won't cover the ticked days.</summary>
    public string? FreezerShort => PickedFreezer is { Portions: { } left } batch && BulkDaysTicked.Count > 0
        ? MealBatches.FreezerShort(batch.Title, left, [.. BulkDaysTicked.Select(_ => PerDayServings)], BulkDaysTicked.All(b => b.Slot == MealSlot.Dinner))
        : null;

    /// <summary>Allergy and dislike warnings for the recipe rows shown (asked for the ticked eaters).</summary>
    public IReadOnlyList<FoodWarning> Warnings { get; init; } = [];

    /// <summary>A recipe row's danger chips for who's ticked: "Peanuts · Ella". A warning never disables the row.</summary>
    public IReadOnlyList<string> RowChips(AddChoice choice)
    {
        if (Kind != MealKind.Recipe || Warnings.Count == 0) return [];
        var eating = Eating.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        return WarningText.RowChips(Warnings.Where(w => choice.RecipeIds.Contains(w.RecipeId) && eating.Contains(w.PersonId)));
    }

    /// <summary>Whether <paramref name="person"/> is out for this day and meal.</summary>
    public bool IsOut(Person person) => Date is { } d && HomeText.AbsenceOf(Absences, person.Id, d, Slot) is not null;

    /// <summary>The ticked people who are home, in the household's order.</summary>
    public IReadOnlyList<Person> Eating => People.Where(p => Eaters.Contains(p.Id) && !IsOut(p)).ToList();

    /// <summary>
    /// The servings an empty Servings box works out to: the ticked people's portions rounded up, or with nobody in the
    /// household the recipe's own servings (null when unknown).
    /// </summary>
    public int? BlankServings => ShowsEaters ? HomeText.Serves(Eating) : Picked?.Servings;

    /// <summary>
    /// The Servings box's placeholder: what leaving it blank works out to (null shows none). A posted number equal to it
    /// means "keep following who's eating", never typed servings (see <see cref="TypedServings"/>).
    /// </summary>
    public int? PlaceholderServings => Kind == MealKind.Recipe || ShowsEaters ? BlankServings : null;

    /// <summary>
    /// The servings to send for <paramref name="posted"/>: null (work them out) when it's blank or just what the box's
    /// placeholder says, so a stepper press that lands back on it, or a number typed to match, never fixes servings.
    /// </summary>
    public int? TypedServings(int? posted) => posted is { } n && n != PlaceholderServings ? n : null;

    /// <summary>"Leave blank for 4: Mum, Dad, Ella and Sam: 3¼ portions, rounded up to 4."</summary>
    public string? ServingsHint(string? otherwise)
    {
        if (!ShowsEaters) return otherwise;
        var eating = Eating;
        return eating.Count == 0 ? "Tick who's eating." : $"Leave blank for {HomeText.Serves(eating)}: {HomeText.PortionsLine(eating)}";
    }

    /// <summary>
    /// Sets who's eating: the people, the day's absences, the defaults (everyone home not named on another planned meal in
    /// <paramref name="entries"/> for this day and slot) and what's ticked: <paramref name="posted"/> when the form sent it, else the defaults.
    /// </summary>
    public AddMealModel WithEaters(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, IEnumerable<MealEntry> entries,
        IReadOnlyList<string>? posted)
    {
        if (Date is not { } date) return this with { People = people, Absences = absences };
        var defaults = Web.Eaters.Defaults(people, absences, entries, date, Slot);
        return this with { People = people, Absences = absences, EatersDefault = defaults, Eaters = posted ?? defaults };
    }

    public string SlotWord => PlanView.SlotName(Slot).ToLowerInvariant();

    /// <summary>"Friday dinner", or "Add a meal" before a day is chosen.</summary>
    public string Title => With is not null ? $"Add to {With.RecipeTitle}" : Date is { } d ? $"{MealText.DayName(d)} {SlotWord}" : "Add a meal";

    public string? Subtitle => Date is { } d ? (With is null ? MealText.LongDate(d) : $"{MealText.DayName(d)} {SlotWord}") : null;

    /// <summary>The picked choice: the one asked for, else (leftovers) the latest meal they can come from.</summary>
    public AddChoice? Picked => Choices.FirstOrDefault(c => Picks.Contains(c.Pick)) ?? (Kind == MealKind.Leftovers ? Choices.FirstOrDefault() : null);

    public string PageUrl(MealKind kind, bool withQuery = false) => Url($"/plan/{WeekStart}/add", kind, withQuery);

    public string FragmentUrl(MealKind kind, bool withQuery = false) => Url($"/plan/{WeekStart}/_add", kind, withQuery);

    /// <summary>The fragment with no query: "Who's eating" sends the whole form with it.</summary>
    public string FragmentPath => $"/plan/{WeekStart}/_add";

    private string Url(string path, MealKind kind, bool withQuery)
    {
        var query = new List<string>();
        if (Date is { } d) query.Add("date=" + Weeks.ToText(d));
        query.Add("slot=" + (int)Slot);
        query.Add("kind=" + AddMealChoices.KindName(kind));
        if (With is not null) query.Add("with=" + Uri.EscapeDataString(With.Id));
        if (withQuery && !string.IsNullOrEmpty(Query)) query.Add("q=" + Uri.EscapeDataString(Query));
        return path + "?" + string.Join('&', query);
    }

    public static async Task<AddMealModel> LoadAsync(MiseApiClient api, string? week, AddMealRequest request, DateOnly today, CancellationToken ct)
    {
        DateOnly? date = Weeks.TryParse(request.Date, out var d) ? d : null;
        var start = date is { } known ? Weeks.StartOf(known) : Weeks.StartOf(Weeks.TryParse(week, out var w) ? w : today);
        var slot = MealSlots.Parse(request.Slot) ?? MealSlot.Dinner;
        var picks = (request.Pick ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.Ordinal).ToList();
        var kind = AddMealChoices.Kind(request.Kind, picks.FirstOrDefault());
        var query = string.IsNullOrWhiteSpace(request.Q) ? null : request.Q.Trim();
        IReadOnlyList<AddChoice> choices = [];
        IReadOnlyList<AddChoice> unusable = [];
        var servings = request.Servings;
        var note = request.Note;
        var people = await api.ListPeopleAsync(ct);
        IReadOnlyList<Absence> absences = [];
        IReadOnlyList<MealEntry> slotEntries = [];
        MealEntry? with = null;
        var error = request.Error;
        if (date is not null && !string.IsNullOrEmpty(request.With))
        {
            with = (await api.GetWeekAsync(Weeks.ToText(start), ct)).Entries.FirstOrDefault(e => e.Id == request.With && e.Status == MealEntryStatus.Planned);
            if (with is null) error ??= PlanPanels.GoneMessage;
            else slot = with.Slot;
        }

        if (date is { } on && people.Count > 0)
        {
            var day = Weeks.ToText(on);
            var absent = api.ListAbsencesAsync(day, day, ct);
            slotEntries = (await api.GetWeekAsync(Weeks.ToText(start), ct)).Entries.Where(e => e.Date == day && e.Slot == slot).ToList();
            absences = await absent;
        }

        switch (kind)
        {
            case MealKind.Freezer:
                choices = AddMealChoices.Freezer(await api.ListFreezerBatchesAsync(false, ct), today);
                break;
            case MealKind.Leftovers when date is { } day:
                var entries = new List<MealEntry>((await api.GetWeekAsync(Weeks.ToText(start), ct)).Entries);
                var earliest = Weeks.StartOf(day.AddDays(-LeftoversRules.MaxDays));
                if (earliest < start) entries.AddRange((await api.GetWeekAsync(Weeks.ToText(earliest), ct)).Entries);
                (choices, unusable) = AddMealChoices.Leftovers(day, entries);
                // With people, leftovers serve whoever's eating them unless typed.
                if (people.Count == 0) servings ??= LeftoversRules.DefaultServings;
                break;
            case MealKind.Takeaway:
                choices = AddMealChoices.Takeaway(await api.ListTakeawayPlacesAsync(ct));
                note ??= choices.FirstOrDefault(c => picks.Contains(c.Pick))?.Note;
                break;
            case MealKind.Recipe:
                // Freezer meals are offered alongside the recipes: searched by name too, oldest first.
                var inFreezer = api.ListFreezerBatchesAsync(false, ct);
                var found = (await api.ListRecipesAsync(query, ct)).Recipes;
                // A search keeps the ticked recipes it doesn't find, listed first, so ticking several across searches works.
                var missing = picks.Where(p => p.StartsWith("r:", StringComparison.Ordinal) && found.All(r => "r:" + r.Id != p)).ToHashSet(StringComparer.Ordinal);
                IEnumerable<Contracts.Recipes.V1.Recipe> kept = missing.Count == 0 ? [] : (await api.ListRecipesAsync(null, ct)).Recipes.Where(r => missing.Contains("r:" + r.Id));
                var frozen = AddMealChoices.Freezer((await inFreezer).Where(b => query is null || picks.Contains("f:" + b.Id)
                    || b.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || b.Part.Contains(query, StringComparison.CurrentCultureIgnoreCase)), today);
                var saved = with is null ? AddMealChoices.Saved(await api.ListSavedMealsAsync(ct), query, picks) : [];
                choices = [.. saved, .. frozen, .. AddMealChoices.Recipes(kept), .. AddMealChoices.Recipes(found)];
                break;
        }

        var model = new AddMealModel(Weeks.ToText(start), date, slot, kind, query, picks.FirstOrDefault(), choices, unusable,
            servings, request.ExtraToFreeze, note, error)
        {
            With = with,
            Course = request.Course,
            Separate = request.Separate,
            Picks = picks,
            FreezerCook = request.FreezerCook && kind == MealKind.Recipe && with is null,
            FreezerPortions = request.FreezerPortions is >= 1 and <= 100 ? request.FreezerPortions.Value : DefaultFreezerPortions,
        }.WithEaters(people, absences, slotEntries,
                with is not null ? [.. with.EatingIds] : request.Eaters is { Length: > 0 } ticked ? ticked : request.EatersPosted ? [] : null);
        if (date is { } opened)
        {
            // "Which days?": what was ticked (the opened day and slot to begin with), in the week stepped to.
            var openedWeek = Weeks.StartOf(opened);
            model = model with
            {
                BulkWeek = BulkDays.Clamp(Weeks.TryParse(request.BulkWeek, out var shown) ? shown : openedWeek, openedWeek),
                BulkDaysTicked = request.DaysPosted ? BulkDays.Parse(request.Days) : [new BatchDay(opened, slot)],
                Cooking = request.Cooking is "once" or "each" ? request.Cooking : null,
            };
        }

        // Recipe rows warn about the ticked eaters' allergies (one call for the rows shown; the API takes up to 200).
        var eaters = model.ShowsEaters || with is not null ? model.Eating.Select(p => p.Id).ToList() : [];
        // Only recipe rows: the freezer meals listed with them have none to ask about.
        var ids = choices.SelectMany(c => c.RecipeIds).Distinct(StringComparer.Ordinal).Take(200).ToList();
        if (kind == MealKind.Recipe && ids.Count > 0 && eaters.Count > 0)
        {
            model = model with { Warnings = await api.ListFoodWarningsAsync(ids, eaters, ct) };
        }
        return model;
    }
}
