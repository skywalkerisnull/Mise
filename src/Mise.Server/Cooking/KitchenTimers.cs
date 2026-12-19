using Mise.Contracts.Cooking.V1;
using Mise.Server.Data;

namespace Mise.Server.Cooking;

/// <summary>What a kitchen timer change did: changed it, found nothing to change, or was refused.</summary>
public enum KitchenTimerChange { Changed, Unchanged, Finished, Dismissed, TooLong }

/// <summary>
/// A kitchen timer's state transitions (pure). Only RUNNING (with its end), PAUSED (with what's left) and DISMISSED are
/// stored; DONE is RUNNING at or past its end, worked out on every read, so a timer that ran out with no screen open
/// reads as done everywhere.
/// </summary>
public static class KitchenTimers
{
    /// <summary>A timer runs for at most a day in all, time added included.</summary>
    public const int MaxSeconds = 86_400;

    /// <summary>A done timer drops off the list this long after it ended.</summary>
    public static readonly TimeSpan DoneListedFor = TimeSpan.FromHours(12);

    /// <summary>A new timer, running from <paramref name="now"/>.</summary>
    public static KitchenTimerEntity Create(string label, int seconds, Guid? cookSessionId, Guid? createdBy, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        Label = label,
        CookSessionId = cookSessionId,
        DurationSeconds = seconds,
        State = KitchenTimerEntity.Running,
        StartedAt = now,
        EndsAt = now.AddSeconds(seconds),
        CreatedBy = createdBy,
        CreatedAt = now,
        UpdatedAt = now,
    };

    /// <summary>Where it is up to at <paramref name="now"/>: RUNNING at or past its end is DONE.</summary>
    public static KitchenTimerState StateAt(KitchenTimerEntity t, DateTimeOffset now) => t.State switch
    {
        KitchenTimerEntity.Running when t.EndsAt is { } ends && ends <= now => KitchenTimerState.Done,
        KitchenTimerEntity.Running => KitchenTimerState.Running,
        KitchenTimerEntity.Paused => KitchenTimerState.Paused,
        _ => KitchenTimerState.Dismissed,
    };

    /// <summary>Whole seconds left (rounded up): counting down while running, what's kept while paused, 0 otherwise.</summary>
    public static int RemainingSeconds(KitchenTimerEntity t, DateTimeOffset now) => StateAt(t, now) switch
    {
        KitchenTimerState.Running => Left(t, now),
        KitchenTimerState.Paused => t.PausedRemainingSeconds,
        _ => 0,
    };

    /// <summary>Pauses a running timer, keeping what's left.</summary>
    public static KitchenTimerChange Pause(KitchenTimerEntity t, DateTimeOffset now)
    {
        switch (StateAt(t, now))
        {
            case KitchenTimerState.Running:
                t.PausedRemainingSeconds = Left(t, now);
                t.EndsAt = null;
                t.State = KitchenTimerEntity.Paused;
                t.UpdatedAt = now;
                return KitchenTimerChange.Changed;
            case KitchenTimerState.Paused:
                return KitchenTimerChange.Unchanged;
            default:
                return Refused(t, now);
        }
    }

    /// <summary>Resumes a paused timer from what it had left.</summary>
    public static KitchenTimerChange Resume(KitchenTimerEntity t, DateTimeOffset now)
    {
        switch (StateAt(t, now))
        {
            case KitchenTimerState.Paused:
                Run(t, now, t.PausedRemainingSeconds);
                return KitchenTimerChange.Changed;
            case KitchenTimerState.Running:
                return KitchenTimerChange.Unchanged;
            default:
                return Refused(t, now);
        }
    }

    /// <summary>
    /// "+1 min": a running timer ends later, a paused one has more left, a done one runs again for the time added from
    /// now. Refused past <see cref="MaxSeconds"/> in all, or once dismissed.
    /// </summary>
    public static KitchenTimerChange AddTime(KitchenTimerEntity t, int seconds, DateTimeOffset now)
    {
        var state = StateAt(t, now);
        if (state == KitchenTimerState.Dismissed) return KitchenTimerChange.Dismissed;
        if ((long)t.DurationSeconds + seconds > MaxSeconds) return KitchenTimerChange.TooLong;

        t.DurationSeconds += seconds;
        switch (state)
        {
            case KitchenTimerState.Running:
                t.EndsAt = t.EndsAt!.Value.AddSeconds(seconds);
                t.UpdatedAt = now;
                break;
            case KitchenTimerState.Paused:
                t.PausedRemainingSeconds += seconds;
                t.UpdatedAt = now;
                break;
            default:
                Run(t, now, seconds);
                break;
        }

        return KitchenTimerChange.Changed;
    }

    /// <summary>Dismisses it, whatever it is up to, silencing its alarm.</summary>
    public static KitchenTimerChange Dismiss(KitchenTimerEntity t, DateTimeOffset now)
    {
        if (t.State == KitchenTimerEntity.Dismissed) return KitchenTimerChange.Unchanged;
        t.State = KitchenTimerEntity.Dismissed;
        t.EndsAt = null;
        t.PausedRemainingSeconds = 0;
        t.UpdatedAt = now;
        return KitchenTimerChange.Changed;
    }

    /// <summary>Listed: running, paused, or done within <see cref="DoneListedFor"/> of its end.</summary>
    public static bool IsListed(KitchenTimerEntity t, DateTimeOffset now) => StateAt(t, now) switch
    {
        KitchenTimerState.Running or KitchenTimerState.Paused => true,
        KitchenTimerState.Done => now - t.EndsAt!.Value <= DoneListedFor,
        _ => false,
    };

    /// <summary>The order screens show them in: done first (longest ringing first), then running soonest to end, then
    /// paused least left; ties oldest first.</summary>
    public static IReadOnlyList<KitchenTimerEntity> Order(IEnumerable<KitchenTimerEntity> timers, DateTimeOffset now) =>
        timers
            .OrderBy(t => StateAt(t, now) switch { KitchenTimerState.Done => 0, KitchenTimerState.Running => 1, _ => 2 })
            .ThenBy(t => t.EndsAt ?? DateTimeOffset.MaxValue)
            .ThenBy(t => t.PausedRemainingSeconds)
            .ThenBy(t => t.CreatedAt)
            .ToList();

    /// <summary>The clock to microseconds, PostgreSQL's precision, so a timer reads back exactly as it was written.</summary>
    public static DateTimeOffset ToMicroseconds(DateTimeOffset at) => new(at.UtcTicks - at.UtcTicks % 10, TimeSpan.Zero);

    /// <summary>A change time as the stamp <c>timersChanged</c> carries: microseconds since 1970 (PostgreSQL's precision).</summary>
    public static long Stamp(DateTimeOffset at) => (at.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10;

    private static KitchenTimerChange Refused(KitchenTimerEntity t, DateTimeOffset now) =>
        StateAt(t, now) == KitchenTimerState.Dismissed ? KitchenTimerChange.Dismissed : KitchenTimerChange.Finished;

    private static void Run(KitchenTimerEntity t, DateTimeOffset now, int seconds)
    {
        t.State = KitchenTimerEntity.Running;
        t.StartedAt = now;
        t.EndsAt = now.AddSeconds(seconds);
        t.PausedRemainingSeconds = 0;
        t.UpdatedAt = now;
    }

    private static int Left(KitchenTimerEntity t, DateTimeOffset now) =>
        Math.Max(0, (int)Math.Ceiling((t.EndsAt!.Value - now).TotalSeconds));
}
