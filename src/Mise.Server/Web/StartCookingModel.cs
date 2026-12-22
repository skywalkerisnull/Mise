using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;
using Mise.Server.Plans;
using Mise.Server.Recipes;

namespace Mise.Server.Web;

/// <summary>
/// The start sheet's address (<c>/recipes/{id}/prep</c>, <c>_prep</c>, <c>_prep-sheet</c>): a GET form, so a reload
/// keeps every choice. Text, as a blank box sends <c>servings=</c> (which a number would refuse with a 400).
/// </summary>
public sealed class StartCookingQuery
{
    /// <summary>Who's ticked under "Who's eating" (person ids).</summary>
    [FromQuery(Name = "eater")] public string[]? Eater { get; set; }
    /// <summary>"1" when the sheet showed "Who's eating", so no <see cref="Eater"/> means nobody, not everyone.</summary>
    [FromQuery(Name = "eaters_posted")] public string? EatersPosted { get; set; }
    [FromQuery(Name = "servings")] public string? Servings { get; set; }
    /// <summary>The weight as typed: "2.6", "2,6", "2.6 kg".</summary>
    [FromQuery(Name = "kg")] public string? Kg { get; set; }
    /// <summary>A <see cref="Contracts.Cooking.V1.Doneness"/> name, e.g. "MediumRare".</summary>
    [FromQuery(Name = "doneness")] public string? Doneness { get; set; }
    /// <summary>"at" (eat at <see cref="Serve"/>) or "now".</summary>
    [FromQuery(Name = "when")] public string? When { get; set; }
    /// <summary>"HH:mm", local.</summary>
    [FromQuery(Name = "serve")] public string? Serve { get; set; }
    /// <summary>When "now" was pressed (ISO UTC), pinned so a reload keeps the same timeline.</summary>
    [FromQuery(Name = "started")] public string? Started { get; set; }
    /// <summary>1 = the sheet's "Start cooking" without JavaScript: the "Ready to start" confirmation.</summary>
    [FromQuery(Name = "start")] public int? Start { get; set; }
    /// <summary>Who's ticked under "Who's cooking" (person ids).</summary>
    [FromQuery(Name = "cook")] public string[]? Cook { get; set; }
    /// <summary>"1" when the sheet showed "Who's cooking", so no <see cref="Cook"/> means just you.</summary>
    [FromQuery(Name = "cooks_posted")] public string? CooksPosted { get; set; }
    /// <summary>Extra portions to cook and freeze, as typed (0 to 100).</summary>
    [FromQuery(Name = "extra")] public string? Extra { get; set; }
    /// <summary>"recipe": cook what the recipe makes; "eaters": enough for who's eating. Missing: the recipe's own amount, or
    /// the planned meal's when there is one. A typed <see cref="Servings"/> beats both.</summary>
    [FromQuery(Name = "makes")] public string? Makes { get; set; }
    /// <summary>The ticked lines of the recipe's pick groups (by name), read when <see cref="PicksPosted"/>.</summary>
    [FromQuery(Name = "pick")] public string[]? Pick { get; set; }
    /// <summary>"1" when the sheet showed the pick groups, so no <see cref="Pick"/> means nothing picked.</summary>
    [FromQuery(Name = "picks_posted")] public string? PicksPosted { get; set; }
    /// <summary>The planned meal being cooked (its id): it pre-fills who's eating, servings and extra.</summary>
    [FromQuery(Name = "entry")] public string? Entry { get; set; }
    /// <summary>The Saturday of the meal's week (yyyy-MM-dd), where the sheet finds <see cref="Entry"/>.</summary>
    [FromQuery(Name = "week")] public string? Week { get; set; }
    /// <summary>"1" when the sheet offered to cook the whole meal, so no <see cref="Dishes"/> means just this recipe.</summary>
    [FromQuery(Name = "dishes_posted")] public string? DishesPosted { get; set; }
    /// <summary>"1": the meal's other dishes are cooked with it.</summary>
    [FromQuery(Name = "dishes")] public string? Dishes { get; set; }
    /// <summary>Why starting failed, shown on the sheet (the no-JS start's way back).</summary>
    [FromQuery(Name = "error")] public string? Error { get; set; }

    /// <summary>The same fields from a posted form (the start and confirm posts), named as in the address.</summary>
    public static StartCookingQuery FromForm(IFormCollection form)
    {
        static string? One(IFormCollection f, string key) => f.TryGetValue(key, out var v) && v.Count > 0 ? v[0] : null;
        static string[]? Many(IFormCollection f, string key) => f.TryGetValue(key, out var v) ? v.Where(x => x is not null).Select(x => x!).ToArray() : null;
        return new StartCookingQuery
        {
            Eater = Many(form, "eater"), EatersPosted = One(form, "eaters_posted"), Servings = One(form, "servings"), Makes = One(form, "makes"), Pick = Many(form, "pick"), PicksPosted = One(form, "picks_posted"), Kg = One(form, "kg"),
            Doneness = One(form, "doneness"), When = One(form, "when"), Serve = One(form, "serve"), Started = One(form, "started"),
            Cook = Many(form, "cook"), CooksPosted = One(form, "cooks_posted"), Extra = One(form, "extra"), Entry = One(form, "entry"),
            Week = One(form, "week"), DishesPosted = One(form, "dishes_posted"), Dishes = One(form, "dishes"),
            // Starting is starting: "Start now" pins its moment as the confirmation would.
            Start = 1,
        };
    }
}

/// <summary>What to ask <c>GetCookPlan</c> (for <see cref="Servings"/> + <see cref="Extra"/>) and <c>StartCookSession</c> for.</summary>
public sealed record CookRequest(int Servings, int WeightGrams, Doneness Doneness, DateTimeOffset? ServeTime, DateTimeOffset? StartTime, bool ServeTomorrow,
    int Extra = 0);

/// <summary>The sheet's choices read from its address, with what they ask the API for (null while something is missing
/// or wrong) and the field errors (keyed by the sheet's fields: kg, servings, doneness, serve).</summary>
public sealed record StartCookingChoices(IReadOnlyList<string> Eating, bool EatersPosted, int AutoServings, int Servings, bool ServingsOverridden,
    string KgText, Doneness Doneness, string When, string Serve, string? Started, bool NeedsWeight, CookRequest? Request,
    IReadOnlyDictionary<string, string> Errors, string? PinStarted)
{
    /// <summary>Who's cooking (person ids): you by default. The API adds the caller to every session they start.</summary>
    public IReadOnlyList<string> Cooking { get; init; } = [];
    /// <summary>The sheet showed "Who's cooking".</summary>
    public bool CooksPosted { get; init; }
    /// <summary>Extra portions to cook and freeze (0 to 100).</summary>
    public int Extra { get; init; }
    /// <summary>The planned meal being cooked, when the sheet was opened from the plan.</summary>
    public string? EntryId { get; init; }
    /// <summary>Cook this recipe alone, not the meal's other dishes with it.</summary>
    public bool OnlyThis { get; init; }
    /// <summary>The Saturday of the meal's week, as given.</summary>
    public string? Week { get; init; }
    /// <summary>Servings follow what the recipe makes rather than who's eating.</summary>
    public bool AsWritten { get; init; }
    /// <summary>The servings for who's eating (or the planned meal's), offered beside the recipe's own.</summary>
    public int EatersServings { get; init; }
    /// <summary>What's picked from the recipe's pick groups; null: the meal's picks, else the recipe's defaults.</summary>
    public IngredientPicks? Picks { get; init; }
    /// <summary>The sheet showed the pick groups.</summary>
    public bool PicksPosted { get; init; }

    /// <summary>Whether the sheet's checkbox for <paramref name="line"/> is ticked.</summary>
    public bool Picked(Ingredient line) => IngredientPicking.Uses(line, Picks);
}

/// <summary>
/// The start sheet (m-start-cooking, m-start-roast, d-start-cooking): who's eating → servings, the weight and doneness
/// when the recipe needs them, and a serve time or "start now", with the cook plan they give.
/// </summary>
public sealed record StartCookingModel(Recipe Recipe, RoastProfile? Profile, IReadOnlyList<Person> People, StartCookingChoices Choices,
    CookPlan? Plan, IReadOnlyDictionary<string, string> Errors, DateTimeOffset Now, TimeZoneInfo Zone)
{
    public const string ExtraError = "Freeze between 0 and 100 extra portions.";

    /// <summary>The meal's other recipes still to cook, by name: the sheet offers to cook them together.</summary>
    public IReadOnlyList<string> Dishes { get; init; } = [];

    /// <summary>The active cook session for this meal, when someone has already started it: the sheet offers to join.</summary>
    public CookSession? Running { get; init; }

    /// <summary>Who started <see cref="Running"/>: "Mum", or "Someone" when they are no longer in the household.</summary>
    public string RunningName => People.FirstOrDefault(p => p.Id == Running?.StartedByPersonId)?.Name ?? "Someone";

    /// <summary>Whether <see cref="Running"/> was started by the signed-in person.</summary>
    public bool RunningIsMine => Running is not null && People.Any(p => p.IsMe && p.Id == Running.StartedByPersonId);

    /// <summary>"5 + 4 to freeze", or "5".</summary>
    public string ServesText => Choices.Extra > 0 ? $"{Choices.Servings} + {Choices.Extra} to freeze" : $"{Choices.Servings}";

    /// <summary>The names of who's cooking, in the household's order: "Mum, Dad".</summary>
    public string CookingNames => string.Join(", ", People.Where(p => Choices.Cooking.Contains(p.Id)).Select(p => p.Name));

    /// <summary>What <c>StartCookSession</c> is asked for; null while the choices are incomplete or wrong.</summary>
    public StartCookSessionRequest? StartRequest()
    {
        if (Choices.Request is not { } r || Errors.Count > 0) return null;
        var request = new StartCookSessionRequest
        {
            RecipeId = Recipe.Id, MealEntryId = Choices.EntryId ?? "", Servings = r.Servings, ExtraToFreeze = r.Extra, WeightGrams = r.WeightGrams,
            Doneness = r.Doneness, OnlyThisRecipe = Choices.OnlyThis, Picks = Choices.Picks,
        };
        if (r.ServeTime is { } serve) request.ServeTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(serve);
        if (r.StartTime is { } start) request.StartTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(start);
        request.CookPersonIds.AddRange(Choices.Cooking);
        return request;
    }

    /// <summary>The serve time the sheet offers until it has passed.</summary>
    public const string DefaultServe = "18:30";

    public const string WeightError = "Weigh it between 0.1 and 15 kg.";

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Zone).DateTime);

    /// <summary>"3¼ portions round up to 4." plus " You changed it to 5." when a number was typed.</summary>
    public string ServingsHint
    {
        get
        {
            if (Choices.AsWritten)
                return Choices.ServingsOverridden ? $"The recipe makes {Recipe.Servings}. You changed it to {Choices.Servings}." : $"As the recipe is written.";
            var eating = People.Where(p => Choices.Eating.Contains(p.Id)).ToList();
            var total = eating.Sum(p => (decimal)p.Portion);
            var auto = eating.Count == 0
                ? $"The recipe serves {Recipe.Servings}."
                : total == Choices.AutoServings
                    ? $"{PeopleText.Portion((double)total)} {(total > 1 ? "portions" : "portion")}."
                    : $"{PeopleText.Portion((double)total)} {(total > 1 ? "portions" : "portion")} round up to {Choices.AutoServings}.";
            return Choices.ServingsOverridden ? $"{auto} You changed it to {Choices.Servings}." : auto;
        }
    }

    /// <summary>A weight was needed and not given yet: the sheet's first view of a roast.</summary>
    public bool AwaitingWeight => Choices.NeedsWeight && Choices.KgText.Trim().Length == 0;

    /// <summary>
    /// The same choices as an address: <paramref name="path"/> is "prep", "_prep" or "_prep-sheet". <paramref name="when"/>
    /// overrides the choice ("Start now instead"); <paramref name="resetServings"/> drops a typed serving ("Reset to 4").
    /// </summary>
    public string Url(bool start, string path = "prep", string? when = null, bool resetServings = false)
    {
        var query = Fields(when, resetServings).Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value)}").ToList();
        if (start) query.Add("start=1");
        return $"/recipes/{Uri.EscapeDataString(Recipe.Id)}/{path}?{string.Join("&", query)}";
    }

    /// <summary>The choices as the address's fields, in its order (no "start"): "Ready to start" posts them as hidden inputs.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Fields(string? when = null, bool resetServings = false)
    {
        var c = Choices;
        var query = new List<KeyValuePair<string, string>>();
        void Add(string key, string value) => query.Add(new(key, value));

        var everyone = People.Count == c.Eating.Count;
        if (c.EatersPosted && !everyone)
        {
            Add("eaters_posted", "1");
            foreach (var id in c.Eating) Add("eater", id);
        }

        if (c.AsWritten != (c.EntryId is null)) Add("makes", c.AsWritten ? "recipe" : "eaters");
        if (c.PicksPosted && c.Picks is { } picks)
        {
            Add("picks_posted", "1");
            foreach (var name in picks.Names) Add("pick", name);
        }
        if (c.ServingsOverridden && !resetServings) Add("servings", c.Servings.ToString(CultureInfo.InvariantCulture));
        if (c.NeedsWeight && c.KgText.Trim().Length > 0) Add("kg", c.KgText.Trim());
        if (Profile is not null && c.Doneness != Doneness.Unspecified) Add("doneness", c.Doneness.ToString());
        if (c.CooksPosted)
        {
            Add("cooks_posted", "1");
            foreach (var id in c.Cooking) Add("cook", id);
        }

        if (c.Extra > 0 || c.EntryId is not null) Add("extra", c.Extra.ToString(CultureInfo.InvariantCulture));
        if (c.EntryId is { } entry)
        {
            Add("entry", entry);
            if (c.Week is { Length: > 0 } week) Add("week", week);
            if (c.OnlyThis) Add("dishes_posted", "1");
        }

        var w = when ?? c.When;
        Add("when", w);
        if (w == "at") Add("serve", c.Serve);
        else if (when is null && (c.PinStarted ?? c.Started) is { } started) Add("started", started);
        return query;
    }

    /// <summary>The start sheet for a planned recipe meal, pre-filled from it: the page (no JS) or, with
    /// <paramref name="fragment"/>, the panel htmx opens over the page.</summary>
    public static string PrepUrl(MealEntry entry, bool fragment = false)
    {
        var week = Weeks.TryParse(entry.Date, out var date) ? $"&week={Weeks.ToText(Weeks.StartOf(date))}" : "";
        return $"/recipes/{Uri.EscapeDataString(entry.RecipeId)}/{(fragment ? "_prep" : "prep")}?entry={Uri.EscapeDataString(entry.Id)}{week}";
    }

    /// <summary>Medium rare, else medium, else the guide's first timing.</summary>
    public static Doneness DefaultDoneness(RoastProfile profile) =>
        new[] { Doneness.MediumRare, Doneness.Medium }.FirstOrDefault(d => profile.Timings.Any(t => t.Doneness == d),
            profile.Timings.FirstOrDefault()?.Doneness ?? Doneness.Unspecified);

    /// <summary>The client side of <see cref="CookPlanner.NeedsWeight"/>: the sheet asks for a weight by the same rule.</summary>
    public static bool NeedsWeight(Recipe recipe) => CookPlanner.NeedsWeight(recipe);

    /// <summary>Reads the sheet's choices (pure). Nobody ticked is nobody; a serve time already gone is tomorrow;
    /// "now" without a pinned start pins one only when starting.</summary>
    public static StartCookingChoices Resolve(StartCookingQuery q, Recipe recipe, RoastProfile? profile, IReadOnlyList<Person> people,
        DateTimeOffset now, TimeZoneInfo zone, MealEntry? entry = null)
    {
        var errors = new Dictionary<string, string>();
        // Only a planned recipe meal can be cooked; anything else is cooked from the recipe alone.
        if (entry is not null && (entry.Id != q.Entry || entry.RecipeId != recipe.Id)) entry = null;

        var posted = q.EatersPosted is "1" or "true";
        var ticked = (q.Eater ?? []).ToHashSet(StringComparer.Ordinal);
        var entryEating = entry is null ? null : people.Where(p => entry.EatingIds.Contains(p.Id)).Select(p => p.Id).ToList();
        IReadOnlyList<string> eating = posted ? people.Where(p => ticked.Contains(p.Id)).Select(p => p.Id).ToList()
            : entryEating ?? people.Select(p => p.Id).ToList();
        var auto = people.Count > 0 ? RecipeEatersQuery.Serves(people, eating, recipe.Servings) : Math.Max(recipe.Servings, 1);
        // The meal's own servings (typed by a parent, or worked out on the plan) hold while its eaters are the ones ticked.
        if (entry is { Servings: >= 1 and <= 100 } && entryEating is not null && eating.ToHashSet().SetEquals(entryEating)) auto = entry.Servings;
        // From the recipe it's what the recipe makes; from the plan, what the meal is for.
        var eatersAuto = auto;
        var asWritten = q.Makes is "recipe" || (q.Makes is not "eaters" && entry is null);
        if (asWritten) auto = Math.Max(recipe.Servings, 1);
        var typed = int.TryParse(q.Servings?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 100 ? n : (int?)null;
        var servings = typed ?? auto;

        var me = people.FirstOrDefault(p => p.IsMe)?.Id;
        var cooksPosted = q.CooksPosted is "1" or "true";
        var cooksTicked = (q.Cook ?? []).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> cooking = cooksPosted ? people.Where(p => cooksTicked.Contains(p.Id)).Select(p => p.Id).ToList() : [];
        if (cooking.Count == 0 && me is not null) cooking = [me];

        var extra = entry?.ExtraToFreeze ?? 0;
        if (!string.IsNullOrWhiteSpace(q.Extra))
        {
            if (int.TryParse(q.Extra.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var x) && x is >= 0 and <= 100) extra = x;
            else errors["extra"] = ExtraError;
        }

        var needsWeight = NeedsWeight(recipe);
        var kgText = q.Kg ?? "";
        var grams = 0;
        var weightMissing = false;
        if (needsWeight)
        {
            if (kgText.Trim().Length == 0) weightMissing = true;
            else if (ParseGrams(kgText) is { } g) grams = g;
            else errors["kg"] = WeightError;
        }

        var doneness = Doneness.Unspecified;
        if (profile is not null)
        {
            doneness = Enum.TryParse<Doneness>(q.Doneness, ignoreCase: true, out var d) && d != Doneness.Unspecified && profile.Timings.Any(t => t.Doneness == d)
                ? d
                : DefaultDoneness(profile);
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        var localToday = DateOnly.FromDateTime(local.DateTime);
        // A meal with a serve time, on a day not yet gone, is served then: that day is the sheet's, and (until it's
        // past) "Eat at a set time" at its time is the default, even after the evening's cut-off. The address still wins.
        var mealDay = entry is not null && ServeTimes.TryParse(entry.ServeTime, out var entryTime) && entryTime is { } mealTime
            && Weeks.TryParse(entry.Date, out var entryDate) && entryDate >= localToday ? (Date: entryDate, Time: mealTime) : ((DateOnly Date, TimeOnly Time)?)null;
        var mealAhead = mealDay is { } m && AtLocal(m.Date, m.Time, zone) > now;
        var when = q.When is "now" or "at" ? q.When
            : mealAhead ? "at"
            : local.TimeOfDay < TimeOnly.ParseExact(DefaultServe, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan() ? "at" : "now";
        var serveText = !string.IsNullOrWhiteSpace(q.Serve) ? q.Serve.Trim()
            : mealDay is { } md ? ServeTimes.ToText(md.Time)
            : DefaultServe;
        DateTimeOffset? serveTime = null, startTime = null;
        var tomorrow = false;
        string? pin = null, started = null;
        if (when == "at")
        {
            if (TimeOnly.TryParseExact(serveText, ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            {
                serveText = at.ToString("HH:mm", CultureInfo.InvariantCulture);
                var day = mealDay?.Date ?? localToday;
                var serve = AtLocal(day, at, zone);
                if (serve <= now)
                {
                    serve = AtLocal(day.AddDays(1), at, zone);
                    tomorrow = true;
                }

                serveTime = serve;
            }
            else
            {
                errors["serve"] = "Choose a time to eat, or start now.";
            }
        }
        else if (DateTimeOffset.TryParse(q.Started, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var s))
        {
            startTime = s;
            started = q.Started;
        }
        else
        {
            startTime = now;
            if (q.Start == 1) pin = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }

        var request = errors.Count == 0 && !weightMissing ? new CookRequest(servings, grams, doneness, serveTime, startTime, tomorrow, extra) : null;
        return new StartCookingChoices(eating, posted, auto, servings, typed is not null, kgText, doneness, when, serveText, started, needsWeight,
            request, errors, pin)
        {
            Cooking = cooking, CooksPosted = cooksPosted, Extra = extra, EntryId = entry?.Id, Week = entry is null ? null : q.Week,
            OnlyThis = entry is not null && q.DishesPosted == "1" && q.Dishes != "1",
            AsWritten = asWritten, EatersServings = eatersAuto,
            Picks = PicksOf(q, recipe, entry), PicksPosted = q.PicksPosted is "1" or "true" && IngredientPicking.HasGroups(recipe.Ingredients),
        };
    }

    // Ticked on the sheet; else the planned meal's; else the recipe's defaults (null). Only names in the recipe's groups count.
    private static IngredientPicks? PicksOf(StartCookingQuery q, Recipe recipe, MealEntry? entry)
    {
        if (!IngredientPicking.HasGroups(recipe.Ingredients)) return null;
        if (q.PicksPosted is "1" or "true")
        {
            var ticked = new IngredientPicks();
            ticked.Names.AddRange((q.Pick ?? []).Where(n => recipe.Ingredients.Any(l => l.PickGroup.Length > 0 && string.Equals(l.Name, n.Trim(), StringComparison.OrdinalIgnoreCase))).Take(IngredientPicking.MaxPicks));
            return ticked;
        }

        return entry?.Picks;
    }

    /// <summary>
    /// Loads the recipe, its guide and the household, reads the choices and asks the API for the plan. Null when the
    /// recipe is missing. The API's field errors land on the sheet's fields.
    /// </summary>
    public static async Task<StartCookingModel?> LoadAsync(MiseApiClient api, string recipeId, StartCookingQuery q, DateTimeOffset now, TimeZoneInfo zone,
        CancellationToken ct)
    {
        var recipe = await api.GetRecipeAsync(recipeId, ct);
        if (recipe is null) return null;
        var profile = recipe.RoastProfileId.Length > 0 ? await api.GetRoastProfileAsync(recipe.RoastProfileId, ct) : null;
        var people = await api.ListPeopleAsync(ct);
        var entry = await FindEntryAsync(api, q, recipe.Id, now, zone, ct);
        var choices = Resolve(q, recipe, profile, people, now, zone, entry);
        var errors = new Dictionary<string, string>(choices.Errors);
        if (q.Error is { Length: > 0 } error) errors[""] = error.Length > 300 ? error[..300] : error;
        IReadOnlyList<string> dishes = entry is null || choices.EntryId is null ? []
            : [.. DishText.Order((await api.GetWeekAsync(entry.Date, ct)).Entries.Where(e => e.WithEntryId == entry.Id && e.Kind == MealKind.Recipe && e.RecipeId.Length > 0 && !e.Cooked)).Select(e => e.RecipeTitle)];
        CookSession? running = null;
        if (choices.EntryId is { } entryId)
        {
            running = (await api.ListCookSessionsAsync(ct)).FirstOrDefault(s => s.MealEntryId == entryId && s.State == CookSessionState.Active);
        }

        CookPlan? plan = null;
        if (choices.Request is { } r)
        {
            try
            {
                // Extra to freeze scales the whole recipe (the plan is for servings + extra).
                plan = await api.GetCookPlanAsync(recipe.Id, r.Servings + r.Extra, r.WeightGrams, r.Doneness, r.ServeTime, r.StartTime, ct,
                    choices.OnlyThis ? null : choices.EntryId, r.Servings, choices.Picks);
            }
            catch (ApiValidationException e)
            {
                foreach (var (field, message) in e.Fields)
                {
                    errors[field switch { "weight_grams" => "kg", "serve_time" or "start_time" => "serve", _ => field }] = message;
                }

                if (e.Fields.Count == 0) errors[""] = e.Message;
            }
        }

        return new StartCookingModel(recipe, profile, people, choices, plan, errors, now, zone) { Running = running, Dishes = dishes };
    }

    /// <summary>The planned recipe meal <see cref="StartCookingQuery.Entry"/> names, if it is still there to cook: searched in
    /// the week given (else this week) and the week before.</summary>
    private static async Task<MealEntry?> FindEntryAsync(MiseApiClient api, StartCookingQuery q, string recipeId, DateTimeOffset now, TimeZoneInfo zone,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q.Entry)) return null;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var week = Weeks.StartOf(Weeks.TryParse(q.Week, out var w) ? w : today);
        var entry = await new WeekCache(api, today, ct).FindAsync(q.Entry, week);
        return entry is { Status: MealEntryStatus.Planned, Kind: MealKind.Recipe or MealKind.Unspecified, Cooked: false } && entry.RecipeId == recipeId
            ? entry
            : null;
    }

    private static DateTimeOffset AtLocal(DateOnly day, TimeOnly at, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(at);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    // "2.6", "2,6", "2.6 kg", " 2.6KG " → 2600; null outside 100 g – 15 kg.
    private static int? ParseGrams(string text)
    {
        var t = text.Trim();
        if (t.EndsWith("kg", StringComparison.OrdinalIgnoreCase)) t = t[..^2].TrimEnd();
        t = t.Replace(',', '.');
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var kg) || double.IsNaN(kg)) return null;
        var grams = Math.Round(kg * 1000, MidpointRounding.AwayFromZero);
        return grams is >= 100 and <= 15000 ? (int)grams : null;
    }
}
