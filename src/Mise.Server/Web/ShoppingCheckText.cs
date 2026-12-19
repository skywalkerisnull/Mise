using Mise.Contracts.Plans.V1;

namespace Mise.Server.Web;

/// <summary>"Check you have these" copy (en-AU). Pure.</summary>
public static class ShoppingCheckText
{
    /// <summary>Whether the item is still asked about: worth checking at home and nobody has answered.</summary>
    public static bool Asks(ShoppingItem item) => item.Check != ShoppingItemCheck.Unspecified && !item.Answered;

    /// <summary>Where it would be: "Pantry", "Fridge", "Garden · in season", "Usually in the pantry", "In the garden? (out of season)".</summary>
    public static string Where(ShoppingItem item) => item.Check switch
    {
        ShoppingItemCheck.OnHand => item.OnHand == "Garden" ? "Garden · in season" : item.OnHand,
        ShoppingItemCheck.Staple => "Usually in the pantry",
        ShoppingItemCheck.GardenOutOfSeason => "In the garden? (out of season)",
        _ => "",
    };
}
