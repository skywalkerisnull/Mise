using System.ComponentModel;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>The week's meals and who's home for them.</summary>
[McpServerToolType]
internal sealed class PlanTools(MiseApiClient api, TimeProvider clock, IConfiguration configuration)
{
    private const string MealId = "The planned meal's id, from get_week.";
    private const string Day = "The day, YYYY-MM-DD.";

    private DateOnly Today => Weeks.Today(clock, configuration);

    [Rpc("ListPeople", "GetPerson")]
    [McpServerTool(Name = "get_household", Title = "Today and who eats here", ReadOnly = true, OpenWorld = false)]
    [Description("Today's date in the household's time zone, and everyone who eats here: portion size, allergies, dislikes. isMe marks who is signed in. Call this first.")]
    public async Task<string> Household(CancellationToken ct) =>
        McpJson.Of(("today", Weeks.ToText(Today)), ("weekStart", Weeks.ToText(Weeks.StartOf(Today))), ("people", await api.ListPeopleAsync(ct)));

    [Rpc("GetWeek", "ListAbsences")]
    [McpServerTool(Name = "get_week", Title = "The week's plan", ReadOnly = true, OpenWorld = false)]
    [Description("A week's meals (Saturday to Friday), suggestions to vote on, who's eating each, allergy warnings, and who's out.")]
    public async Task<string> Week([Description("Any date in the week, YYYY-MM-DD. Leave out for this week.")] string? date = null, CancellationToken ct = default)
    {
        var week = await api.GetWeekAsync(date ?? Weeks.ToText(Today), ct);
        var end = Weeks.TryParse(week.WeekStart, out var start) ? Weeks.ToText(start.AddDays(6)) : week.WeekStart;
        return McpJson.Of(("week", week), ("absences", await api.ListAbsencesAsync(week.WeekStart, end, ct)));
    }

    [Rpc("CreateMealEntry")]
    [McpServerTool(Name = "plan_meal", Title = "Plan a meal", Destructive = false, OpenWorld = false)]
    [Description("Puts one meal on a day. Give exactly one of recipeId, freezerBatchId, takeawayPlaceId, leftoversOfMealId or somethingSimple. A meal of several dishes (roast, sauce, sides) is planned main first, then each other dish with servedWithMealId. With suggest, it's a suggestion for the family to vote on. Answers with the meal, including allergy warnings to pass on.")]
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
        [Description("Something that needs no recipe, e.g. \"Steamed greens\".")] string? somethingSimple = null,
        [Description("Makes it a dish of this planned meal, for the same people.")] string? servedWithMealId = null,
        [Description("Which part of the meal it is. Leave out for what the recipe usually is.")] ServedAs? servedAs = null,
        [Description("For a recipe with \"pick from these\" groups (get_recipe: pickGroup), the line names picked. Leave out for the recipe's defaults.")] string[]? picks = null,
        [Description("When it's served, as HH:mm (24-hour), e.g. 18:00; cooking works back from it. Not for a dish: it's served with its meal.")] string? serveTime = null,
        [Description("For a roast (a recipe with a roast guide or a per-kg step): how heavy the meat is, in grams (100 to 15000), so cooking can say when to start. Leave out if nobody knows yet.")] int weightGrams = 0,
        [Description("With weightGrams: how well done. Leave out for the guide's default.")] Done? doneness = null,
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
            Note = somethingSimple ?? note ?? "",
            Kind = somethingSimple is null ? MealKind.Unspecified : MealKind.Note,
            WithEntryId = servedWithMealId ?? "",
            Course = (Contracts.Recipes.V1.Course)(servedAs ?? 0),
            Status = suggest ? MealEntryStatus.Candidate : MealEntryStatus.Planned,
            ServeTime = serveTime ?? "",
            WeightGrams = weightGrams,
            Doneness = doneness.ToDoneness(),
        };
        entry.EaterIds.AddRange(eaterIds ?? []);
        entry.Picks = McpPicks.Of(picks);
        return McpJson.Of(await api.CreateMealEntryAsync(entry, ct));
    }

    [Rpc("PlanMealAcrossDays")]
    [McpServerTool(Name = "plan_meal_on_days", Title = "Plan a meal on several days", Destructive = false, OpenWorld = false)]
    [Description("Plans one recipe or freezer batch for the same meal on several days: all of them or none. cookOnce cooks it on the first day and makes the rest leftovers; leave it out to follow the recipe.")]
    public async Task<string> PlanAcross(
        [Description("The days, YYYY-MM-DD, 1 to 14 of them.")] string[] dates,
        Meal meal,
        string? recipeId = null,
        string? freezerBatchId = null,
        bool? cookOnce = null,
        [Description("For each day. Leave out to work it out from who's eating.")] int servings = 0,
        [Description("Extra portions of a recipe to cook on the first day and freeze.")] int extraToFreeze = 0,
        [Description("Who's eating, as person ids. Leave out for everyone home.")] string[]? eaterIds = null,
        string? note = null,
        [Description(McpPicks.Description + " Copied to every day it's cooked.")] string[]? picks = null,
        CancellationToken ct = default)
    {
        var request = new PlanMealAcrossDaysRequest
        {
            Picks = McpPicks.Of(picks),
            RecipeId = recipeId ?? "",
            FreezerBatchId = freezerBatchId ?? "",
            Servings = servings,
            ExtraToFreeze = extraToFreeze,
            Note = note ?? "",
            Cooking = cookOnce switch { true => BatchCooking.CookOnce, false => BatchCooking.EachTime, _ => BatchCooking.Unspecified },
        };
        request.EaterIds.AddRange(eaterIds ?? []);
        request.Days.AddRange(dates.Select(d => new MealDay { Date = d, Slot = meal.Slot() }));
        return McpJson.Of(await api.PlanMealAcrossDaysAsync(request, ct));
    }

    [Rpc("PlanSavedMeal")]
    [McpServerTool(Name = "plan_saved_meal", Title = "Plan a saved meal", Destructive = false, OpenWorld = false)]
    [Description("Puts a saved meal on the plan, every dish at once.")]
    public async Task<string> PlanSaved([Description("From list_saved_meals.")] string savedMealId, [Description(Day)] string date, Meal meal,
        [Description("Leave out to work it out from who's eating.")] int servings = 0,
        [Description("Who's eating, as person ids. Leave out for everyone home.")] string[]? eaterIds = null,
        [Description("Extra portions of the main to cook and freeze.")] int extraToFreeze = 0, CancellationToken ct = default)
    {
        var request = new PlanSavedMealRequest { SavedMealId = savedMealId, Date = date, Slot = meal.Slot(), Servings = servings, ExtraToFreeze = extraToFreeze };
        request.EaterIds.AddRange(eaterIds ?? []);
        return McpJson.Of(("meals", (await api.PlanSavedMealAsync(request, ct)).Entries));
    }

    [Rpc("MoveMealEntry")]
    [McpServerTool(Name = "move_meal", Title = "Move a meal", Destructive = false, OpenWorld = false)]
    [Description("Moves a planned meal to another day or time.")]
    public async Task<string> Move([Description(MealId)] string mealId, [Description(Day)] string date, Meal meal,
        [Description("Swap with what's there, instead of joining it.")] bool swap = false, string? reason = null, CancellationToken ct = default) =>
        McpJson.Of(await api.MoveMealEntryAsync(mealId, date, meal.Slot(), swap, reason ?? "", ct));

    [Rpc("DeleteMealEntry")]
    [McpServerTool(Name = "remove_meal", Title = "Remove a meal", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Takes a meal or suggestion off the plan. Freezer portions go back. For a meal that just didn't happen, use skip_meal.")]
    public async Task<string> Remove([Description(MealId)] string mealId, CancellationToken ct)
    {
        await api.DeleteMealEntryAsync(mealId, ct);
        return "Removed.";
    }

    [Rpc("SkipMealEntry")]
    [McpServerTool(Name = "skip_meal", Title = "A meal didn't happen", Destructive = false, OpenWorld = false)]
    [Description("Marks a planned meal as not having happened, e.g. because everyone ate out. It stays on the plan as skipped.")]
    public async Task<string> Skip([Description(MealId)] string mealId, string? reason = null, CancellationToken ct = default) =>
        McpJson.Of(await api.SkipMealEntryAsync(mealId, reason ?? "", ct));

    [Rpc("CookMealEntry")]
    [McpServerTool(Name = "mark_meal_had", Title = "We had it", Destructive = false, OpenWorld = false)]
    [Description("Marks a planned meal as had. A recipe's extra portions go into the freezer as a new batch.")]
    public async Task<string> Had([Description(MealId)] string mealId, CancellationToken ct) => McpJson.Of(await api.CookMealEntryAsync(mealId, ct));

    [Rpc("VoteForMealEntry")]
    [McpServerTool(Name = "vote_for_meal", Title = "Vote", Destructive = false, OpenWorld = false)]
    [Description("Votes for a suggestion as the person signed in. Voting for the same one again takes the vote back.")]
    public async Task<string> Vote([Description("The suggestion's id, from get_week.")] string mealId, CancellationToken ct) => McpJson.Of(await api.VoteForMealEntryAsync(mealId, ct));

    [Rpc("ChooseMealEntry")]
    [McpServerTool(Name = "choose_meal", Title = "Choose a suggestion", Destructive = true, OpenWorld = false)]
    [Description("Plans one suggestion and drops the others for that meal.")]
    public async Task<string> Choose([Description("The suggestion's id, from get_week.")] string mealId, CancellationToken ct) => McpJson.Of(await api.ChooseMealEntryAsync(mealId, ct));

    [Rpc("SetMealEntryEaters")]
    [McpServerTool(Name = "set_meal_eaters", Title = "Who's eating", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets who's eating a planned meal and, if wanted, how many it serves.")]
    public async Task<string> Eaters([Description(MealId)] string mealId, [Description("Person ids; empty means everyone home.")] string[] eaterIds,
        [Description("0 works it out from who's eating.")] int servings = 0, CancellationToken ct = default) =>
        McpJson.Of(await api.SetMealEntryEatersAsync(mealId, eaterIds, servings, ct));

    [Rpc("SetMealEntryExtraToFreeze")]
    [McpServerTool(Name = "set_extra_to_freeze", Title = "Extra to freeze", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets how many extra portions of a planned recipe to cook and freeze. The shopping list buys for them.")]
    public async Task<string> Extra([Description(MealId)] string mealId, int portions, CancellationToken ct) => McpJson.Of(await api.SetMealEntryExtraToFreezeAsync(mealId, portions, ct));

    [Rpc("SetMealEntryPicks")]
    [McpServerTool(Name = "set_meal_picks", Title = "Pick from these", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets which lines of a planned recipe meal's \"pick from these\" groups (get_recipe: pickGroup, e.g. the roast vegetables) are used; the shopping list buys only those, and cooking uses them. Anyone in the household may, until it's cooked.")]
    public async Task<string> Picks([Description(MealId)] string mealId,
        [Description("The picked lines' names. Leave out to go back to the recipe's defaults (pickedByDefault); an empty list picks none.")] string[]? picks = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.SetMealEntryPicksAsync(mealId, picks, ct));

    [Rpc("SetMealEntryServeTime")]
    [McpServerTool(Name = "set_meal_serve_time", Title = "Serve at", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets when a planned meal is served, so cooking works back from it (when to start, when the oven goes on). On a dish it sets its meal's time. Anyone in the household may, until it's cooked.")]
    public async Task<string> ServeAt([Description(MealId)] string mealId,
        [Description("The time as HH:mm (24-hour, household time), e.g. 18:00. Leave out or empty to clear it.")] string? serveTime = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.SetMealEntryServeTimeAsync(mealId, serveTime ?? "", ct));

    [Rpc("SetMealEntryRoast")]
    [McpServerTool(Name = "set_meal_roast", Title = "Meat weight", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Keeps how heavy a planned roast is (and how well done) on the meal, so the start sheet opens with it and the Cook tab and start-by reminders can say when to start. For a recipe with a roast guide or a per-kg step only. A dish's weight is its own. Anyone in the household may, until it's cooked.")]
    public async Task<string> Roast([Description(MealId)] string mealId,
        [Description("How heavy the meat is, in grams (100 to 15000), e.g. 2900 for 2.9 kg. 0 clears the weight and doneness.")] int weightGrams,
        [Description("How well done: one the recipe's guide has (list_roast_guides). Leave out for the guide's default.")] Done? doneness = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.SetMealEntryRoastAsync(mealId, weightGrams, doneness.ToDoneness(), ct));

    [Rpc("SetMealEntryCooks")]
    [McpServerTool(Name = "set_meal_cooks", Title = "Who's cooking", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Sets who's cooking a planned meal (person ids from get_household); an empty list clears it. Start-by and thaw reminders go to the cooks, or to everyone when nobody's named. On a dish it sets its meal's cooks. Anyone in the household may, until it's cooked.")]
    public async Task<string> Cooks([Description(MealId)] string mealId,
        [Description("Who's cooking: person ids from get_household. Empty for nobody yet.")] string[]? personIds = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.SetMealEntryCooksAsync(mealId, personIds ?? [], ct));

    [Rpc("SetAbsence", "ClearAbsence")]
    [McpServerTool(Name = "set_home_or_out", Title = "Home or out", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Marks someone out for a meal, or home again. Servings and shopping follow. A child can only do this for themselves.")]
    public async Task<string> Out([Description("From get_household.")] string personId, [Description(Day)] string date, Meal meal, [Description("True for out, false for home.")] bool isOut,
        string? note = null, CancellationToken ct = default)
    {
        if (isOut) return McpJson.Of(await api.SetAbsenceAsync(new Absence { PersonId = personId, Date = date, Slot = meal.Slot(), Note = note ?? "" }, ct));
        await api.ClearAbsenceAsync(personId, date, meal.Slot(), ct);
        return "Home for it.";
    }

    [Rpc("ListTakeawayPlaces")]
    [McpServerTool(Name = "list_takeaway_places", Title = "Takeaway places", ReadOnly = true, OpenWorld = false)]
    [Description("The places the household orders from, with menu links and when each was last ordered.")]
    public async Task<string> Takeaway(CancellationToken ct) => McpJson.Of(("places", await api.ListTakeawayPlacesAsync(ct)));

    [Rpc("CreateTakeawayPlace")]
    [McpServerTool(Name = "add_takeaway_place", Title = "Add a takeaway place", Destructive = false, OpenWorld = false)]
    [Description("Saves a takeaway place to plan from.")]
    public async Task<string> AddTakeaway(string name, string? menuUrl = null, string? note = null, CancellationToken ct = default) =>
        McpJson.Of(await api.CreateTakeawayPlaceAsync(new TakeawayPlace { Name = name, MenuUrl = menuUrl ?? "", Note = note ?? "" }, ct));

    [Rpc("UpdateTakeawayPlace")]
    [McpServerTool(Name = "update_takeaway_place", Title = "Change a takeaway place", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes a takeaway place. Only what's given changes.")]
    public async Task<string> UpdateTakeaway([Description("From list_takeaway_places.")] string placeId, string? name = null, string? menuUrl = null, string? note = null, CancellationToken ct = default)
    {
        var place = (await api.ListTakeawayPlacesAsync(ct)).FirstOrDefault(p => p.Id == placeId) ?? throw new McpException("Not found: check the id with list_takeaway_places.");
        if (name is not null) place.Name = name;
        if (menuUrl is not null) place.MenuUrl = menuUrl;
        if (note is not null) place.Note = note;
        return McpJson.Of(await api.UpdateTakeawayPlaceAsync(place, ct));
    }

    [Rpc("DeleteTakeawayPlace")]
    [McpServerTool(Name = "remove_takeaway_place", Title = "Remove a takeaway place", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a takeaway place. Nights already planned from it stay, by name.")]
    public async Task<string> RemoveTakeaway([Description("From list_takeaway_places.")] string placeId, CancellationToken ct)
    {
        await api.DeleteTakeawayPlaceAsync(placeId, ct);
        return "Removed.";
    }
}
