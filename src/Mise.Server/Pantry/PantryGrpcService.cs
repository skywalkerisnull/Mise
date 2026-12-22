using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Pantry.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Mise.Server.Plans;

namespace Mise.Server.Pantry;

/// <summary>
/// Hand-written handlers behind the generated <c>PantryService</c> base. Any household member may update the
/// list, like ticking the shopping list: a child noticing the milk ran out is exactly who should say so.
/// </summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class PantryGrpcService(MiseDbContext db, TimeProvider clock) : PantryService.PantryServiceBase
{
    public override async Task<ListPantryItemsResponse> ListPantryItems(ListPantryItemsRequest request, ServerCallContext context)
    {
        var items = await db.PantryItems.AsNoTracking().OrderBy(p => p.Location).ThenBy(p => p.Key).ToListAsync(context.CancellationToken);
        var response = new ListPantryItemsResponse();
        response.Items.AddRange(items.Select(ToContract));
        return response;
    }

    public override async Task<CreatePantryItemResponse> CreatePantryItem(CreatePantryItemRequest request, ServerCallContext context)
    {
        var (name, key, location) = Validate(request.Item);
        var entity = await db.PantryItems.FirstOrDefaultAsync(p => p.Key == key && p.Location == location, context.CancellationToken);
        if (entity is null)
        {
            entity = new PantryItemEntity { Id = Guid.CreateVersion7(), Name = name, Key = key };
            db.PantryItems.Add(entity);
        }

        Apply(entity, request.Item, name, key, location);
        await db.SaveChangesAsync(context.CancellationToken);
        return new CreatePantryItemResponse { Item = ToContract(entity) };
    }

    public override async Task<UpdatePantryItemResponse> UpdatePantryItem(UpdatePantryItemRequest request, ServerCallContext context)
    {
        var (name, key, location) = Validate(request.Item);
        var id = Guid.TryParse(request.Item.Id, out var guid) ? guid : throw RpcErrors.NotFound("Pantry item");
        var entity = await db.PantryItems.FirstOrDefaultAsync(p => p.Id == id, context.CancellationToken) ?? throw RpcErrors.NotFound("Pantry item");
        if ((entity.Key != key || entity.Location != location)
            && await db.PantryItems.AnyAsync(p => p.Id != id && p.Key == key && p.Location == location, context.CancellationToken))
        {
            throw RpcErrors.Invalid("name", $"{name} is already on the list there.");
        }

        Apply(entity, request.Item, name, key, location);
        await db.SaveChangesAsync(context.CancellationToken);
        return new UpdatePantryItemResponse { Item = ToContract(entity) };
    }

    public override async Task<DeletePantryItemResponse> DeletePantryItem(DeletePantryItemRequest request, ServerCallContext context)
    {
        var id = Guid.TryParse(request.Id, out var guid) ? guid : throw RpcErrors.NotFound("Pantry item");
        if (await db.PantryItems.Where(p => p.Id == id).ExecuteDeleteAsync(context.CancellationToken) == 0) throw RpcErrors.NotFound("Pantry item");
        return new DeletePantryItemResponse();
    }

    private static (string Name, string Key, short Location) Validate(PantryItem? item)
    {
        if (item is null) throw RpcErrors.Invalid("item", "An item is required.");
        var errors = new Dictionary<string, string>();
        var name = string.Join(' ', item.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var key = ShoppingListBuilder.Key(name);
        if (key.Length == 0) errors["name"] = "Say what we have.";
        else if (name.Length > 200) errors["name"] = "Keep the name under 200 characters.";
        if (item.Location is not (PantryLocation.Unspecified or PantryLocation.Pantry or PantryLocation.Fridge or PantryLocation.Garden or PantryLocation.Freezer)) errors["location"] = "Choose pantry, fridge, freezer or garden.";
        if (item.Note.Length > 500) errors["note"] = "Keep the note under 500 characters.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);
        var location = item.Location == PantryLocation.Unspecified ? PantryLocation.Pantry : item.Location;
        return (name, key, (short)location);
    }

    private void Apply(PantryItemEntity entity, PantryItem item, string name, string key, short location)
    {
        entity.Name = name;
        entity.Key = key;
        entity.Location = location;
        entity.Note = item.Note.Trim();
        entity.InSeason = location == (short)PantryLocation.Garden && item.InSeason;
        entity.UpdatedAt = clock.GetUtcNow();
    }

    public static PantryItem ToContract(PantryItemEntity p) => new()
    {
        Id = p.Id.ToString(),
        Name = p.Name,
        Key = p.Key,
        Location = (PantryLocation)p.Location,
        Note = p.Note,
        InSeason = p.InSeason,
        UpdateTime = Timestamp.FromDateTimeOffset(p.UpdatedAt),
    };

    /// <summary>What counts as on hand: everything except garden items that aren't ready yet.</summary>
    public static IQueryable<PantryItemEntity> OnHand(MiseDbContext db) =>
        db.PantryItems.AsNoTracking().Where(p => p.Location != (short)PantryLocation.Garden || p.InSeason);

    public static string LocationName(short location) => (PantryLocation)location switch
    {
        PantryLocation.Fridge => "Fridge",
        PantryLocation.Garden => "Garden",
        PantryLocation.Freezer => "Freezer",
        _ => "Pantry",
    };
}
