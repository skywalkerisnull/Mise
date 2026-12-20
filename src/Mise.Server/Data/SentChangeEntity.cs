namespace Mise.Server.Data;

/// <summary>A change a phone made offline and has sent since (ADR-0007): remembered so sending it twice does it once.</summary>
public sealed class SentChangeEntity
{
    /// <summary>The id the phone gave it.</summary>
    public Guid Id { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}
