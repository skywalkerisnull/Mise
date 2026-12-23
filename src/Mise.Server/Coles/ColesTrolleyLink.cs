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

    /// <summary>
    /// The items not ticked off that are bought as a Coles product, one line per product code, less what was already
    /// <paramref name="sent"/>: Coles adds to what's in the trolley, so sending a line twice would double it.
    /// </summary>
    public static ColesTrolley Build(IEnumerable<ShoppingItem> items, IReadOnlyCollection<ColesTrolleyLine> sent)
    {
        var trolley = new ColesTrolley { Sent = { sent } };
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
            }

            line.Quantity = Math.Min(line.Quantity + Math.Max(product.Packs, 1), MostPacks);
            line.QuantityUnknown |= product.Packs <= 0;
        }

        foreach (var before in sent)
        {
            if (lines.TryGetValue(before.Stockcode, out var line)) line.Quantity -= before.Quantity;
        }

        trolley.Lines.AddRange(lines.Values.Where(l => l.Quantity > 0));
        return trolley;
    }

    /// <summary>The address that adds <paramref name="lines"/> to the trolley, saying the visit came from <paramref name="partner"/>.</summary>
    public static string Url(IEnumerable<ColesTrolleyLine> lines, string partner) =>
        $"https://coles.com.au/ext-cart?cid={Uri.EscapeDataString(partner.Trim())}:referral:recipes&product_ids="
        + string.Join(',', lines.Select(l => $"{l.Stockcode}_{l.Quantity}"));
}
