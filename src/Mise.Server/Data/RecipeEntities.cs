namespace Mise.Server.Data;

public sealed class RecipeEntity
{
    public Guid Id { get; set; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public int Servings { get; set; }
    public int PrepMinutes { get; set; }
    public int CookMinutes { get; set; }
    public string SourceUrl { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public Guid? RoastProfileId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<RecipeIngredientEntity> Ingredients { get; set; } = [];
    public List<RecipeStepEntity> Steps { get; set; } = [];
}

public sealed class RecipeIngredientEntity
{
    public Guid RecipeId { get; set; }
    public int Position { get; set; }
    public decimal? Quantity { get; set; }
    public string Unit { get; set; } = "";
    public required string Name { get; set; }
    public string Note { get; set; } = "";
    public string OriginalText { get; set; } = "";
}

public sealed class RecipeStepEntity
{
    public Guid RecipeId { get; set; }
    public int Position { get; set; }
    public required string Text { get; set; }
}
