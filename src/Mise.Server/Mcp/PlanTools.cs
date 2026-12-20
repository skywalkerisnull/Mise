using System.ComponentModel;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>The week's meals and who's home for them.</summary>
[McpServerToolType]
internal sealed class PlanTools(MiseApiClient api, TimeProvider clock, IConfiguration configuration)
{
    private const string MealId = "The planned meal's id, from get_week.";
    private const string Day = "The day, YYYY-MM-DD.";

    private DateOnly Today => Weeks.Today(clock, configuration);

    [McpServerTool(Name = "get_household", Title = "Today and who eats here", ReadOnly = true, OpenWorld = false)]
    [Description("Today's date in the household's time zone, and everyone who eats here: portion size, allergies, dislikes. isMe marks who is signed in. Call this first.")]
    public async Task<string> Household(CancellationToken ct) =>
        McpJson.Of(("today", Weeks.ToText(Today)), ("weekStart", Weeks.ToText(Weeks.StartOf(Today))), ("people", await api.ListPeopleAsync(ct)));

    [McpServerTool(Name = "get_week", Title = "The week's plan", ReadOnly = true, OpenWorld = false)]
    [Description("A week's meals (Saturday to Friday), suggestions to vote on, who's eating each, allergy warnings, and who's out.")]
    public async Task<string> Week([Description("Any date in the week, YYYY-MM-DD. Leave out for this week.")] string? date = null, CancellationToken ct = default)
    {
        var week = await api.GetWeekAsync(date ?? Weeks.ToText(Today), ct);
        var end = Weeks.TryParse(week.WeekStart, out var start) ? Weeks.ToText(start.AddDays(6)) : week.WeekStart;
        return McpJson.Of(("week", week), ("absences", await api.ListAbsencesAsync(week.WeekStart, end, ct)));
    }

    [McpServerTool(Name = "plan_meal", Title = "Plan a meal", Destructive = false, OpenWorld = false)]
    [Description("Puts one meal on a day. Give exactly one of recipeId, freezerBatchId, takeawayPlaceId or leftoversOfMealId. With suggest, it's a suggestion for the family to vote on. Answers with the meal, including allergy warnings to pass on.")]
    public async Task<string> Plan(
        [Description(Day)] string date,
        Meal meal,
        string? recipeId = null,
        [Description("A batch from list_freezer; its portions are taken at once.")] string? freezerBatchId = null,
        [Description("A place from list_takeaway_places.")] string? takeawayPlaceId = null,
        [Description("A planned recipe meal 1 to 6 days earlier; the shopping list then buys enough for both.")] string? leftoversOfMealId = null,
        [Description("Leave out to work it out from who's eating.")] int servings = 0,
        [Description("Extra portions of a recipe to cook and freeze.")] int extraToFreeze = 0,
        [Description("Who's eating, as person ids. Leave out for everyone home.")] string[]? eaterIds = null,
        string? note = null,
        bool suggest = false,
        CancellationToken ct = default)
    {
        var entry = new MealEntry
        {
            Date = date,
            Slot = meal.Slot(),
            RecipeId = recipeId ?? "",
            FreezerBatchId = freezerBatchId ?? "",
            TakeawayPlaceId = takeawayPlaceId ?? "",
            LeftoversOfEntryId = leftoversOfMealId ?? "",
            Servings = servings,
            ExtraToFreeze = extraToFreeze,
            Note = note ?? "",
            Status = suggest ? MealEntryStatus.Candidate : MealEntryStatus.Planned,
        };
        entry.EaterIds.AddRange(eaterIds ?? []);
        return McpJson.Of(await api.CreateMealEntryAsync(entry, ct));
    }

    [McpServerTool(Name = "plan_meal_on_days", Title = "Plan a meal on several days", Destructive = false, OpenWorld = false)]
    [Description("Plans one recipe or freezer batch for the same meal on several days: all of them or none. cookOnce cooks it on the first day and makes the rest leftovers; leave it out to follow the recipe.")]
    public async Task<string> PlanAcross(
        [Description("The days, YYYY-MM-DD, 1 to 14 of them.")] string[] dates,
        Meal meal,
        string? recipeId = null,
        string? freezerBatchId = null,
        bool? cookOnce = null,
        [Description("For each day. Leave out to work it out from who's eating.")] int servings = 0,
        CancellationToken ct = default)
    {
        var request = new PlanMealAcrossDaysRequest
        {
            RecipeId = recipeId ?? "",
            FreezerBatchId = freezerBatchId ?? "",
            Servings = servings,
            Cooking = cookOnce switch { true => BatchCooking.CookOnce, false => BatchCooking.EachTime, _ => BatchCooking.Unspecified },
        };
        request.Days.AddRange(dates.Select(d => new MealDay { Date = d, Slot = meal.Slot() }));
        return McpJson.Of(await api.PlanMealAcrossDaysAsync(request, ct));
    }

    [McpServerTool(Name = "move_meal", Title = "Move a meal", Destructive = false, OpenWorld = false)]
    [Description("Moves a planned meal to another day or time.")]
    public async Task<string> Move([Description(MealId)] string mealId, [Description(Day)] string date, Meal meal,
        [Description("Swap with what's there, instead of joining it.")] bool swap = false, string? reason = null, CancellationToken ct = default) =>
        McpJson.Of(await api.MoveMealEntryAsync(mealId, date, meal.Slot(), swap, reason ?? "", ct));

    [McpServerTool(Name = "remove_meal", Title = "Remove a meal", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Takes a meal or suggestion off the plan. Freezer portions go back. For a meal that just didn't happen, use skip_meal.")]
    public async Task<string> Remove([Description(MealId)] string mealId, CancellationToken ct)
    {
        await api.DeleteMealEntryAsync(mealId, ct);
        return "Removed.";
    }

    [McpServerTool(Name = "skip_meal", Title = "A meal didn't happen", Destructive = false, OpenWorld = false)]
    [Description("Marks a planned meal as not having happened, e.g. because everyone ate out. It stays on the plan as skipped.")]
    public async Task<string> Skip([Description(MealId)] string mealId, string? reason = null, CancellationToken ct = default) =>
        McpJson.Of(await api.SkipMealEntryAsync(mealId, reason ?? "", ct));

    [McpServerTool(Name = "mark_meal_had", Title = "We had it", Destructive = false, OpenWorld = false)]
    [Description("Marks a planned meal as had. A recipe's extra portions go into the freezer as a new batch.")]
    public async Task<string> Had([Description(MealId)] string mealId, CancellationToken ct) => McpJson.Of(await api.CookMealEntryAsync(mealId, ct));

    [McpServerTool(Name = "vote_for_meal", Title = "Vote", Destructive = false, OpenWorld = false)]
    [Description("Votes for a suggestion as the person signed in. Voting for the same one again takes the vote back.")]
    public async Task<string> Vote([Description("The suggestion's id, from get_week.")] string mealId, CancellationToken ct) => McpJson.Of(await api.VoteForMealEntryAsync(mealId, ct));

    [McpServerTool(Name = "choose_meal", Title = "Choose a suggestion", Destructive = true, OpenWorld = false)]
    [Description("Plans one suggestion and drops the others for that meal.")]
    public async Task<string> Choose([Description("The suggestion's id, from get_week.")] string mealId, CancellationToken ct) => McpJson.Of(await api.ChooseMealEntryAsync(mealId, ct));

    [McpServerTool(Name = "set_meal_eaters", Title = "Who's eating", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets who's eating a planned meal and, if wanted, how many it serves.")]
    public async Task<string> Eaters([Description(MealId)] string mealId, [Description("Person ids; empty means everyone home.")] string[] eaterIds,
        [Description("0 works it out from who's eating.")] int servings = 0, CancellationToken ct = default) =>
        McpJson.Of(await api.SetMealEntryEatersAsync(mealId, eaterIds, servings, ct));

    [McpServerTool(Name = "set_extra_to_freeze", Title = "Extra to freeze", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets how many extra portions of a planned recipe to cook and freeze. The shopping list buys for them.")]
    public async Task<string> Extra([Description(MealId)] string mealId, int portions, CancellationToken ct) => McpJson.Of(await api.SetMealEntryExtraToFreezeAsync(mealId, portions, ct));

    [McpServerTool(Name = "set_home_or_out", Title = "Home or out", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Marks someone out for a meal, or home again. Servings and shopping follow. A child can only do this for themselves.")]
    public async Task<string> Out([Description("From get_household.")] string personId, [Description(Day)] string date, Meal meal, [Description("True for out, false for home.")] bool isOut,
        string? note = null, CancellationToken ct = default)
    {
        if (isOut) return McpJson.Of(await api.SetAbsenceAsync(new Absence { PersonId = personId, Date = date, Slot = meal.Slot(), Note = note ?? "" }, ct));
        await api.ClearAbsenceAsync(personId, date, meal.Slot(), ct);
        return "Home for it.";
    }

    [McpServerTool(Name = "list_takeaway_places", Title = "Takeaway places", ReadOnly = true, OpenWorld = false)]
    [Description("The places the household orders from, with menu links and when each was last ordered.")]
    public async Task<string> Takeaway(CancellationToken ct) => McpJson.Of(("places", await api.ListTakeawayPlacesAsync(ct)));

    [McpServerTool(Name = "add_takeaway_place", Title = "Add a takeaway place", Destructive = false, OpenWorld = false)]
    [Description("Saves a takeaway place to plan from.")]
    public async Task<string> AddTakeaway(string name, string? menuUrl = null, string? note = null, CancellationToken ct = default) =>
        McpJson.Of(await api.CreateTakeawayPlaceAsync(new TakeawayPlace { Name = name, MenuUrl = menuUrl ?? "", Note = note ?? "" }, ct));
}
