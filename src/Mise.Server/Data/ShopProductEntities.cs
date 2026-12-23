namespace Mise.Server.Data;

/// <summary>A shop's product as the product search last described it. Linked products find theirs by store and stockcode.</summary>
public sealed class ShopProductEntity
{
    /// <summary>The <c>mise.products.v1.Store</c>.</summary>
    public short Store { get; set; }
    public required string Stockcode { get; set; }
    public string Brand { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>What it is in plain words ("Butter unsalted").</summary>
    public string Grocery { get; set; } = "";
    public decimal Size { get; set; }
    public string Unit { get; set; } = "";
    public int PriceCents { get; set; }
    public string Barcode { get; set; } = "";
    /// <summary>The search's own id for products that can stand in for each other.</summary>
    public string SubstituteGroup { get; set; } = "";
    public bool Alcohol { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Words someone searched for, so the same words needn't be asked again. One with no results found nothing.</summary>
public sealed class ProductSearchEntity
{
    /// <summary>Lower case, single spaces.</summary>
    public required string Words { get; set; }
    public DateTimeOffset SearchedAt { get; set; }
    public List<ProductSearchResultEntity> Results { get; set; } = [];
}

public sealed class ProductSearchResultEntity
{
    public string Words { get; set; } = "";
    public int Position { get; set; }
    public short Store { get; set; }
    public required string Stockcode { get; set; }
    public ShopProductEntity? Product { get; set; }
}
