using Mise.Contracts.Plans.V1;
using Mise.Contracts.Products.V1;
using Mise.Server.Web;

namespace Mise.Server.Coles;

/// <summary>
/// What a week's list would put in the Coles trolley, and the link that does it (ADR-0001 D7). Coles fills the trolley in the
/// shopper's own browser: Mise only writes the address, and never calls Coles. Pure.
/// </summary>
public static class ColesTrolleyLink
{
    private const int MostPacks = 99;

    /// <summary>The items not ticked off that are bought as a Coles product, one line per product code, as <paramref name="partner"/>.</summary>
    public static ColesTrolley Build(IEnumerable<ShoppingItem> items, string partner)
    {
        var trolley = new ColesTrolley();
        var lines = new Dictionary<string, ColesTrolleyLine>(StringComparer.Ordinal);
        foreach (var item in items.Where(i => !i.Checked))
        {
            if (ShoppingCheckText.Asks(item))
            {
                trolley.ToCheck++;
                continue;
            }

            if (item.Product is not { Store: Store.Coles, Stockcode: { Length: > 0 } code } product || !code.All(char.IsAsciiDigit))
            {
                trolley.LeftOut.Add(item.Name);
                continue;
            }

            if (!lines.TryGetValue(code, out var line))
            {
                line = lines[code] = new ColesTrolleyLine { Stockcode = code, Name = product.Name };
                trolley.Lines.Add(line);
            }

            line.Quantity = Math.Min(line.Quantity + Math.Max(product.Packs, 1), MostPacks);
            line.QuantityUnknown |= product.Packs <= 0;
        }

        if (trolley.Lines.Count > 0 && partner.Trim() is { Length: > 0 } id)
        {
            trolley.Url = $"https://coles.com.au/ext-cart?cid={Uri.EscapeDataString(id)}:referral:recipes&product_ids="
                + string.Join(',', trolley.Lines.Select(l => $"{l.Stockcode}_{l.Quantity}"));
        }

        return trolley;
    }
}
