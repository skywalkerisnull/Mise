namespace Mise.Server.Data;

/// <summary>The product an ingredient is bought as: the household's default, or one recipe's own.</summary>
public sealed class ProductLinkEntity
{
    public Guid Id { get; set; }
    /// <summary>Null for the household's default.</summary>
    public Guid? RecipeId { get; set; }
    public RecipeEntity? Recipe { get; set; }
    public required string Ingredient { get; set; }
    /// <summary><c>ShoppingListBuilder.Key</c> of the ingredient.</summary>
    public required string IngredientKey { get; set; }
    /// <summary>The <c>mise.products.v1.Store</c>.</summary>
    public short Store { get; set; }
    public string Url { get; set; } = "";
    public string Stockcode { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>What one pack holds; null when not known.</summary>
    public decimal? PackQuantity { get; set; }
    public string PackUnit { get; set; } = "";
    public bool Usual { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
