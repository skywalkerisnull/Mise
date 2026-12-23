using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using Mise.Contracts.Products.V1;
using Mise.Server.Products;

namespace Mise.Server.Web;

/// <summary>
/// What someone went to the shop's website to find, kept in a cookie for an hour, so the product they send back (shared to
/// Mise from a phone, or the "Save to Mise" bookmark) is linked to the right ingredient. It only fills in the form.
/// </summary>
public sealed partial record FindingProduct(string Ingredient, string? Recipe, string? Week)
{
    public const string CookieName = "mise-finding";
    /// <summary>Where a phone's share sheet (manifest.webmanifest) and the bookmark send a product's page.</summary>
    public const string SharedPath = "/products/shared";
    /// <summary>The bookmark: run on a shop's page, it sends that page's address to Mise at <paramref name="origin"/>.</summary>
    public static string Bookmark(string origin) => $"javascript:location.href='{origin.TrimEnd('/')}{SharedPath}?url='+encodeURIComponent(location.href)";

    public static FindingProduct FromRequest(HttpRequest request)
    {
        var query = QueryHelpers.ParseQuery(request.Cookies.TryGetValue(CookieName, out var value) ? value : null);
        return new(Get("ingredient") ?? "", Get("recipe"), Get("week"));

        string? Get(string name) => query.TryGetValue(name, out var v) && v.ToString() is { Length: > 0 and <= 200 } text ? text : null;
    }

    public void Remember(HttpResponse response, DateTimeOffset now)
    {
        var options = Theme.CookieOptions(response.HttpContext.Request.IsHttps, now);
        options.Expires = now.AddHours(1);
        response.Cookies.Append(CookieName, ProductText.New(Ingredient, Recipe, Week).Split('?')[1], options);
    }

    /// <summary>The form for what was shared, filled in, or saying why it can't be. Nothing is saved until they tap Save.</summary>
    public string Shared(params string?[] shared)
    {
        var url = FirstAddress(shared);
        var error = url is null ? "There was no web address in that. Open the product's own page, then send it."
            : ProductAddress.Read(url) is { Store: Store.Coles, Stockcode.Length: 0 } ? "That isn't a Coles product page. Tap the product to open it, then send it."
            : null;
        return ProductText.New(Ingredient, Recipe, Week)
            + (url is null ? "" : "&url=" + Uri.EscapeDataString(url)) + (error is null ? "" : "&error=" + Uri.EscapeDataString(error));
    }

    /// <summary>The first web address in what was shared: apps put it in the text, with words around it, as often as in the address.</summary>
    public static string? FirstAddress(params string?[] shared) =>
        shared.Select(s => Address().Match(s ?? "")).FirstOrDefault(m => m.Success && m.Length <= 2000)?.Value.TrimEnd('.', ',', ')', '!', '"', '\'');

    [GeneratedRegex(@"https?://[^\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex Address();
}
