using Mise.Contracts.Cooking.V1;
using Mise.Server.Data;

namespace Mise.Server.Cooking;

/// <summary>
/// A shared timer's state transitions (pure). Only RUNNING (with an end time), PAUSED (with what's left) and STOPPED
/// are stored; DONE is RUNNING past its end, worked out on every read so every screen agrees.
/// </summary>
public static class CookTimers
{
    /// <summary>Where the timer is up to at <paramref name="now"/>: RUNNING at or past its end is DONE.</summary>
    public static CookTimerState StateAt(CookSessionTimerEntity t, DateTimeOffset now) => t.State switch
    {
        CookSessionTimerEntity.Running when t.EndsAt is { } ends && ends <= now => CookTimerState.Done,
        CookSessionTimerEntity.Running => CookTimerState.Running,
        CookSessionTimerEntity.Paused => CookTimerState.Paused,
        _ => CookTimerState.Stopped,
    };

    /// <summary>
    /// Starts the timer: a paused one resumes with what it had left, a stopped or done one restarts from its full
    /// length, and a running one is left alone.
    /// </summary>
    public static void Start(CookSessionTimerEntity t, DateTimeOffset now)
    {
        switch (StateAt(t, now))
        {
            case CookTimerState.Running:
                return;
            case CookTimerState.Paused:
                Run(t, now, t.RemainingSeconds);
                return;
            default:
                Run(t, now, t.DurationSeconds);
                return;
        }
    }

    /// <summary>Pauses a running timer, keeping what's left (rounded up to the second). A done timer is stopped instead.</summary>
    public static void Pause(CookSessionTimerEntity t, DateTimeOffset now)
    {
        switch (StateAt(t, now))
        {
            case CookTimerState.Running:
                t.RemainingSeconds = Left(t, now);
                t.EndsAt = null;
                t.State = CookSessionTimerEntity.Paused;
                return;
            case CookTimerState.Done:
                Stop(t);
                return;
        }
    }

    /// <summary>Stops the timer and silences its alarm; starting it again restarts it from its full length.</summary>
    public static void Stop(CookSessionTimerEntity t)
    {
        t.State = CookSessionTimerEntity.Stopped;
        t.EndsAt = null;
        t.RemainingSeconds = 0;
    }

    /// <summary>Whole seconds left (rounded up): counting down while running, what's kept while paused, 0 otherwise.</summary>
    public static int RemainingSeconds(CookSessionTimerEntity t, DateTimeOffset now) => StateAt(t, now) switch
    {
        CookTimerState.Running => Left(t, now),
        CookTimerState.Paused => t.RemainingSeconds,
        _ => 0,
    };

    private static void Run(CookSessionTimerEntity t, DateTimeOffset now, int seconds)
    {
        t.State = CookSessionTimerEntity.Running;
        t.EndsAt = now.AddSeconds(seconds);
        t.RemainingSeconds = 0;
    }

    private static int Left(CookSessionTimerEntity t, DateTimeOffset now) =>
        Math.Max(0, (int)Math.Ceiling((t.EndsAt!.Value - now).TotalSeconds));
}
