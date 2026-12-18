using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;

namespace Mise.Server.Web;

/// <summary>Which cook mode screen: one step, all steps, the ingredients, finishing (Task 9) or a roast's timeline (Task 9).</summary>
public enum CookView { Step, Steps, Ingredients, Finish, Timeline }

/// <summary>
/// What a cook mode screen shows: the session as the API returned it, the household (with <see cref="Me"/>, the signed-in
/// person), which view and step the viewer is on, and the clock it is rendered at. The step lives in the address
/// (<c>?step=4</c>), never on the server (Call 4).
/// </summary>
public sealed record CookSessionModel(CookSession Session, IReadOnlyList<Person> People, Person? Me, CookView View, int Step,
    DateTimeOffset Now, TimeZoneInfo Zone)
{
    /// <summary>A refused action's message, shown in an alert at the top of <c>#cook-live</c>.</summary>
    public string? Error { get; init; }

    public string MeId => Me?.Id ?? "";

    public CookPlan Plan => Session.Plan ?? new CookPlan();

    public IReadOnlyList<CookStep> Steps => Plan.Steps.OrderBy(s => s.Number).ToList();

    public int StepTotal => Plan.Steps.Count;

    /// <summary>The step being viewed, or null for a recipe with no method.</summary>
    public CookStep? Current => Plan.Steps.FirstOrDefault(s => s.Number == Step);

    public bool Finished => Session.State == CookSessionState.Finished;

    /// <summary>The session's cooks, in the order they joined.</summary>
    public IReadOnlyList<Person> Cooks => CookText.Cooks(Session, People);

    /// <summary>"/cook/sessions/{id}".</summary>
    public string Base => $"/cook/sessions/{Uri.EscapeDataString(Session.Id)}";

    public string StepUrl(int n) => $"{Base}?step={n}";

    /// <summary>The address of this view at this step: every form's <c>back</c>.</summary>
    public string BackUrl => View switch
    {
        CookView.Steps => $"{Base}/steps?step={Step}",
        CookView.Ingredients => $"{Base}/ingredients?step={Step}",
        CookView.Finish => $"{Base}/finish",
        CookView.Timeline => $"{Base}/timeline",
        _ => StepUrl(Step),
    };

    /// <summary>The fragment <c>cook-live.js</c> re-fetches: this view at this step.</summary>
    public string LiveUrl => $"{Base}/_live?view={View.ToString().ToLowerInvariant()}&step={Step}";

    /// <summary>The step after this one, or null on the last.</summary>
    public int? NextStep => Plan.Steps.Any(s => s.Number == Step + 1) ? Step + 1 : null;

    /// <summary>Where Next goes: the next step, or the finish screen from the last.</summary>
    public string NextUrl => NextStep is { } n ? StepUrl(n) : $"{Base}/finish";

    /// <summary>Not done, and claimed by me or by nobody: "Next" ticks it off (Call 4).</summary>
    public bool CanComplete(int n) =>
        Plan.Steps.FirstOrDefault(s => s.Number == n) is { } step && step.DoneByPersonId.Length == 0
        && (step.ClaimedByPersonId.Length == 0 || step.ClaimedByPersonId == MeId);

    /// <summary>Where a timer is up to now: RUNNING past its end is DONE, even between the API's read and this render.</summary>
    public CookTimerState StateOf(CookTimer timer) =>
        timer.State == CookTimerState.Running && timer.EndTime is { } end && end.ToDateTimeOffset() <= Now ? CookTimerState.Done : timer.State;

    /// <summary>Seconds left: to the end while running, as paused, the full length otherwise.</summary>
    public int SecondsLeft(CookTimer timer) => StateOf(timer) switch
    {
        CookTimerState.Running => (int)Math.Ceiling((timer.EndTime.ToDateTimeOffset() - Now).TotalSeconds),
        CookTimerState.Paused => timer.RemainingSeconds,
        CookTimerState.Done => 0,
        _ => timer.DurationSeconds,
    };

    /// <summary>The DONE timers, whose alarms are sounding.</summary>
    public IReadOnlyList<CookTimer> Alarms => Session.Timers.Where(t => StateOf(t) == CookTimerState.Done).ToList();

    /// <summary>The step's timer, once someone has started it.</summary>
    public CookTimer? TimerFor(int step) => Session.Timers.FirstOrDefault(t => t.StepNumber == step);

    public bool IsTicked(int index) => Session.TickedIngredients.Contains(index);

    public string? Name(string personId) => People.FirstOrDefault(p => p.Id == personId)?.Name;

    public Person? PersonOf(string personId) => People.FirstOrDefault(p => p.Id == personId);

    /// <summary>The ingredients no step names (shown under "Any step").</summary>
    public IReadOnlyList<int> AnyStepIngredients
    {
        get
        {
            var used = Plan.Steps.SelectMany(s => s.IngredientIndexes).ToHashSet();
            return Enumerable.Range(0, Plan.Ingredients.Count).Where(i => !used.Contains(i)).ToList();
        }
    }

    /// <summary>Call 4: a step asked for that exists wins; then my claimed step that isn't done; then the first not done; then
    /// the last. 0 for a recipe with no steps.</summary>
    public static int CurrentStep(CookSession s, string? myPersonId, int? asked)
    {
        var steps = s.Plan?.Steps.OrderBy(x => x.Number).ToList() ?? [];
        if (steps.Count == 0) return 0;
        if (asked is { } a && steps.Any(x => x.Number == a)) return a;
        if (!string.IsNullOrEmpty(myPersonId)
            && steps.FirstOrDefault(x => x.ClaimedByPersonId == myPersonId && x.DoneByPersonId.Length == 0) is { } mine) return mine.Number;
        return steps.FirstOrDefault(x => x.DoneByPersonId.Length == 0)?.Number ?? steps[^1].Number;
    }

    public static CookSessionModel Create(CookSession session, IReadOnlyList<Person> people, CookView view, int? step, DateTimeOffset now,
        TimeZoneInfo zone)
    {
        var me = people.FirstOrDefault(p => p.IsMe);
        return new CookSessionModel(session, people, me, view, CurrentStep(session, me?.Id, step), now, zone);
    }

    /// <summary>Reads the session and the household; null when there is no such session.</summary>
    public static async Task<CookSessionModel?> LoadAsync(MiseApiClient api, string id, CookView view, int? step, DateTimeOffset now,
        TimeZoneInfo zone, CancellationToken ct)
    {
        var session = await api.GetCookSessionAsync(id, ct);
        if (session is null) return null;
        var people = await api.ListPeopleAsync(ct);
        return Create(session, people, view, step, now, zone);
    }

    /// <summary>A form's <c>back</c>, kept to an address inside this session (anything else is the session's step page),
    /// with the view and step it names.</summary>
    public static (string Url, CookView View, int? Step) ParseBack(string id, string? back)
    {
        var root = $"/cook/sessions/{Uri.EscapeDataString(id)}";
        var url = back ?? "";
        var path = url.Split('?', 2)[0];
        var suffix = path.StartsWith(root, StringComparison.Ordinal) ? path[root.Length..] : null;
        var view = suffix switch
        {
            "" => CookView.Step,
            "/steps" => CookView.Steps,
            "/ingredients" => CookView.Ingredients,
            "/finish" => CookView.Finish,
            "/timeline" => CookView.Timeline,
            _ => (CookView?)null,
        };
        if (view is null) return (root, CookView.Step, null);

        int? step = null;
        var query = url.Length > path.Length ? url[(path.Length + 1)..] : "";
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv[0] == "step" && kv.Length == 2 && int.TryParse(kv[1], out var n) && n > 0) step = n;
        }

        var clean = path + (step is { } s ? $"?step={s}" : "");
        return (clean, view.Value, step);
    }
}
