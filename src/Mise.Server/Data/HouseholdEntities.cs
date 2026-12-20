namespace Mise.Server.Data;

/// <summary>Someone who eats here, optionally linked to the OIDC subject they sign in with.</summary>
public sealed class PersonEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    /// <summary>The name trimmed, lower-cased and single-spaced: unique.</summary>
    public required string NameKey { get; set; }
    /// <summary>HouseholdRole: 1 parent, 2 child. Descriptive only; permissions come from the sign-in.</summary>
    public short Role { get; set; }
    public decimal Portion { get; set; }
    public string[] Allergies { get; set; } = [];
    public string[] Dislikes { get; set; } = [];
    public short AvatarColour { get; set; }
    /// <summary>The year they were born, worked out from the age typed, so the age keeps up by itself. An estimate: no birthday is kept.</summary>
    public short? BirthYear { get; set; }
    /// <summary>The linked sign-in's OIDC <c>sub</c>; null when nobody signs in as this person.</summary>
    public string? Subject { get; set; }
    /// <summary>The linked sign-in's display name when it was linked.</summary>
    public string SubjectName { get; set; } = "";
    /// <summary>False once a parent unlinks the person, so the same sign-in doesn't claim them again by name.</summary>
    public bool ClaimableByName { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A person who is out for one meal (date and slot), so it isn't made for them.</summary>
public sealed class AbsenceEntity
{
    public Guid PersonId { get; set; }
    public PersonEntity? Person { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>MealSlot: 1 breakfast, 2 lunch, 3 dinner.</summary>
    public short Slot { get; set; }
    /// <summary>Where they are, e.g. "At Nan's"; empty when not given.</summary>
    public string Note { get; set; } = "";
    /// <summary>The OIDC subject of whoever marked them out.</summary>
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Someone a parent named as eating a meal.</summary>
public sealed class MealEntryEaterEntity
{
    public Guid EntryId { get; set; }
    public Guid PersonId { get; set; }
}
