using System.ComponentModel;
using System.Text.Json.Serialization;
using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

[JsonConverter(typeof(JsonStringEnumConverter<CookTimerChange>))]
public enum CookTimerChange { Pause, Resume, Reset, Stop }

/// <summary>Cooking a recipe together: the shared session people's phones follow. A change shows on them at once.</summary>
[McpServerToolType]
internal sealed class CookTools(MiseApiClient api)
{
    private const string Cook = "The cook's id, from list_cooking.";

    [Rpc("ListCookSessions")]
    [McpServerTool(Name = "list_cooking", Title = "What's cooking", ReadOnly = true, OpenWorld = false)]
    [Description("The cooks under way: steps with their times, who's doing each, ingredients ticked and timers.")]
    public async Task<string> List(CancellationToken ct) => McpJson.Of(("cooks", await api.ListCookSessionsAsync(ct)));

    [Rpc("GetCookSession")]
    [McpServerTool(Name = "get_cooking", Title = "One cook", ReadOnly = true, OpenWorld = false)]
    [Description("One cook in full, finished or not.")]
    public async Task<string> Get([Description(Cook)] string cookId, CancellationToken ct) =>
        McpJson.Of(await api.GetCookSessionAsync(cookId, ct) ?? throw new McpException("Not found: check the id with list_cooking."));

    [Rpc("StartCookSession")]
    [McpServerTool(Name = "start_cooking", Title = "Start cooking", Destructive = false, OpenWorld = false)]
    [Description("Starts cooking a recipe or a planned meal, with everyone following along on their own phone. Use get_cook_plan first to see the times.")]
    public async Task<string> Start(
        [Description("A planned recipe meal, from get_week; or a planned freezer meal with a finishRecipeId, which cooks that recipe.")] string? mealId = null,
        [Description("Or a recipe that isn't on the plan.")] string? recipeId = null,
        [Description("0 for the meal's or the recipe's own.")] int servings = 0,
        [Description("Extra portions to freeze. Leave out for what the meal says.")] int? extraToFreeze = null,
        [Description("The meat's weight; needed for a roast or a per-kilo recipe unless the planned meal keeps its weight.")] int weightGrams = 0,
        Done? doneness = null,
        [Description("When to eat, with its offset. Leave both times out to start now.")] DateTimeOffset? serveAt = null,
        [Description("Or when to start.")] DateTimeOffset? startAt = null,
        [Description("A meal's other recipes are cooked with it as one set of steps. True cooks just this one.")] bool onlyThisRecipe = false,
        [Description("Who else is cooking, as person ids. The person signed in is always one.")] string[]? cookPersonIds = null,
        [Description(McpPicks.Description)] string[]? picks = null,
        [Description(McpPicks.WithDescription)] string[]? withRecipeIds = null,
        [Description(McpPicks.WithWeightsDescription)] int[]? withWeightGrams = null,
        CancellationToken ct = default)
    {
        var request = new StartCookSessionRequest
        {
            MealEntryId = mealId ?? "", RecipeId = recipeId ?? "", Servings = servings, WeightGrams = weightGrams, Doneness = doneness.ToDoneness(), OnlyThisRecipe = onlyThisRecipe,
            ServeTime = serveAt is { } serve ? Timestamp.FromDateTimeOffset(serve) : null,
            StartTime = startAt is { } start ? Timestamp.FromDateTimeOffset(start) : null,
            Picks = McpPicks.Of(picks),
        };
        if (extraToFreeze is { } extra) request.ExtraToFreeze = extra;
        request.CookPersonIds.AddRange(cookPersonIds ?? []);
        request.ExtraDishes.AddRange(McpPicks.With(withRecipeIds, withWeightGrams));
        return McpJson.Of(await api.StartCookSessionAsync(request, ct));
    }

    [Rpc("JoinCookSession")]
    [McpServerTool(Name = "join_cooking", Title = "Join in", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Adds the person signed in to a cook.")]
    public async Task<string> Join([Description(Cook)] string cookId, CancellationToken ct) => McpJson.Of(await api.JoinCookSessionAsync(cookId, ct));

    [Rpc("ClaimCookStep", "ReleaseCookStep")]
    [McpServerTool(Name = "claim_cook_step", Title = "I'll do this step", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Takes a step for the person signed in, or lets it go.")]
    public async Task<string> Claim([Description(Cook)] string cookId, [Description("The step's number, from 1.")] int step, [Description("False lets it go.")] bool mine = true, CancellationToken ct = default) =>
        McpJson.Of(mine ? await api.ClaimCookStepAsync(cookId, step, ct) : await api.ReleaseCookStepAsync(cookId, step, ct));

    [Rpc("CompleteCookStep")]
    [McpServerTool(Name = "complete_cook_step", Title = "Step done", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Marks a step done, or not done after all.")]
    public async Task<string> Complete([Description(Cook)] string cookId, [Description("The step's number, from 1.")] int step, bool done = true, CancellationToken ct = default) =>
        McpJson.Of(await api.CompleteCookStepAsync(cookId, step, !done, ct));

    [Rpc("TickCookIngredient")]
    [McpServerTool(Name = "tick_cook_ingredient", Title = "Ingredient out", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Ticks an ingredient as got out and measured, or unticks it.")]
    public async Task<string> Tick([Description(Cook)] string cookId, [Description("Its place in the cook plan's ingredients, from 0.")] int ingredient, bool ticked = true, CancellationToken ct = default) =>
        McpJson.Of(await api.TickCookIngredientAsync(cookId, ingredient, ticked, ct));

    [Rpc("StartCookTimer")]
    [McpServerTool(Name = "start_cook_timer", Title = "Start a cooking timer", Destructive = false, OpenWorld = false)]
    [Description("Starts a shared timer in a cook: a step's own (give step), or any other (give label and minutes). For a timer outside a cook use start_kitchen_timer.")]
    public async Task<string> StartTimer([Description(Cook)] string cookId, int? step = null, string? label = null, int? minutes = null, CancellationToken ct = default) =>
        McpJson.Of(await api.StartCookTimerAsync(cookId, null, step, label, minutes, ct));

    [Rpc("PauseCookTimer", "ResetCookTimer", "StopCookTimer")]
    [McpServerTool(Name = "change_cook_timer", Title = "Change a cooking timer", Destructive = false, OpenWorld = false)]
    [Description("Pauses, resumes, resets or stops a cook's timer. Stop silences one that's gone off.")]
    public async Task<string> ChangeTimer([Description(Cook)] string cookId, [Description("From the cook's timers.")] string timerId, CookTimerChange change, CancellationToken ct) =>
        McpJson.Of(change switch
        {
            CookTimerChange.Pause => await api.PauseCookTimerAsync(cookId, timerId, ct),
            CookTimerChange.Resume => await api.StartCookTimerAsync(cookId, timerId, null, null, null, ct),
            CookTimerChange.Reset => await api.ResetCookTimerAsync(cookId, timerId, ct),
            _ => await api.StopCookTimerAsync(cookId, timerId, ct),
        });

    [Rpc("FinishCookSession")]
    [McpServerTool(Name = "finish_cooking", Title = "Finish cooking", Destructive = true, OpenWorld = false)]
    [Description("Finishes a cook for everyone in it. Marking the meal as had and freezing portions need a parent.")]
    public async Task<string> Finish(
        [Description(Cook)] string cookId,
        [Description("Mark the planned meal as had.")] bool markHad = false,
        [Description("Portions to put in the freezer.")] int freezePortions = 0,
        [Description("How many portions each container holds; 0 if not known.")] int portionsPerContainer = 0,
        [Description("What was frozen, when it isn't the whole meal.")] string? frozenPart = null,
        [Description("How it went.")] string? note = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.FinishCookSessionAsync(cookId, markHad, freezePortions, portionsPerContainer, frozenPart ?? "", note ?? "", ct));
}
