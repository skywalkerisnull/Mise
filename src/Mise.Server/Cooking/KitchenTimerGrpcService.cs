using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Cooking.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Household;
using Mise.Server.Infrastructure;

namespace Mise.Server.Cooking;

/// <summary>
/// Hand-written handlers behind the generated <c>KitchenTimerService</c> base: the household's free-form timers. Any
/// member, parent or child, may manage any timer. Each change locks the timer's row, so two screens pressing "+1 min"
/// at once add two minutes, and is announced on the hub once committed (ADR-0004 D6).
/// </summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class KitchenTimerGrpcService(MiseDbContext db, PersonDirectory people, CookSessionNotifier notifier, TimeProvider clock)
    : KitchenTimerService.KitchenTimerServiceBase
{
    private const int MaxLabel = 40;
    private const int MaxListed = 50;
    private const int MaxAdd = 3600;

    public override async Task<CreateKitchenTimerResponse> CreateKitchenTimer(CreateKitchenTimerRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, ct);

        var label = request.Label.Trim();
        var errors = new Dictionary<string, string>();
        if (label.Length is 0 or > MaxLabel) errors["label"] = $"Name the timer (up to {MaxLabel} characters).";
        if (request.DurationSeconds is < 1 or > KitchenTimers.MaxSeconds) errors["duration_seconds"] = "Give the timer between 1 second and 24 hours.";
        Guid? sessionId = null;
        if (request.CookSessionId.Length > 0)
        {
            if (Guid.TryParse(request.CookSessionId, out var s) && await db.CookSessions.AnyAsync(x => x.Id == s, ct)) sessionId = s;
            else errors["cook_session_id"] = "No such cook session.";
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var now = Now();
        var since = now - KitchenTimers.DoneListedFor;
        var listed = await db.KitchenTimers.CountAsync(t => t.State != KitchenTimerEntity.Dismissed && (t.EndsAt == null || t.EndsAt > since), ct);
        if (listed >= MaxListed) throw RpcErrors.FailedPrecondition($"That's {MaxListed} timers already: dismiss one first.");

        var timer = KitchenTimers.Create(label, request.DurationSeconds, sessionId, me.Id, now);
        db.KitchenTimers.Add(timer);
        await db.SaveChangesAsync(ct);
        await notifier.TimersChangedAsync(timer.CookSessionId, KitchenTimers.Stamp(timer.UpdatedAt));
        return new CreateKitchenTimerResponse { Timer = ToContract(timer, now) };
    }

    public override async Task<ListKitchenTimersResponse> ListKitchenTimers(ListKitchenTimersRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var now = Now();
        var since = now - KitchenTimers.DoneListedFor;
        var stored = await db.KitchenTimers.AsNoTracking()
            .Where(t => t.State != KitchenTimerEntity.Dismissed && (t.EndsAt == null || t.EndsAt > since))
            .ToListAsync(ct);
        var latest = await db.KitchenTimers.MaxAsync(t => (DateTimeOffset?)t.UpdatedAt, ct);

        var response = new ListKitchenTimersResponse { Now = Timestamp.FromDateTimeOffset(now), Stamp = latest is { } at ? KitchenTimers.Stamp(at) : 0 };
        response.Timers.AddRange(KitchenTimers.Order(stored.Where(t => KitchenTimers.IsListed(t, now)), now).Select(t => ToContract(t, now)));
        return response;
    }

    public override async Task<PauseKitchenTimerResponse> PauseKitchenTimer(PauseKitchenTimerRequest request, ServerCallContext context) =>
        new() { Timer = await ChangeAsync(request.Id, context, KitchenTimers.Pause) };

    public override async Task<ResumeKitchenTimerResponse> ResumeKitchenTimer(ResumeKitchenTimerRequest request, ServerCallContext context) =>
        new() { Timer = await ChangeAsync(request.Id, context, KitchenTimers.Resume) };

    public override async Task<AddKitchenTimerTimeResponse> AddKitchenTimerTime(AddKitchenTimerTimeRequest request, ServerCallContext context)
    {
        var seconds = request.Seconds == 0 ? 60 : request.Seconds;
        if (seconds is < 1 or > MaxAdd) throw RpcErrors.Invalid("seconds", $"Add between 1 and {MaxAdd} seconds.");
        return new() { Timer = await ChangeAsync(request.Id, context, (t, now) => KitchenTimers.AddTime(t, seconds, now)) };
    }

    public override async Task<DismissKitchenTimerResponse> DismissKitchenTimer(DismissKitchenTimerRequest request, ServerCallContext context) =>
        new() { Timer = await ChangeAsync(request.Id, context, KitchenTimers.Dismiss) };

    /// <summary>
    /// One change to one timer, under its row lock; refusals become FAILED_PRECONDITION or INVALID_ARGUMENT and change
    /// nothing. A change that changed something is announced after it commits.
    /// </summary>
    private async Task<KitchenTimer> ChangeAsync(string timerId, ServerCallContext context, Func<KitchenTimerEntity, DateTimeOffset, KitchenTimerChange> change)
    {
        var ct = context.CancellationToken;
        if (!Guid.TryParse(timerId, out var id)) throw RpcErrors.NotFound("Timer");
        await people.EnsureCallerAsync(context.GetHttpContext().User, ct);

        KitchenTimerEntity timer;
        KitchenTimerChange outcome;
        DateTimeOffset now;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            timer = await db.KitchenTimers.FromSql($"SELECT * FROM kitchen_timers WHERE id = {id} FOR UPDATE").SingleOrDefaultAsync(ct)
                ?? throw RpcErrors.NotFound("Timer");
            now = Now();
            outcome = change(timer, now);
            switch (outcome)
            {
                case KitchenTimerChange.Finished:
                    throw RpcErrors.FailedPrecondition($"{timer.Label} has finished.");
                case KitchenTimerChange.Dismissed:
                    throw RpcErrors.FailedPrecondition($"{timer.Label} has been dismissed.");
                case KitchenTimerChange.TooLong:
                    throw RpcErrors.Invalid("seconds", "A timer can run for at most 24 hours.");
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (outcome == KitchenTimerChange.Changed) await notifier.TimersChangedAsync(timer.CookSessionId, KitchenTimers.Stamp(timer.UpdatedAt));
        return ToContract(timer, now);
    }

    private DateTimeOffset Now() => KitchenTimers.ToMicroseconds(clock.GetUtcNow());

    private static KitchenTimer ToContract(KitchenTimerEntity t, DateTimeOffset now) => new()
    {
        Id = t.Id.ToString(),
        Label = t.Label,
        CookSessionId = t.CookSessionId?.ToString() ?? "",
        DurationSeconds = t.DurationSeconds,
        StartedAt = Timestamp.FromDateTimeOffset(t.StartedAt),
        PausedRemainingSeconds = t.State == KitchenTimerEntity.Paused ? t.PausedRemainingSeconds : 0,
        EndsAt = t.EndsAt is { } ends ? Timestamp.FromDateTimeOffset(ends) : null,
        State = KitchenTimers.StateAt(t, now),
        CreatedByPersonId = t.CreatedBy?.ToString() ?? "",
        CreateTime = Timestamp.FromDateTimeOffset(t.CreatedAt),
        UpdateTime = Timestamp.FromDateTimeOffset(t.UpdatedAt),
    };
}
