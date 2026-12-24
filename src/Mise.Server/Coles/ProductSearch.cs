using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Mise.Contracts.Products.V1;

namespace Mise.Server.Coles;

/// <summary>A product as the search gives it: <paramref name="Grocery"/> is what it is in plain words ("Butter unsalted").</summary>
public sealed record FoundProduct(string Stockcode, string Brand, string Title, string Grocery, decimal Size, string Unit, int PriceCents)
{
    public string Barcode { get; init; } = "";
    /// <summary>The search's id for products that can stand in for each other.</summary>
    public string SubstituteGroup { get; init; } = "";
    public bool Alcohol { get; init; }

    /// <summary>With its brand and size, and an address in Coles' own pattern, so linking it reads the same as a pasted one.</summary>
    public ShopProduct ToContract()
    {
        var (size, unit) = Unit.ToLowerInvariant() switch
        {
            "kg" when Size < 1 => (Size * 1000, "g"),
            "l" when Size < 1 => (Size * 1000, "ml"),
            "g" or "kg" or "ml" or "l" => (Size, Unit.ToLowerInvariant()),
            _ => (Size, ""),
        };
        var number = size.ToString("0.###", CultureInfo.InvariantCulture);
        var pack = size <= 0 ? "" : unit.Length > 0 ? number + unit : number + " pack";
        var title = Title.StartsWith(Brand, StringComparison.OrdinalIgnoreCase) ? Title : $"{Brand} {Title}";
        var name = title.Contains(pack, StringComparison.OrdinalIgnoreCase) ? title.Trim() : $"{title} {pack}".Trim();
        return new ShopProduct
        {
            Store = Store.Coles, Stockcode = Stockcode, Name = name, Url = $"https://www.coles.com.au/product/{Slug(name)}-{Stockcode}",
            PackQuantity = size > 0 ? (double)size : 0, PackUnit = size > 0 ? unit : "", PriceCents = PriceCents,
            // The search's own picture addresses are on a Coles site that answers with a bot check; this one just serves them.
            ImageUrl = $"https://productimages.coles.com.au/productimages/{Stockcode[0]}/{Stockcode}.jpg",
        };
    }

    private static string Slug(string name)
    {
        var slug = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD).ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c) || (c == '.' && slug.Length > 0 && char.IsAsciiDigit(slug[^1]))) slug.Append(c);
            else if (c is not '\'' and not '’' && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && slug.Length > 0 && slug[^1] != '-') slug.Append('-');
        }

        return slug.ToString().Trim('-', '.') is { Length: > 0 } text ? text : "product";
    }
}

/// <summary>Where "Find on Coles" gets its products.</summary>
public interface IProductSearch
{
    /// <summary>Everything for <paramref name="words"/>, in no useful order. Throws <see cref="HttpRequestException"/> when it isn't answering.</summary>
    Task<IReadOnlyList<FoundProduct>> SearchAsync(string words, CancellationToken ct);
}

/// <summary>The search's access token, in memory only: never stored or logged. It lasts a day.</summary>
public sealed class SearchToken
{
    public string? Value { get; set; }
}

/// <summary>
/// The product search behind recipe sites' "Shop at Coles" button (Northfork; docs/research/taste-coles-recipe-to-cart.md),
/// asked under <see cref="ColesOptions.SearchPartner"/>. It's sent the words and a store number, and nothing about the household.
/// </summary>
public sealed class ProductSearch(HttpClient http, SearchToken token, IOptions<ColesOptions> options) : IProductSearch
{
    private const string TokenUrl = "https://content-cart-api-prod-au-auth.northfork.se/token";
    private const string SearchUrl = "https://content-cart-api-prod-au.northfork.se/products/search";
    /// <summary>Its list of stores is empty, so a general one: prices are a guide.</summary>
    private const string StoreId = "0584";
    private const int PageSize = 100;
    private const int MostPages = 3;
    private const int Agains = 2;

    public async Task<IReadOnlyList<FoundProduct>> SearchAsync(string words, CancellationToken ct)
    {
        var found = new List<FoundProduct>();
        for (var page = 0; page < MostPages; page++) // its "offset" counts pages
        {
            var answer = await GetAsync($"{SearchUrl}?storeId={StoreId}&storeProvider=coles&limit={PageSize}&offset={page}&query={Uri.EscapeDataString(words)}", ct);
            found.AddRange((answer.Data ?? []).Where(p => p.ExternalId is { Length: > 0 and <= 20 } id && id.All(char.IsAsciiDigit) && p.Meta?.Title is { Length: > 0 })
                .Select(p => new FoundProduct(p.ExternalId!, p.Meta!.BrandName ?? "", p.Meta.Title!, p.GroceryName ?? "", p.Size?.Size ?? 0, p.Size?.UnitName ?? "", (int)(p.Price?.Price ?? 0))
                {
                    Barcode = p.Ean ?? "", SubstituteGroup = p.SubstituteGroup ?? "", Alcohol = p.HasAlcohol ?? false,
                }));
            if ((page + 1) * PageSize >= (answer.Pagination?.Results ?? 0)) break;
        }

        return [.. found.DistinctBy(p => p.Stockcode)];
    }

    private async Task<Answer> GetAsync(string url, CancellationToken ct)
    {
        for (var fresh = token.Value is null; ; fresh = true)
        {
            var bearer = fresh ? token.Value = await NewTokenAsync(ct) : token.Value!;
            using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url) { Headers = { Authorization = new AuthenticationHeaderValue("Bearer", bearer) } }, ct);
            if (!fresh && response.StatusCode is (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)) continue; // yesterday's
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<Answer>(ct) ?? new Answer(null, null);
        }
    }

    /// <summary>It fails now and then for a few seconds: one of its own errors is asked again, twice, before giving up.</summary>
    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> ask, CancellationToken ct)
    {
        for (var again = 1; ; again++)
        {
            using var request = ask();
            var response = await http.SendAsync(request, ct);
            if ((int)response.StatusCode < 500 || again > Agains) return response;
            response.Dispose();
            await Task.Delay(TimeSpan.FromMilliseconds(400 * again), ct);
        }
    }

    private async Task<string> NewTokenAsync(CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = JsonContent.Create(new { host = options.Value.SearchPartner }) }, ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TokenAnswer>(ct))?.Data?.AccessToken ?? throw new HttpRequestException("The product search gave no token.");
    }

    private sealed record TokenAnswer(TokenData? Data);
    private sealed record TokenData(string? AccessToken);
    private sealed record Answer(IReadOnlyList<Item>? Data, Pages? Pagination);
    private sealed record Pages(int Results);
    private sealed record Item([property: JsonPropertyName("external_id")] string? ExternalId, [property: JsonPropertyName("grocery_name")] string? GroceryName, ItemMeta? Meta, ItemPrice? Price, ItemSize? Size,
        string? Ean, [property: JsonPropertyName("substitute_identifier")] string? SubstituteGroup, [property: JsonPropertyName("has_alcohol")] bool? HasAlcohol);
    private sealed record ItemMeta(string? Title, [property: JsonPropertyName("brand_name")] string? BrandName);
    private sealed record ItemPrice(decimal? Price);
    private sealed record ItemSize(decimal? Size, [property: JsonPropertyName("unit_name")] string? UnitName);
}
