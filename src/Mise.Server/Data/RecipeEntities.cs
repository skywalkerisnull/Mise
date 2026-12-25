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
    /// <summary>Good for batch cooking: planned over several days, it defaults to cooking once (the rest are leftovers).</summary>
    public bool Batchable { get; set; }
    /// <summary>The <c>Course</c> it usually is; 0 when nobody has said.</summary>
    public short Course { get; set; }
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
    /// <summary>The "pick from these" group the line belongs to ("" for a line always used).</summary>
    public string PickGroup { get; set; } = "";
    public bool PickedByDefault { get; set; }
    /// <summary>Only one of the group's lines is used ("chicken thighs or breast").</summary>
    public bool PickOne { get; set; }
}

public sealed class RecipeStepEntity
{
    public Guid RecipeId { get; set; }
    public int Position { get; set; }
    public required string Text { get; set; }

    /// <summary>The timer rule, as <c>mise.recipes.v1.StepTimingKind</c>: 1 none, 2 fixed, 3 per kg, 4 roast guide.</summary>
    public short TimingKind { get; set; } = 1;

    /// <summary>Fixed: the step's minutes. Zero for other kinds.</summary>
    public int TimingMinutes { get; set; }

    /// <summary>Per kg: minutes per kilogram. Zero for other kinds.</summary>
    public decimal MinutesPerKg { get; set; }

    /// <summary>Per kg: minutes added to the per-kg time. Zero for other kinds.</summary>
    public int PlusMinutes { get; set; }

    /// <summary>Roast guide: the stage, as <c>mise.recipes.v1.RoastStage</c> (1 bench, 2 oven, 3 rest). Zero for other kinds.</summary>
    public short RoastStage { get; set; }

    /// <summary>What the step cooks in, as <c>mise.recipes.v1.Appliance</c>: 0 none, 1 oven, 2 air fryer.</summary>
    public short Appliance { get; set; }

    /// <summary>The appliance's temperature for the step, °C; 0 means whatever it is already at (or no appliance).</summary>
    public int Celsius { get; set; }
}
