using Mise.Contracts.Plans.V1;

namespace Mise.Server.Pantry;

/// <summary>
/// Why a shopping item is worth checking at home before it's bought ("Check you have these"): it's on the pantry list
/// (pantry, fridge, freezer, or the garden in season), it grows in the garden but is out of season, or it's a usual pantry staple.
/// On hand wins, then the garden, then staples. Pure.
/// </summary>
public sealed class ShoppingChecks
{
    private readonly IReadOnlyList<(string[] Words, string Where)> onHand;
    private readonly IReadOnlyList<string[]> outOfSeason;
    private readonly PantryStaples staples;

    /// <param name="onHand">Pantry-list names with where they are ("Pantry", "Fridge", "Garden", "Freezer"), in the order to prefer.</param>
    /// <param name="outOfSeason">Garden items that are out of season.</param>
    public ShoppingChecks(IEnumerable<(string Name, string Where)> onHand, IEnumerable<string> outOfSeason, PantryStaples staples)
    {
        this.onHand = [.. onHand.Select(h => (IngredientMatch.Words(h.Name), h.Where))];
        this.outOfSeason = [.. outOfSeason.Select(IngredientMatch.Words)];
        this.staples = staples;
    }

    /// <summary>The check for an item called <paramref name="name"/>, and where it is when it's on hand ("" otherwise).</summary>
    public (ShoppingItemCheck Check, string Where) Classify(string name)
    {
        var words = IngredientMatch.Words(name);
        var where = onHand.FirstOrDefault(h => IngredientMatch.Matches(h.Words, words)).Where;
        if (where is not null) return (ShoppingItemCheck.OnHand, where);
        if (outOfSeason.Any(g => IngredientMatch.Matches(g, words))) return (ShoppingItemCheck.GardenOutOfSeason, "");
        return staples.Covers(words) ? (ShoppingItemCheck.Staple, "") : (ShoppingItemCheck.Unspecified, "");
    }
}
