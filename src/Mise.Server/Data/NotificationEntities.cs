namespace Mise.Server.Data;

/// <summary>Someone named as cooking a planned meal: start-by and thaw reminders go to them.</summary>
public sealed class MealEntryCookEntity
{
    public Guid EntryId { get; set; }
    public Guid PersonId { get; set; }
}

/// <summary>A browser's push subscription: one of a person's devices.</summary>
public sealed class PushSubscriptionEntity
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    /// <summary>Where the push service takes messages for it: https, a public host. Unique.</summary>
    public required string Endpoint { get; set; }
    /// <summary>The browser's P-256 public key, base64url.</summary>
    public required string P256dh { get; set; }
    /// <summary>The browser's auth secret, base64url.</summary>
    public required string Auth { get; set; }
    public string Label { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSentAt { get; set; }
    /// <summary>Sends in a row that failed (not counting gone, which removes it); reset by one that works.</summary>
    public int Failures { get; set; }
}

/// <summary>A person's own setting for one kind of notification; a kind with no row follows its default.</summary>
public sealed class NotificationPreferenceEntity
{
    public Guid PersonId { get; set; }
    /// <summary>The kind's id (<c>NotificationKinds</c>).</summary>
    public required string Kind { get; set; }
    public bool Enabled { get; set; }
    /// <summary>For a kind with a lead time (thaw): days before the meal; null for the default.</summary>
    public short? LeadDays { get; set; }
    /// <summary>For a kind with a lead time (thaw): the time of day; null for the default.</summary>
    public TimeOnly? LeadTime { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// A notification that has been sent (or claimed for sending): one row per person, kind, subject and due time, so a
/// restart or a second instance never sends the same one twice.
/// </summary>
public sealed class NotificationSentEntity
{
    public Guid PersonId { get; set; }
    public required string Kind { get; set; }
    /// <summary>What it's about: a meal, a timer, a session's heat change ("{session}:{n}").</summary>
    public required string Subject { get; set; }
    public DateTimeOffset DueAt { get; set; }
    public DateTimeOffset SentAt { get; set; }
}

/// <summary>The VAPID key pair Mise signs pushes with, made on first use when none is configured. One row.</summary>
public sealed class VapidKeyEntity
{
    public short Id { get; set; } = 1;
    /// <summary>Uncompressed P-256 public key, base64url.</summary>
    public required string PublicKey { get; set; }
    /// <summary>The private scalar, base64url.</summary>
    public required string PrivateKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
