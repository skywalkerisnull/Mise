namespace Mise.Server.Data;

/// <summary>Two ingredients someone said aren't the same thing to buy, by their plain names (<c>IngredientNames.Plain</c>), so it lasts when a link changes.</summary>
public sealed class ProductNotSameEntity
{
    public required string Ingredient { get; set; }
    /// <summary>What the suggested product is bought for.</summary>
    public required string Other { get; set; }
}
