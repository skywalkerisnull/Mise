using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;

namespace Mise.Server.Web;

/// <summary>
/// The start sheet's address (<c>/recipes/{id}/prep</c>, <c>_prep</c>, <c>_prep-preview</c>): a GET form, so a reload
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
    /// <summary>1 = open the timeline (the sheet's "Start cooking").</summary>
    [FromQuery(Name = "start")] public int? Start { get; set; }
}

/// <summary>What to ask <c>GetCookPlan</c> for.</summary>
public sealed record CookRequest(int Servings, int WeightGrams, Doneness Doneness, DateTimeOffset? ServeTime, DateTimeOffset? StartTime, bool ServeTomorrow);

/// <summary>The sheet's choices read from its address, with what they ask the API for (null while something is missing
/// or wrong) and the field errors (keyed by the sheet's fields: kg, servings, doneness, serve).</summary>
public sealed record StartCookingChoices(IReadOnlyList<string> Eating, bool EatersPosted, int AutoServings, int Servings, bool ServingsOverridden,
    string KgText, Doneness Doneness, string When, string Serve, string? Started, bool NeedsWeight, CookRequest? Request,
    IReadOnlyDictionary<string, string> Errors, string? PinStarted);

/// <summary>
/// The start sheet (m-start-cooking, m-start-roast, d-start-cooking): who's eating → servings, the weight and doneness
/// when the recipe needs them, and a serve time or "start now", with the cook plan they give.
/// </summary>
public sealed record StartCookingModel(Recipe Recipe, RoastProfile? Profile, IReadOnlyList<Person> People, StartCookingChoices Choices,
    CookPlan? Plan, IReadOnlyDictionary<string, string> Errors, DateTimeOffset Now, TimeZoneInfo Zone)
{
    /// <summary>The serve time the sheet offers until it has passed.</summary>
    public const string DefaultServe = "18:30";

    public const string WeightError = "Weigh it between 0.1 and 15 kg.";

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Zone).DateTime);

    /// <summary>"3¼ portions round up to 4." plus " You changed it to 5." when a number was typed.</summary>
    public string ServingsHint
    {
        get
        {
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
    /// The same choices as an address: <paramref name="path"/> is "prep", "_prep" or "_prep-preview". <paramref name="when"/>
    /// overrides the choice ("Start now instead"); <paramref name="resetServings"/> drops a typed serving ("Reset to 4").
    /// </summary>
    public string Url(bool start, string path = "prep", string? when = null, bool resetServings = false)
    {
        var c = Choices;
        var query = new List<string>();
        void Add(string key, string value) => query.Add($"{key}={Uri.EscapeDataString(value)}");

        var everyone = People.Count == c.Eating.Count;
        if (c.EatersPosted && !everyone)
        {
            Add("eaters_posted", "1");
            foreach (var id in c.Eating) Add("eater", id);
        }

        if (c.ServingsOverridden && !resetServings) Add("servings", c.Servings.ToString(CultureInfo.InvariantCulture));
        if (c.NeedsWeight && c.KgText.Trim().Length > 0) Add("kg", c.KgText.Trim());
        if (Profile is not null && c.Doneness != Doneness.Unspecified) Add("doneness", c.Doneness.ToString());
        var w = when ?? c.When;
        Add("when", w);
        if (w == "at") Add("serve", c.Serve);
        else if (when is null && (c.PinStarted ?? c.Started) is { } started) Add("started", started);
        if (start) Add("start", "1");
        return $"/recipes/{Uri.EscapeDataString(Recipe.Id)}/{path}?{string.Join("&", query)}";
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
        DateTimeOffset now, TimeZoneInfo zone)
    {
        var errors = new Dictionary<string, string>();

        var posted = q.EatersPosted is "1" or "true";
        var ticked = (q.Eater ?? []).ToHashSet(StringComparer.Ordinal);
        IReadOnlyList<string> eating = posted ? people.Where(p => ticked.Contains(p.Id)).Select(p => p.Id).ToList() : people.Select(p => p.Id).ToList();
        var auto = people.Count > 0 ? RecipeEatersQuery.Serves(people, eating, recipe.Servings) : Math.Max(recipe.Servings, 1);
        var typed = int.TryParse(q.Servings?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 100 ? n : (int?)null;
        var servings = typed ?? auto;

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
        var when = q.When is "now" or "at" ? q.When : local.TimeOfDay < TimeOnly.ParseExact(DefaultServe, "HH:mm", CultureInfo.InvariantCulture).ToTimeSpan() ? "at" : "now";
        var serveText = string.IsNullOrWhiteSpace(q.Serve) ? DefaultServe : q.Serve.Trim();
        DateTimeOffset? serveTime = null, startTime = null;
        var tomorrow = false;
        string? pin = null, started = null;
        if (when == "at")
        {
            if (TimeOnly.TryParseExact(serveText, ["HH:mm", "H:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
            {
                serveText = at.ToString("HH:mm", CultureInfo.InvariantCulture);
                var day = DateOnly.FromDateTime(local.DateTime);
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

        var request = errors.Count == 0 && !weightMissing ? new CookRequest(servings, grams, doneness, serveTime, startTime, tomorrow) : null;
        return new StartCookingChoices(eating, posted, auto, servings, typed is not null, kgText, doneness, when, serveText, started, needsWeight,
            request, errors, pin);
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
        var choices = Resolve(q, recipe, profile, people, now, zone);
        var errors = new Dictionary<string, string>(choices.Errors);
        CookPlan? plan = null;
        if (choices.Request is { } r)
        {
            try
            {
                plan = await api.GetCookPlanAsync(recipe.Id, r.Servings, r.WeightGrams, r.Doneness, r.ServeTime, r.StartTime, ct);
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

        return new StartCookingModel(recipe, profile, people, choices, plan, errors, now, zone);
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
