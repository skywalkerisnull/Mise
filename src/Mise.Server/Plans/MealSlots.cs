using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>The meals of a day. Their numbers are the order they were invented in, not the order they're eaten in.</summary>
public static class MealSlots
{
    public const string Choose = "Choose breakfast, lunch, snacks, dinner or supper.";

    /// <summary>In the order they're eaten.</summary>
    public static readonly IReadOnlyList<MealSlot> InOrder = [MealSlot.Breakfast, MealSlot.Lunch, MealSlot.Snacks, MealSlot.Dinner, MealSlot.Supper];

    public static bool IsSlot(MealSlot slot) => slot is >= MealSlot.Breakfast and <= MealSlot.Supper;

    /// <summary>The slot a form or address names by number; null for anything else.</summary>
    public static MealSlot? Parse(int? slot) => slot is { } n && IsSlot((MealSlot)n) ? (MealSlot)n : null;

    /// <summary>Its place in the day, for sorting.</summary>
    public static int Order(MealSlot slot) => slot switch
    {
        MealSlot.Breakfast => 1,
        MealSlot.Lunch => 2,
        MealSlot.Snacks => 3,
        MealSlot.Dinner => 4,
        _ => 5,
    };
}
