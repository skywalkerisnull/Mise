namespace Mise.Server.Data;

public sealed class MealEntryEntity
{
    public Guid Id { get; set; }
    public DateOnly Date { get; set; }
    public short Slot { get; set; }
    public Guid RecipeId { get; set; }
    public RecipeEntity? Recipe { get; set; }
    public int Servings { get; set; }
    public short Status { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public List<MealVoteEntity> Votes { get; set; } = [];
}

public sealed class MealVoteEntity
{
    public Guid EntryId { get; set; }
    public required string VoterSubject { get; set; }
    public string VoterName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ShoppingCheckEntity
{
    public DateOnly WeekStart { get; set; }
    public required string ItemKey { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
}
