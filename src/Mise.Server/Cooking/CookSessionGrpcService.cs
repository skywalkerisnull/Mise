using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Household;
using Mise.Server.Infrastructure;
using Mise.Server.Plans;
using Npgsql;

namespace Mise.Server.Cooking;

/// <summary>
/// Hand-written handlers behind the generated <c>CookSessionService</c> base. Any member may start, join and act on
/// a session; marking the meal cooked and freezing on finish are re-checked as parent-only (Task 4).
/// </summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class CookSessionGrpcService(MiseDbContext db, CookSessionStore store, PersonDirectory people, MealServings servings,
    TimeProvider clock) : CookSessionService.CookSessionServiceBase
{
    private const int MaxCooks = 20;
    private const string ActiveEntryIndex = "ux_cook_sessions_active_entry";

    public override async Task<StartCookSessionResponse> StartCookSession(StartCookSessionRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var user = context.GetHttpContext().User;
        var me = await people.EnsureCallerAsync(user, ct);

        if (request.RecipeId.Length == 0 && request.MealEntryId.Length == 0) throw RpcErrors.Invalid("recipe_id", "Choose a recipe to cook.");
        Guid? recipeId = request.RecipeId.Length == 0 ? null
            : Guid.TryParse(request.RecipeId, out var r) ? r : throw RpcErrors.NotFound("Recipe");

        MealEntryEntity? entry = null;
        if (request.MealEntryId.Length > 0)
        {
            var entryId = Guid.TryParse(request.MealEntryId, out var e) ? e : throw RpcErrors.NotFound("Meal");
            entry = await db.MealEntries.AsNoTracking().Include(m => m.Eaters).FirstOrDefaultAsync(m => m.Id == entryId, ct)
                ?? throw RpcErrors.NotFound("Meal");
            if (recipeId is { } given && entry.RecipeId != given) throw RpcErrors.Invalid("meal_entry_id", "That meal isn't this recipe.");
            if (entry is not { Status: (short)MealEntryStatus.Planned, Kind: (short)MealKind.Recipe, Cooked: false, RecipeId: not null })
                throw RpcErrors.FailedPrecondition("Only a planned recipe meal that isn't cooked yet can be cooked.");
            recipeId = entry.RecipeId;
        }

        var id = recipeId!.Value;
        var (recipe, profile) = await CookPlanSource.LoadAsync(db, id, ct) ?? throw RpcErrors.NotFound("Recipe");

        // 0 servings: the meal's (when anyone is eating it), else the recipe's. Unset extra: the meal's, else none.
        var eating = request.Servings;
        if (eating == 0 && entry is not null) eating = MealServings.ServingsOf(entry, (await servings.ResolveAsync([entry], ct))[entry.Id]);
        if (eating <= 0 && request.Servings == 0) eating = recipe.Servings;
        var extra = request.HasExtraToFreeze ? request.ExtraToFreeze : entry?.ExtraToFreeze ?? 0;

        var now = clock.GetUtcNow();
        DateTimeOffset? serve = request.ServeTime?.ToDateTimeOffset();
        DateTimeOffset? start = request.StartTime?.ToDateTimeOffset();
        var input = new CookPlanInput(recipe, profile, eating + extra, request.WeightGrams, request.Doneness, serve, start, now);
        var errors = CookPlanner.Validate(input);
        if (eating is < 1 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (extra is < 0 or > 100) errors["extra_to_freeze"] = "Freeze between 0 and 100 extra portions.";
        var cooks = await CooksAsync(request.CookPersonIds, me.Id, ct);
        if (cooks is null) errors["cook_person_ids"] = "Choose cooks from the household.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        if (entry is not null && await StarterOfActiveAsync(entry.Id, ct) is { } starter)
            throw RpcErrors.FailedPrecondition($"{starter} is already cooking this: join in from the Cook tab.");

        var session = new CookSessionEntity
        {
            Id = Guid.CreateVersion7(),
            RecipeId = id,
            MealEntryId = entry?.Id,
            Servings = eating,
            ExtraToFreeze = extra,
            WeightGrams = CookPlanner.NeedsWeight(recipe) ? request.WeightGrams : 0,
            Doneness = (short)request.Doneness,
            ServeTime = serve,
            // "Start now" stores the moment, so every read lays the plan on the same clock.
            StartTime = serve is null && start is null ? now : start,
            State = CookSessionEntity.Active,
            Version = 1,
            StartedBy = me.Id,
            CreatedAt = now,
        };
        // Joined in the order given, the starter first; a microsecond apart so the order survives the round trip.
        session.Cooks.AddRange(cooks!.Select((person, i) => new CookSessionCookEntity
        {
            SessionId = session.Id, PersonId = person, JoinedAt = now.AddTicks(i * TimeSpan.TicksPerMicrosecond),
        }));
        db.CookSessions.Add(session);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ActiveEntryIndex })
        {
            // Someone else started this meal a moment ago.
            db.ChangeTracker.Clear();
            var winner = await StarterOfActiveAsync(entry!.Id, ct) ?? "Someone";
            throw RpcErrors.FailedPrecondition($"{winner} is already cooking this: join in from the Cook tab.");
        }

        return new StartCookSessionResponse { Session = await store.ContractAsync(session.Id, ct) };
    }

    public override async Task<GetCookSessionResponse> GetCookSession(GetCookSessionRequest request, ServerCallContext context) =>
        new() { Session = await store.ContractAsync(CookSessionStore.ParseId(request.Id), context.CancellationToken) };

    public override async Task<ListCookSessionsResponse> ListCookSessions(ListCookSessionsRequest request, ServerCallContext context)
    {
        var response = new ListCookSessionsResponse();
        response.Sessions.AddRange(await store.ListActiveAsync(context.CancellationToken));
        return response;
    }

    public override async Task<JoinCookSessionResponse> JoinCookSession(JoinCookSessionRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = CookSessionStore.ParseId(request.Id);
        var user = context.GetHttpContext().User;
        var me = await people.EnsureCallerAsync(user, ct);

        // Joining twice changes nothing, so it doesn't bump the version either.
        if (!await db.CookSessionCooks.AnyAsync(c => c.SessionId == id && c.PersonId == me.Id, ct))
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await store.BumpAsync(id, ct);
            await store.JoinAsync(id, user, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        else if (!await db.CookSessions.AnyAsync(s => s.Id == id && s.State == CookSessionEntity.Active, ct))
        {
            throw RpcErrors.FailedPrecondition(CookSessionStore.FinishedMessage);
        }

        return new JoinCookSessionResponse { Session = await store.ContractAsync(id, ct) };
    }

    /// <summary>The cooks to add, the starter first then the chosen in order; null when one isn't a person here (or too many).</summary>
    private async Task<List<Guid>?> CooksAsync(IReadOnlyCollection<string> requested, Guid starter, CancellationToken ct)
    {
        if (requested.Count > MaxCooks) return null;
        var ids = new List<Guid> { starter };
        foreach (var text in requested)
        {
            if (!Guid.TryParse(text, out var id)) return null;
            if (!ids.Contains(id)) ids.Add(id);
        }

        var known = await db.People.Where(p => ids.Contains(p.Id)).CountAsync(ct);
        return known == ids.Count ? ids : null;
    }

    /// <summary>The name of whoever started the meal's active session, or null when it has none.</summary>
    private async Task<string?> StarterOfActiveAsync(Guid entryId, CancellationToken ct)
    {
        var active = await db.CookSessions.AsNoTracking()
            .Where(s => s.MealEntryId == entryId && s.State == CookSessionEntity.Active)
            .Select(s => new { s.StartedBy })
            .FirstOrDefaultAsync(ct);
        if (active is null) return null;
        var name = active.StartedBy is { } by ? await db.People.Where(p => p.Id == by).Select(p => p.Name).FirstOrDefaultAsync(ct) : null;
        return name ?? "Someone";
    }
}
