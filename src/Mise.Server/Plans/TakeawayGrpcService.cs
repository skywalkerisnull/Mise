using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Npgsql;

namespace Mise.Server.Plans;

/// <summary>Hand-written handlers behind the generated <c>TakeawayService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class TakeawayGrpcService(MiseDbContext db, TimeProvider clock, IConfiguration configuration) : TakeawayService.TakeawayServiceBase
{
    private const short Takeaway = (short)MealKind.Takeaway;
    private const short Planned = (short)MealEntryStatus.Planned;

    public override async Task<ListTakeawayPlacesResponse> ListTakeawayPlaces(ListTakeawayPlacesRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var places = await db.TakeawayPlaces.AsNoTracking().ToListAsync(ct);
        var orders = await OrdersAsync(null, ct);
        var response = new ListTakeawayPlacesResponse();
        response.Places.AddRange(places
            .Select(p => ToContract(p, orders.GetValueOrDefault(p.Id)))
            .OrderByDescending(p => p.OrderCount)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase));
        return response;
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateTakeawayPlaceResponse> CreateTakeawayPlace(CreateTakeawayPlaceRequest request, ServerCallContext context)
    {
        var input = request.Place ?? throw RpcErrors.Invalid("place", "A place is required.");
        var now = clock.GetUtcNow();
        var entity = new TakeawayPlaceEntity { Id = Guid.CreateVersion7(), Name = "", NameKey = "", CreatedAt = now };
        await ApplyAsync(entity, input, context.CancellationToken);
        db.TakeawayPlaces.Add(entity);
        await SaveAsync(entity.Name, context.CancellationToken);
        return new CreateTakeawayPlaceResponse { Place = ToContract(entity, default) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UpdateTakeawayPlaceResponse> UpdateTakeawayPlace(UpdateTakeawayPlaceRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var input = request.Place ?? throw RpcErrors.Invalid("place", "A place is required.");
        var id = Guid.TryParse(input.Id, out var guid) ? guid : throw RpcErrors.NotFound("Takeaway place");
        var entity = await db.TakeawayPlaces.FirstOrDefaultAsync(p => p.Id == id, ct) ?? throw RpcErrors.NotFound("Takeaway place");
        await ApplyAsync(entity, input, ct);
        await SaveAsync(entity.Name, ct);
        var orders = await OrdersAsync(entity.Id, ct);
        return new UpdateTakeawayPlaceResponse { Place = ToContract(entity, orders.GetValueOrDefault(entity.Id)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteTakeawayPlaceResponse> DeleteTakeawayPlace(DeleteTakeawayPlaceRequest request, ServerCallContext context)
    {
        var id = Guid.TryParse(request.Id, out var guid) ? guid : throw RpcErrors.NotFound("Takeaway place");
        // Planned nights keep their title snapshot; the foreign key sets their takeaway_place_id to null.
        if (await db.TakeawayPlaces.Where(p => p.Id == id).ExecuteDeleteAsync(context.CancellationToken) == 0)
        {
            throw RpcErrors.NotFound("Takeaway place");
        }

        return new DeleteTakeawayPlaceResponse();
    }

    private async Task ApplyAsync(TakeawayPlaceEntity entity, TakeawayPlace input, CancellationToken ct)
    {
        var errors = TakeawayRules.Validate(input);
        var name = input.Name.Trim();
        var key = TakeawayRules.NameKey(name);
        if (!errors.ContainsKey("name") && await db.TakeawayPlaces.AnyAsync(p => p.NameKey == key && p.Id != entity.Id, ct))
        {
            errors["name"] = Duplicate(name);
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        entity.Name = name;
        entity.NameKey = key;
        entity.MenuUrl = input.MenuUrl.Trim();
        entity.Note = input.Note.Trim();
        entity.UpdatedAt = clock.GetUtcNow();
    }

    /// <summary>Saves, turning a lost race on the unique name into the same error as the check before it.</summary>
    private async Task SaveAsync(string name, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw RpcErrors.Invalid("name", Duplicate(name));
        }
    }

    private static string Duplicate(string name) => $"You already have a place called {name}.";

    /// <summary>Planned takeaway nights on or before today, per place: how many, and the latest.</summary>
    private async Task<Dictionary<Guid, (int Count, DateOnly Last)>> OrdersAsync(Guid? placeId, CancellationToken ct)
    {
        var today = Weeks.Today(clock, configuration);
        var rows = await db.MealEntries.AsNoTracking()
            .Where(m => m.Kind == Takeaway && m.Status == Planned && m.Date <= today && m.TakeawayPlaceId != null)
            .Where(m => placeId == null || m.TakeawayPlaceId == placeId)
            .GroupBy(m => m.TakeawayPlaceId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count(), Last = g.Max(m => m.Date) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => (r.Count, r.Last));
    }

    private static TakeawayPlace ToContract(TakeawayPlaceEntity p, (int Count, DateOnly Last) orders) => new()
    {
        Id = p.Id.ToString(),
        Name = p.Name,
        MenuUrl = p.MenuUrl,
        Note = p.Note,
        OrderCount = orders.Count,
        LastOrdered = orders.Count > 0 ? Weeks.ToText(orders.Last) : "",
        CreateTime = Timestamp.FromDateTimeOffset(p.CreatedAt),
    };
}
