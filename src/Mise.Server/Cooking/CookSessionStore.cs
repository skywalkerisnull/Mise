using System.Security.Claims;
using Google.Protobuf.WellKnownTypes;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Recipes;
using Mise.Server.Data;
using Mise.Server.Household;
using Mise.Server.Infrastructure;

namespace Mise.Server.Cooking;

/// <summary>
/// Reads and guards cook sessions. Every change to a session runs in one transaction that starts with
/// <see cref="BumpAsync"/>, whose row lock serialises concurrent cooks; reads re-plan through <see cref="CookPlanner"/>.
/// </summary>
public sealed class CookSessionStore(MiseDbContext db, PersonDirectory people, TimeProvider clock)
{
    public const string FinishedMessage = "This cook session has finished.";

    /// <summary>Sessions started longer ago than this leave the list (they still open by id).</summary>
    public static readonly TimeSpan ListedFor = TimeSpan.FromHours(24);

    /// <summary>A session id from a request, or NOT_FOUND.</summary>
    public static Guid ParseId(string id) => Guid.TryParse(id, out var g) ? g : throw RpcErrors.NotFound("Cook session");

    /// <summary>
    /// Bumps the version of an active session, taking its row lock until the transaction ends, and returns the new
    /// version. NOT_FOUND for no such session, FAILED_PRECONDITION for a finished one. Call inside a transaction.
    /// </summary>
    public async Task<long> BumpAsync(Guid id, CancellationToken ct)
    {
        var bumped = await db.Database
            .SqlQuery<long>($"UPDATE cook_sessions SET version = version + 1 WHERE id = {id} AND state = 1 RETURNING version AS \"Value\"")
            .ToListAsync(ct);
        if (bumped.Count == 1) return bumped[0];
        if (await db.CookSessions.AnyAsync(s => s.Id == id, ct)) throw RpcErrors.FailedPrecondition(FinishedMessage);
        throw RpcErrors.NotFound("Cook session");
    }

    /// <summary>
    /// Adds the caller to the session's cooks unless they are one already (tracked, not saved), and returns their
    /// person. Inside a transaction the caller's person must already exist: call
    /// <see cref="PersonDirectory.EnsureCallerAsync"/> before opening it, since a first sign-in opens its own.
    /// </summary>
    public async Task<PersonEntity> JoinAsync(Guid id, ClaimsPrincipal user, CancellationToken ct)
    {
        var person = await people.EnsureCallerAsync(user, ct);
        var joined = db.CookSessionCooks.Local.Any(c => c.SessionId == id && c.PersonId == person.Id)
            || await db.CookSessionCooks.AnyAsync(c => c.SessionId == id && c.PersonId == person.Id, ct);
        if (!joined) db.CookSessionCooks.Add(new CookSessionCookEntity { SessionId = id, PersonId = person.Id, JoinedAt = clock.GetUtcNow() });
        return person;
    }

    /// <summary>The session as the API returns it, its plan worked out afresh. State past the plan's counts is ignored.</summary>
    public async Task<CookSession> ContractAsync(Guid id, CancellationToken ct)
    {
        var session = await db.CookSessions.AsNoTracking()
            .Include(s => s.Cooks).Include(s => s.Steps).Include(s => s.Ticks).Include(s => s.Timers).Include(s => s.Dishes)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw RpcErrors.NotFound("Cook session");
        return (await ContractsAsync([session], ct))[0];
    }

    /// <summary>
    /// The session's plan as it stands now, worked out afresh from the current recipe: what step numbers and
    /// ingredient indexes a change is checked against. NOT_FOUND for no such session.
    /// </summary>
    public async Task<CookPlan> PlanAsync(Guid id, CancellationToken ct)
    {
        var session = await db.CookSessions.AsNoTracking().Include(s => s.Dishes).FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw RpcErrors.NotFound("Cook session");
        return Plan(session, await SourcesAsync([session], ct), clock.GetUtcNow());
    }

    /// <summary>Active sessions started in the last <see cref="ListedFor"/>, newest first.</summary>
    public async Task<IReadOnlyList<CookSession>> ListActiveAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow() - ListedFor;
        var sessions = await db.CookSessions.AsNoTracking()
            .Where(s => s.State == CookSessionEntity.Active && s.CreatedAt >= since)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id)
            .Include(s => s.Cooks).Include(s => s.Steps).Include(s => s.Ticks).Include(s => s.Timers).Include(s => s.Dishes)
            .AsSplitQuery()
            .ToListAsync(ct);
        return await ContractsAsync(sessions, ct);
    }

    private async Task<IReadOnlyList<CookSession>> ContractsAsync(IReadOnlyList<CookSessionEntity> sessions, CancellationToken ct)
    {
        var sources = await SourcesAsync(sessions, ct);
        var now = clock.GetUtcNow();
        var frozen = await WithFreezerAsync(sessions, ct);
        return sessions.Select(s =>
        {
            var contract = ToContract(s, sources, now);
            if (s.MealEntryId is { } entryId && frozen.TryGetValue(entryId, out var with) && with.FinishRecipeId == s.RecipeId) contract.WithFreezer = with.Text;
            return contract;
        }).ToList();
    }

    /// <summary>For each session's planned meal that is a freezer meal, what comes out of the freezer and the recipe that finishes it.</summary>
    private async Task<Dictionary<Guid, (Guid? FinishRecipeId, string Text)>> WithFreezerAsync(IReadOnlyList<CookSessionEntity> sessions, CancellationToken ct)
    {
        var entryIds = sessions.Where(s => s.MealEntryId is not null).Select(s => s.MealEntryId!.Value).Distinct().ToList();
        if (entryIds.Count == 0) return [];
        var rows = await db.MealEntries.AsNoTracking()
            .Where(m => entryIds.Contains(m.Id) && m.Kind == (short)MealKind.Freezer && m.FreezerBatch != null)
            .Select(m => new { m.Id, m.FreezerBatch!.FinishRecipeId, m.FreezerBatch.Name, m.FreezerBatch.Part })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.Id, r => (r.FinishRecipeId, r.Part.Length > 0 ? $"{r.Name} ({r.Part})" : r.Name));
    }

    /// <summary>Every recipe the sessions cook, with its roast guide, by id.</summary>
    private async Task<IReadOnlyDictionary<Guid, (Mise.Contracts.Recipes.V1.Recipe Recipe, RoastProfile? Profile)>> SourcesAsync(IReadOnlyList<CookSessionEntity> sessions, CancellationToken ct)
    {
        var sources = new Dictionary<Guid, (Mise.Contracts.Recipes.V1.Recipe Recipe, RoastProfile? Profile)>();
        foreach (var recipeId in sessions.SelectMany(s => s.Dishes.Select(d => d.RecipeId).Prepend(s.RecipeId)).Distinct())
        {
            // The recipe can't be missing: deleting it deletes its sessions.
            sources[recipeId] = await CookPlanSource.LoadAsync(db, recipeId, ct) ?? throw RpcErrors.NotFound("Recipe");
        }

        return sources;
    }

    private static CookPlan Plan(CookSessionEntity s, IReadOnlyDictionary<Guid, (Mise.Contracts.Recipes.V1.Recipe Recipe, RoastProfile? Profile)> sources, DateTimeOffset now)
    {
        var (recipe, profile) = sources[s.RecipeId];
        var main = new CookPlanInput(recipe, profile, s.Servings + s.ExtraToFreeze, s.WeightGrams, (Doneness)s.Doneness, s.ServeTime, s.StartTime, now,
            IngredientPicking.Load(s.Picks));
        return CookPlanner.Together(main, [.. s.Dishes.OrderBy(d => d.Position).Select(d => main with
        {
            // A roast dish cooks with the weight it started with; one with none (or whose recipe no longer asks) as before.
            Recipe = sources[d.RecipeId].Recipe, Profile = d.WeightGrams > 0 ? sources[d.RecipeId].Profile : null, Servings = d.Servings,
            WeightGrams = d.WeightGrams,
            Doneness = d.WeightGrams > 0 && sources[d.RecipeId].Profile is { } guide ? RoastCalculator.DonenessOr(guide, (Doneness)d.Doneness) : Doneness.Unspecified,
            Picks = IngredientPicking.Load(d.Picks),
        })]);
    }

    private static CookSession ToContract(CookSessionEntity s, IReadOnlyDictionary<Guid, (Mise.Contracts.Recipes.V1.Recipe Recipe, RoastProfile? Profile)> sources, DateTimeOffset now)
    {
        var recipe = sources[s.RecipeId].Recipe;
        var plan = Plan(s, sources, now);

        foreach (var step in s.Steps.Where(x => x.Number >= 1 && x.Number <= plan.Steps.Count))
        {
            var target = plan.Steps[step.Number - 1];
            target.ClaimedByPersonId = step.ClaimedBy?.ToString() ?? "";
            if (step is { DoneBy: not null } or { DoneAt: not null })
            {
                target.DoneByPersonId = step.DoneBy?.ToString() ?? "";
                if (step.DoneAt is { } doneAt) target.DoneTime = Timestamp.FromDateTimeOffset(doneAt);
            }
        }

        var contract = new CookSession
        {
            Id = s.Id.ToString(),
            RecipeId = s.RecipeId.ToString(),
            MealEntryId = s.MealEntryId?.ToString() ?? "",
            Picks = IngredientPicking.Load(s.Picks),
            Title = recipe.Title,
            State = (CookSessionState)s.State,
            Plan = plan,
            Version = s.Version,
            StartedByPersonId = s.StartedBy?.ToString() ?? "",
            CreateTime = Timestamp.FromDateTimeOffset(s.CreatedAt),
            FinishTime = s.FinishedAt is { } finished ? Timestamp.FromDateTimeOffset(finished) : null,
            Servings = s.Servings,
            ExtraToFreeze = s.ExtraToFreeze,
            MarkedCooked = s.MarkedCooked,
            FrozenBatchId = s.FrozenBatchId?.ToString() ?? "",
            Note = s.Note,
        };
        contract.Cooks.AddRange(s.Cooks.OrderBy(c => c.JoinedAt).ThenBy(c => c.PersonId)
            .Select(c => new SessionCook { PersonId = c.PersonId.ToString(), JoinTime = Timestamp.FromDateTimeOffset(c.JoinedAt) }));
        contract.TickedIngredients.AddRange(s.Ticks.Where(t => t.IngredientIndex >= 0 && t.IngredientIndex < plan.Ingredients.Count)
            .Select(t => (int)t.IngredientIndex).Order());
        contract.Timers.AddRange(s.Timers
            .Where(t => t.StepNumber is null || (t.StepNumber >= 1 && t.StepNumber <= plan.Steps.Count))
            .OrderBy(t => t.StepNumber is null).ThenBy(t => t.StepNumber).ThenBy(t => t.CreatedAt).ThenBy(t => t.Id)
            .Select(t => new CookTimer
            {
                Id = t.Id.ToString(),
                StepNumber = t.StepNumber ?? 0,
                Label = t.Label,
                DurationSeconds = t.DurationSeconds,
                // DONE is never stored: it is running past its end, worked out here for every reader alike.
                State = CookTimers.StateAt(t, now),
                EndTime = t.EndsAt is { } ends ? Timestamp.FromDateTimeOffset(ends) : null,
                RemainingSeconds = t.State == CookSessionTimerEntity.Paused ? t.RemainingSeconds : 0,
                StartedByPersonId = t.StartedBy?.ToString() ?? "",
            }));
        return contract;
    }
}
