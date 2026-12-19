using System.Globalization;
using System.Text.RegularExpressions;
using Mise.Contracts.Products.V1;

namespace Mise.Server.Products;

/// <summary>What a pasted product address says by itself. Nothing is fetched: the shops put the code, name and size in it.</summary>
public sealed partial record ProductAddress(Store Store, string Url, string Stockcode, string Name, decimal? PackQuantity, string PackUnit)
{
    /// <summary>Reads an address; null when it isn't a full http(s) one.</summary>
    public static ProductAddress? Read(string? text)
    {
        if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.UserInfo.Length > 0)
        {
            return null;
        }

        var store = StoreOf(uri.Host);
        var path = uri.AbsolutePath;
        var (code, slug) = store switch
        {
            Store.Coles when ColesPath().Match(path) is { Success: true } m => (m.Groups["code"].Value, m.Groups["slug"].Value),
            Store.Woolworths when WoolworthsPath().Match(path) is { Success: true } m => (m.Groups["code"].Value, m.Groups["slug"].Value),
            _ => ("", Slug(path)),
        };
        var name = NameOf(slug);
        var (quantity, unit) = PackOf(name);
        // Tracking parameters don't name the product at the shops we know; elsewhere they might.
        var url = store == Store.Other ? uri.AbsoluteUri : uri.GetLeftPart(UriPartial.Path);
        return new ProductAddress(store, url, code, name, quantity, unit);
    }

    /// <summary>The pack size a product name ends with or mentions: "500g", "1.25 L", "4 x 125g" (the total), "12 pack".</summary>
    public static (decimal? Quantity, string Unit) PackOf(string name)
    {
        var sizes = Size().Matches(name);
        if (sizes.Count > 0)
        {
            var m = sizes[^1];
            var each = Number(m.Groups["n"].Value);
            var count = m.Groups["x"].Success ? Number(m.Groups["x"].Value) : 1;
            var total = each * count;
            return total is > 0 and <= 100_000 ? (total, m.Groups["u"].Value.ToLowerInvariant()) : (null, "");
        }

        var pack = Count().Match(name);
        return pack.Success && Number(pack.Groups["n"].Value) is > 0 and <= 1000 and var n ? (n, "") : (null, "");
    }

    private static decimal Number(string text) => decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? n : 0;

    private static Store StoreOf(string host)
    {
        bool At(string domain) => host.Equals(domain, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
        return At("coles.com.au") ? Store.Coles
            : At("woolworths.com.au") ? Store.Woolworths
            : At("aldi.com.au") ? Store.Aldi
            : At("iga.com.au") || At("igashop.com.au") ? Store.Iga
            : Store.Other;
    }

    // The last path segment with words in it, without a trailing product number: "/product/tomatoes-400g-000123".
    private static string Slug(string path)
    {
        var segment = path.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(s => s.Contains('-', StringComparison.Ordinal) && s.Any(char.IsLetter)) ?? "";
        return TrailingCode().Replace(segment, "");
    }

    private static string NameOf(string slug)
    {
        var words = string.Join(' ', Uri.UnescapeDataString(slug).Split(['-', '_', ' ', '+'], StringSplitOptions.RemoveEmptyEntries));
        if (words.Length > 200) words = words[..200].TrimEnd();
        return words.Length == 0 ? "" : char.ToUpperInvariant(words[0]) + words[1..];
    }

    [GeneratedRegex(@"^/product/(?<slug>.+)-(?<code>\d+)/?$", RegexOptions.IgnoreCase)]
    private static partial Regex ColesPath();

    [GeneratedRegex(@"^/shop/productdetails/(?<code>\d+)(?:/(?<slug>[^/]*))?/?$", RegexOptions.IgnoreCase)]
    private static partial Regex WoolworthsPath();

    [GeneratedRegex(@"-\d{5,}$")]
    private static partial Regex TrailingCode();

    [GeneratedRegex(@"(?<![\w.])(?:(?<x>\d{1,3})\s*x\s*)?(?<n>\d{1,5}(?:\.\d{1,3})?)\s*(?<u>kg|g|ml|l)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Size();

    [GeneratedRegex(@"(?<![\w.])(?<n>\d{1,4})\s*(?:pack|pk)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Count();
}
