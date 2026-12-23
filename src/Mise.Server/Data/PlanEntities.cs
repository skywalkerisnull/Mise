namespace Mise.Server.Data;

public sealed class MealEntryEntity
{
    public Guid Id { get; set; }
    public DateOnly Date { get; set; }
    public short Slot { get; set; }
    public Guid? RecipeId { get; set; }
    public RecipeEntity? Recipe { get; set; }
    public Guid? FreezerBatchId { get; set; }
    public FreezerBatchEntity? FreezerBatch { get; set; }
    /// <summary>The <c>MealKind</c>: 1 recipe, 2 freezer, 3 leftovers, 4 takeaway, 5 a note.</summary>
    public short Kind { get; set; }
    public Guid? LeftoversOfEntryId { get; set; }
    public MealEntryEntity? LeftoversOf { get; set; }
    public Guid? TakeawayPlaceId { get; set; }
    public TakeawayPlaceEntity? TakeawayPlace { get; set; }
    public string Note { get; set; } = "";
    /// <summary>The meal's name when it was added; shown when the recipe or batch is gone.</summary>
    public string Title { get; set; } = "";
    /// <summary>Servings a parent typed, which win over who's eating; null means work them out.</summary>
    public int? ServingsOverride { get; set; }
    /// <summary>The picked lines of the recipe's pick groups, by name; null means the recipe's defaults.</summary>
    public string[]? Picks { get; set; }
    /// <summary>When the meal is served, local time on <see cref="Date"/>; null when nobody has said. Dishes take their meal's.</summary>
    public TimeOnly? ServeTime { get; set; }
    /// <summary>How heavy the meat is (grams, 100 to 15000) for a recipe that asks for a weight; null when nobody has said. A dish's is its own.</summary>
    public int? WeightGrams { get; set; }
    /// <summary>The <c>Doneness</c> wanted with <see cref="WeightGrams"/>; null or 0 means the guide's default.</summary>
    public short? Doneness { get; set; }
    /// <summary>For a planned freezer meal, the portions taken out of its batch; 0 otherwise.</summary>
    public int PortionsTaken { get; set; }
    public int ExtraToFreeze { get; set; }
    /// <summary>Cooked just for the freezer: nobody eats it, it buys for <see cref="ExtraToFreeze"/> only.</summary>
    public bool FreezerCook { get; set; }
    public bool Cooked { get; set; }
    /// <summary>The meal this dish is served with; null for a meal in its own right. Always the same day, slot and status.</summary>
    public Guid? WithEntryId { get; set; }
    public MealEntryEntity? With { get; set; }
    /// <summary>The <c>Course</c>; 0 when nobody has said.</summary>
    public short Course { get; set; }
    public short Status { get; set; }
    /// <summary>The Saturday of the week whose shopping list buys for this meal.</summary>
    public DateOnly ShoppingWeek { get; set; }
    /// <summary>The date it was on before its last move.</summary>
    public DateOnly? MovedFrom { get; set; }
    /// <summary>Why it was moved or skipped.</summary>
    public string Reason { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>
    /// When it was put in its day and slot (added, chosen, or moved there): the slot's order. The first planned meal with
    /// nobody named takes everyone else home, so a meal that joins a slot goes to the end of it.
    /// </summary>
    public DateTimeOffset PlacedAt { get; set; }
    public List<MealVoteEntity> Votes { get; set; } = [];
    /// <summary>Who a parent said is eating; none means everyone home who isn't on another planned meal in the slot.</summary>
    public List<MealEntryEaterEntity> Eaters { get; set; } = [];
    /// <summary>Who's cooking it; dishes take their meal's.</summary>
    public List<MealEntryCookEntity> Cooks { get; set; } = [];
}

/// <summary>A pick-and-mix meal kept to plan again.</summary>
public sealed class SavedMealEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    /// <summary>The name trimmed, lower-cased and single-spaced: unique.</summary>
    public required string NameKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<SavedMealDishEntity> Dishes { get; set; } = [];
}

public sealed class SavedMealDishEntity
{
    public Guid Id { get; set; }
    public Guid SavedMealId { get; set; }
    public short Position { get; set; }
    /// <summary>Null for something simple, or once the recipe is deleted: then <see cref="Title"/> says what it was.</summary>
    public Guid? RecipeId { get; set; }
    public RecipeEntity? Recipe { get; set; }
    public required string Title { get; set; }
    /// <summary>Course, or 0 to follow the recipe.</summary>
    public short Course { get; set; }
}

public sealed class TakeawayPlaceEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    /// <summary>The name trimmed, lower-cased and single-spaced: unique.</summary>
    public required string NameKey { get; set; }
    public string MenuUrl { get; set; } = "";
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class MealVoteEntity
{
    public Guid EntryId { get; set; }
    public required string VoterSubject { get; set; }
    public string VoterName { get; set; } = "";
    /// <summary>The person who cast the vote; null for a vote from before people, until its sign-in is claimed.</summary>
    public Guid? PersonId { get; set; }
    public PersonEntity? Person { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ShoppingCheckEntity
{
    public DateOnly WeekStart { get; set; }
    public required string ItemKey { get; set; }
    /// <summary>The household's explicit tick for the week; overrides what's on hand.</summary>
    public bool Checked { get; set; } = true;
    public DateTimeOffset CheckedAt { get; set; }
}

/// <summary>A week whose shopping is done: meals moved out of it stay on its list.</summary>
public sealed class ShoppedWeekEntity
{
    public DateOnly WeekStart { get; set; }
    /// <summary>The <c>ShoppedVia</c>: 1 done, 2 Coles.</summary>
    public short Via { get; set; }
    public string ShoppedBy { get; set; } = "";
    public DateTimeOffset ShoppedAt { get; set; }
}

/// <summary>Packs of a product sent to the Coles trolley for a week's list, so they aren't sent twice.</summary>
public sealed class ColesSendEntity
{
    public DateOnly WeekStart { get; set; }
    public string Stockcode { get; set; } = "";
    public string Name { get; set; } = "";
    public int Quantity { get; set; }
    public string SentBy { get; set; } = "";
    public DateTimeOffset SentAt { get; set; }
}

public sealed class FreezerBatchEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public Guid? RecipeId { get; set; }
    public int Portions { get; set; }
    /// <summary>Portions each container holds; 0 when not recorded.</summary>
    public int PortionsPerContainer { get; set; }
    /// <summary>Which part of the meal was frozen ("Just the ragu, no pasta"); empty for all of it.</summary>
    public string Part { get; set; } = "";
    /// <summary>The recipe that finishes the meal ("Cook spaghetti"), when the batch isn't all of it; null for none.</summary>
    public Guid? FinishRecipeId { get; set; }
    public RecipeEntity? FinishRecipe { get; set; }
    public DateOnly FrozenOn { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class PantryItemEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Key { get; set; }
    public short Location { get; set; }
    public string Note { get; set; } = "";
    public bool InSeason { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class RoastProfileEntity
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public int OvenC { get; set; }
    public int BenchMinutes { get; set; }
    public int InitialMinutes { get; set; }
    public string InitialNote { get; set; } = "";
    public int RestMinutes { get; set; }
    public string Notes { get; set; } = "";
    public DateTimeOffset UpdatedAt { get; set; }
    public List<RoastTimingEntity> Timings { get; set; } = [];
}

public sealed class RoastTimingEntity
{
    public Guid ProfileId { get; set; }
    public short Doneness { get; set; }
    public decimal MinutesPerKg { get; set; }
    public int TargetCoreC { get; set; }
}
