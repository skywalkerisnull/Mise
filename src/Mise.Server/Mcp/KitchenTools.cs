using System.ComponentModel;
using Mise.Contracts.Pantry.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>What's in the house (pantry, fridge, garden, freezer), roasting guides and the kitchen's timers.</summary>
[McpServerToolType]
internal sealed class KitchenTools(MiseApiClient api, TimeProvider clock, IConfiguration configuration)
{
    [McpServerTool(Name = "list_pantry", Title = "What we have", ReadOnly = true, OpenWorld = false)]
    [Description("What's in the pantry and fridge and growing in the garden. There are no amounts, only what's there; garden items count only while inSeason.")]
    public async Task<string> Pantry(CancellationToken ct) => McpJson.Of(("items", await api.ListPantryItemsAsync(ct)));

    [McpServerTool(Name = "add_pantry_item", Title = "We have this", Destructive = false, OpenWorld = false)]
    [Description("Adds something we have. The shopping list then ticks it off by itself.")]
    public async Task<string> AddPantry(string name, Place place = Place.Pantry, string? note = null, [Description("For the garden: whether it can be picked now.")] bool inSeason = true, CancellationToken ct = default) =>
        McpJson.Of(await api.CreatePantryItemAsync(new PantryItem
        {
            Name = name,
            Note = note ?? "",
            InSeason = inSeason,
            Location = place switch { Place.Fridge => PantryLocation.Fridge, Place.Garden => PantryLocation.Garden, _ => PantryLocation.Pantry },
        }, ct));

    [McpServerTool(Name = "remove_pantry_item", Title = "We've run out", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Takes something we've run out of off the list.")]
    public async Task<string> RemovePantry([Description("From list_pantry.")] string itemId, CancellationToken ct)
    {
        await api.DeletePantryItemAsync(itemId, ct);
        return "Removed.";
    }

    [McpServerTool(Name = "list_freezer", Title = "The freezer", ReadOnly = true, OpenWorld = false)]
    [Description("Pre-made meals in the freezer: portions left, when frozen, which part of the meal it is. stale means over three months old: use it soon.")]
    public async Task<string> Freezer(CancellationToken ct) => McpJson.Of(("batches", await api.ListFreezerBatchesAsync(ct: ct)));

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
        CancellationToken ct = default) =>
        McpJson.Of(await api.CreateFreezerBatchAsync(new FreezerBatch
        {
            Name = name, Portions = portions, PortionsPerContainer = portionsPerContainer, Part = part ?? "", RecipeId = recipeId ?? "", Note = note ?? "",
            FrozenOn = frozenOn ?? Weeks.ToText(Weeks.Today(clock, configuration)),
        }, ct));

    [McpServerTool(Name = "set_freezer_portions", Title = "Portions left", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Corrects how many portions of a batch are left. Planning a freezer meal already takes its portions.")]
    public async Task<string> Portions([Description("From list_freezer.")] string batchId, [Description("How many are left; 0 when it's gone.")] int portions, CancellationToken ct)
    {
        var batch = (await api.ListFreezerBatchesAsync(includeEmpty: true, ct)).FirstOrDefault(b => b.Id == batchId) ?? throw new McpException("Not found: check the id with list_freezer.");
        batch.Portions = portions;
        return McpJson.Of(await api.UpdateFreezerBatchAsync(batch, ct));
    }

    [McpServerTool(Name = "list_roast_guides", Title = "Roasting guides", ReadOnly = true, OpenWorld = false)]
    [Description("Oven and core temperatures, minutes per kilo and resting times for roasts.")]
    public async Task<string> Roasts(CancellationToken ct) => McpJson.Of(("guides", await api.ListRoastProfilesAsync(ct)));

    [McpServerTool(Name = "list_kitchen_timers", Title = "Kitchen timers", ReadOnly = true, OpenWorld = false)]
    [Description("The timers running in the kitchen and any that have gone off.")]
    public async Task<string> Timers(CancellationToken ct) => McpJson.Of(await api.ListKitchenTimersAsync(ct));

    [McpServerTool(Name = "start_kitchen_timer", Title = "Start a timer", Destructive = false, OpenWorld = false)]
    [Description("Starts a timer everyone sees in Mise. It chimes on a phone or laptop that has Mise open.")]
    public async Task<string> StartTimer([Description("What it's for, e.g. \"Pasta\".")] string label, double minutes, CancellationToken ct) =>
        McpJson.Of(await api.CreateKitchenTimerAsync(label, (int)Math.Round(minutes * 60), null, ct));

    [McpServerTool(Name = "dismiss_kitchen_timer", Title = "Stop a timer", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stops and removes a timer.")]
    public async Task<string> StopTimer([Description("From list_kitchen_timers.")] string timerId, CancellationToken ct) => McpJson.Of(await api.DismissKitchenTimerAsync(timerId, ct));
}
