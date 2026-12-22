using System.ComponentModel;
using System.Text.Json.Serialization;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Pantry.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

[JsonConverter(typeof(JsonStringEnumConverter<TimerChange>))]
public enum TimerChange { Pause, Resume, AddTime }

/// <summary>A roasting guide's numbers for one doneness.</summary>
public sealed record RoastTimingInput(Done Doneness, double MinutesPerKg, [property: Description("The thickest part's temperature when it's done, °C.")] int CoreC)
{
    internal RoastTiming ToTiming() => new() { Doneness = ((Done?)Doneness).ToDoneness(), MinutesPerKg = MinutesPerKg, TargetCoreC = CoreC };
}

/// <summary>What's in the house (pantry, fridge, garden, freezer), roasting guides and the kitchen's timers.</summary>
[McpServerToolType]
internal sealed class KitchenTools(MiseApiClient api, TimeProvider clock, IConfiguration configuration)
{
    [Rpc("ListPantryItems")]
    [McpServerTool(Name = "list_pantry", Title = "What we have", ReadOnly = true, OpenWorld = false)]
    [Description("What's in the pantry, fridge and freezer (single frozen ingredients like peas or puff pastry, not the pre-made meals in list_freezer) and growing in the garden. There are no amounts, only what's there; garden items count only while inSeason.")]
    public async Task<string> Pantry(CancellationToken ct) => McpJson.Of(("items", await api.ListPantryItemsAsync(ct)));

    [Rpc("CreatePantryItem")]
    [McpServerTool(Name = "add_pantry_item", Title = "We have this", Destructive = false, OpenWorld = false)]
    [Description("Adds something we have, in the pantry, fridge, freezer (a frozen ingredient like peas; pre-made meals go in the freezer batches instead) or garden. The shopping list then ticks it off by itself.")]
    public async Task<string> AddPantry(string name, Place place = Place.Pantry, string? note = null, [Description("For the garden: whether it can be picked now.")] bool inSeason = true, CancellationToken ct = default) =>
        McpJson.Of(await api.CreatePantryItemAsync(new PantryItem
        {
            Name = name,
            Note = note ?? "",
            InSeason = inSeason,
            Location = Location(place),
        }, ct));

    [Rpc("UpdatePantryItem")]
    [McpServerTool(Name = "update_pantry_item", Title = "Change a pantry item", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes something we have: its name, where it is, its note, or whether a garden plant can be picked now. Only what's given changes.")]
    public async Task<string> UpdatePantry([Description("From list_pantry.")] string itemId, string? name = null, Place? place = null, string? note = null, bool? inSeason = null, CancellationToken ct = default)
    {
        var item = (await api.ListPantryItemsAsync(ct)).FirstOrDefault(i => i.Id == itemId) ?? throw new McpException("Not found: check the id with list_pantry.");
        if (name is not null) item.Name = name;
        if (place is { } p) item.Location = Location(p);
        if (note is not null) item.Note = note;
        if (inSeason is { } season) item.InSeason = season;
        return McpJson.Of(await api.UpdatePantryItemAsync(item, ct));
    }

    private static PantryLocation Location(Place place) => place switch { Place.Fridge => PantryLocation.Fridge, Place.Garden => PantryLocation.Garden, Place.Freezer => PantryLocation.Freezer, _ => PantryLocation.Pantry };

    [Rpc("DeletePantryItem")]
    [McpServerTool(Name = "remove_pantry_item", Title = "We've run out", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Takes something we've run out of off the list.")]
    public async Task<string> RemovePantry([Description("From list_pantry.")] string itemId, CancellationToken ct)
    {
        await api.DeletePantryItemAsync(itemId, ct);
        return "Removed.";
    }

    private const string FinishDescription = "A recipe id (from search_recipes) that finishes the meal when the batch isn't all of it, e.g. \"Cook spaghetti\" for a frozen ragu. Planning the batch then puts that recipe's ingredients on the shopping list, and start_cooking the planned meal cooks it, timed to the serve time.";

    [Rpc("ListFreezerBatches")]
    [McpServerTool(Name = "list_freezer", Title = "The freezer", ReadOnly = true, OpenWorld = false)]
    [Description("Pre-made meals in the freezer: portions left, when frozen, which part of the meal it is, and finishRecipeId/finishRecipeTitle: the recipe that still has to be made to finish it (\"Cook spaghetti\"). stale means over three months old: use it soon.")]
    public async Task<string> Freezer(CancellationToken ct) => McpJson.Of(("batches", await api.ListFreezerBatchesAsync(ct: ct)));

    [Rpc("CreateFreezerBatch")]
    [McpServerTool(Name = "add_to_freezer", Title = "Freeze something", Destructive = false, OpenWorld = false)]
    [Description("Adds a batch of a pre-made meal to the freezer.")]
    public async Task<string> Freeze(
        string name,
        [Description("Portions in all.")] int portions,
        [Description("How many portions each container holds; 0 if not known.")] int portionsPerContainer = 0,
        [Description("When it isn't the whole meal, e.g. \"Just the ragu, no pasta\".")] string? part = null,
        [Description("The recipe it was made from.")] string? recipeId = null,
        [Description("YYYY-MM-DD. Leave out for today.")] string? frozenOn = null,
        string? note = null,
        [Description(FinishDescription)] string? finishRecipeId = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.CreateFreezerBatchAsync(new FreezerBatch
        {
            Name = name, Portions = portions, PortionsPerContainer = portionsPerContainer, Part = part ?? "", RecipeId = recipeId ?? "", Note = note ?? "",
            FinishRecipeId = finishRecipeId ?? "",
            FrozenOn = frozenOn ?? Weeks.ToText(Weeks.Today(clock, configuration)),
        }, ct));

    [Rpc("UpdateFreezerBatch")]
    [McpServerTool(Name = "update_freezer_batch", Title = "Change a freezer batch", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes a batch, such as how many portions are left. Only what's given changes. Planning a freezer meal already takes its portions.")]
    public async Task<string> UpdateBatch([Description("From list_freezer.")] string batchId, [Description("How many are left; 0 when it's gone.")] int? portions = null,
        string? name = null, int? portionsPerContainer = null, string? part = null, [Description("Empty takes the recipe off.")] string? recipeId = null,
        [Description("YYYY-MM-DD.")] string? frozenOn = null, string? note = null,
        [Description(FinishDescription + " Empty takes it off.")] string? finishRecipeId = null, CancellationToken ct = default)
    {
        var batch = (await api.ListFreezerBatchesAsync(includeEmpty: true, ct)).FirstOrDefault(b => b.Id == batchId) ?? throw new McpException("Not found: check the id with list_freezer.");
        if (portions is { } left) batch.Portions = left;
        if (name is not null) batch.Name = name;
        if (portionsPerContainer is { } each) batch.PortionsPerContainer = each;
        if (part is not null) batch.Part = part;
        if (recipeId is not null) batch.RecipeId = recipeId;
        if (finishRecipeId is not null) batch.FinishRecipeId = finishRecipeId;
        if (frozenOn is not null) batch.FrozenOn = frozenOn;
        if (note is not null) batch.Note = note;
        return McpJson.Of(await api.UpdateFreezerBatchAsync(batch, ct));
    }

    [Rpc("DeleteFreezerBatch")]
    [McpServerTool(Name = "remove_from_freezer", Title = "Remove a freezer batch", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a batch from the list altogether. Meals already planned from it stay on the plan by name.")]
    public async Task<string> RemoveBatch([Description("From list_freezer.")] string batchId, CancellationToken ct)
    {
        await api.DeleteFreezerBatchAsync(batchId, ct);
        return "Removed.";
    }

    [Rpc("ListRoastProfiles")]
    [McpServerTool(Name = "list_roast_guides", Title = "Roasting guides", ReadOnly = true, OpenWorld = false)]
    [Description("Oven and core temperatures, minutes per kilo and resting times for roasts.")]
    public async Task<string> Roasts(CancellationToken ct) => McpJson.Of(("guides", await api.ListRoastProfilesAsync(ct)));

    [Rpc("PlanRoast")]
    [McpServerTool(Name = "time_a_roast", Title = "Time a roast", ReadOnly = true, OpenWorld = false)]
    [Description("When to take meat out, put it in and rest it, from a roasting guide and the weight. For a recipe use get_cook_plan.")]
    public async Task<string> TimeRoast([Description("From list_roast_guides.")] string guideId, int weightGrams, Done? doneness = null,
        [Description("When to eat, with its offset. Leave out for how long each part takes.")] DateTimeOffset? serveAt = null, CancellationToken ct = default) =>
        McpJson.Of(await api.PlanRoastAsync(guideId, weightGrams, doneness.ToDoneness(), serveAt, ct));

    [Rpc("CreateRoastProfile")]
    [McpServerTool(Name = "add_roast_guide", Title = "Add a roasting guide", Destructive = false, OpenWorld = false)]
    [Description("Saves a roasting guide. Use a published source for the temperatures and say which in notes; don't guess them.")]
    public async Task<string> AddRoast(string name, [Description("The oven, °C, not fan-forced.")] int ovenC, RoastTimingInput[] timings, int restMinutes,
        [Description("Out of the fridge before cooking; 120 at most.")] int benchMinutes = 0, [Description("A hot first stage, e.g. for crackling; 0 for none.")] int firstStageMinutes = 0,
        string? firstStageNote = null, string? notes = null, CancellationToken ct = default)
    {
        var guide = new RoastProfile
        {
            Name = name, OvenC = ovenC, RestMinutes = restMinutes, BenchMinutes = benchMinutes, InitialMinutes = firstStageMinutes, InitialNote = firstStageNote ?? "", Notes = notes ?? "",
        };
        guide.Timings.AddRange(timings.Select(t => t.ToTiming()));
        return McpJson.Of(await api.CreateRoastProfileAsync(guide, ct));
    }

    [Rpc("UpdateRoastProfile", "GetRoastProfile")]
    [McpServerTool(Name = "update_roast_guide", Title = "Change a roasting guide", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes a roasting guide. Only what's given changes; given timings replace them all.")]
    public async Task<string> UpdateRoast([Description("From list_roast_guides.")] string guideId, string? name = null, int? ovenC = null, RoastTimingInput[]? timings = null, int? restMinutes = null,
        int? benchMinutes = null, int? firstStageMinutes = null, string? firstStageNote = null, string? notes = null, CancellationToken ct = default)
    {
        var guide = await api.GetRoastProfileAsync(guideId, ct) ?? throw new McpException("Not found: check the id with list_roast_guides.");
        if (name is not null) guide.Name = name;
        if (ovenC is { } oven) guide.OvenC = oven;
        if (restMinutes is { } rest) guide.RestMinutes = rest;
        if (benchMinutes is { } bench) guide.BenchMinutes = bench;
        if (firstStageMinutes is { } first) guide.InitialMinutes = first;
        if (firstStageNote is not null) guide.InitialNote = firstStageNote;
        if (notes is not null) guide.Notes = notes;
        if (timings is not null)
        {
            guide.Timings.Clear();
            guide.Timings.AddRange(timings.Select(t => t.ToTiming()));
        }

        return McpJson.Of(await api.UpdateRoastProfileAsync(guide, ct));
    }

    [Rpc("DeleteRoastProfile")]
    [McpServerTool(Name = "remove_roast_guide", Title = "Remove a roasting guide", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes a roasting guide. Recipes that used it lose their roast timing.")]
    public async Task<string> RemoveRoast([Description("From list_roast_guides.")] string guideId, CancellationToken ct)
    {
        await api.DeleteRoastProfileAsync(guideId, ct);
        return "Removed.";
    }

    [Rpc("ListKitchenTimers")]
    [McpServerTool(Name = "list_kitchen_timers", Title = "Kitchen timers", ReadOnly = true, OpenWorld = false)]
    [Description("The timers running in the kitchen and any that have gone off.")]
    public async Task<string> Timers(CancellationToken ct) => McpJson.Of(await api.ListKitchenTimersAsync(ct));

    [Rpc("CreateKitchenTimer")]
    [McpServerTool(Name = "start_kitchen_timer", Title = "Start a timer", Destructive = false, OpenWorld = false)]
    [Description("Starts a timer everyone sees in Mise. It chimes on a phone or laptop that has Mise open.")]
    public async Task<string> StartTimer([Description("What it's for, e.g. \"Pasta\".")] string label, double minutes, CancellationToken ct) =>
        McpJson.Of(await api.CreateKitchenTimerAsync(label, (int)Math.Round(minutes * 60), null, ct));

    [Rpc("PauseKitchenTimer", "ResumeKitchenTimer", "AddKitchenTimerTime")]
    [McpServerTool(Name = "change_kitchen_timer", Title = "Change a timer", Destructive = false, OpenWorld = false)]
    [Description("Pauses or resumes a timer, or gives it more time.")]
    public async Task<string> ChangeTimer([Description("From list_kitchen_timers.")] string timerId, TimerChange change, [Description("For AddTime.")] double minutes = 0, CancellationToken ct = default) =>
        McpJson.Of(change switch
        {
            TimerChange.Pause => await api.PauseKitchenTimerAsync(timerId, ct),
            TimerChange.Resume => await api.ResumeKitchenTimerAsync(timerId, ct),
            _ => await api.AddKitchenTimerTimeAsync(timerId, (int)Math.Round(minutes * 60), ct),
        });

    [Rpc("DismissKitchenTimer")]
    [McpServerTool(Name = "dismiss_kitchen_timer", Title = "Stop a timer", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stops and removes a timer.")]
    public async Task<string> StopTimer([Description("From list_kitchen_timers.")] string timerId, CancellationToken ct) => McpJson.Of(await api.DismissKitchenTimerAsync(timerId, ct));
}
