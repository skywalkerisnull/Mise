namespace Mise.Server.Data;

/// <summary>
/// A household kitchen timer ("Pasta, 10 minutes"), standalone or made in a cook session. Only RUNNING (with its end),
/// PAUSED (with what's left) and DISMISSED are stored; DONE is RUNNING past its end, worked out on every read.
/// </summary>
public sealed class KitchenTimerEntity
{
    public const short Running = 1;
    public const short Paused = 2;
    public const short Dismissed = 4;

    public Guid Id { get; set; }
    public string Label { get; set; } = "";
    /// <summary>The cook session it was made in; null when standalone, or once the session is deleted.</summary>
    public Guid? CookSessionId { get; set; }
    /// <summary>Its full length, including time added.</summary>
    public int DurationSeconds { get; set; }
    /// <summary>1 running, 2 paused, 4 dismissed.</summary>
    public short State { get; set; }
    /// <summary>When it was last started or resumed.</summary>
    public DateTimeOffset StartedAt { get; set; }
    /// <summary>When it ends; set while running (and kept once done), null while paused or dismissed.</summary>
    public DateTimeOffset? EndsAt { get; set; }
    /// <summary>Seconds left while paused; 0 otherwise.</summary>
    public int PausedRemainingSeconds { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>When it last changed: the household's timers' stamp is the latest of these.</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}
