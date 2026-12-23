using Microsoft.AspNetCore.Http;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class FindingProductTests
{
    private const string Cocoa = "https://www.coles.com.au/product/coles-cocoa-powder-250g-1838060";

    [Fact]
    public void The_search_is_coles_own_with_the_ingredient_in_it() =>
        Assert.Equal("https://www.coles.com.au/search/products?q=salt%20%26%20pepper", ProductText.ColesSearch("salt & pepper"));

    [Theory]
    [InlineData(Cocoa, null, Cocoa)]
    [InlineData(null, "Look at this: " + Cocoa + ".", Cocoa)]
    [InlineData("", "Cocoa\n" + Cocoa + "\nfrom Coles", Cocoa)]
    [InlineData(null, "Cocoa powder", null)]
    [InlineData("javascript:alert(1)", null, null)]
    [InlineData(null, null, null)]
    public void The_address_is_found_wherever_the_phone_put_it(string? url, string? text, string? expected) =>
        Assert.Equal(expected, FindingProduct.FirstAddress(url, text));

    [Fact]
    public void What_was_shared_fills_in_the_form_for_what_was_being_looked_for()
    {
        var form = new FindingProduct("cocoa powder", null, "2026-12-19").Shared(null, Cocoa);
        Assert.Equal("/products/new?ingredient=cocoa%20powder&week=2026-12-19&url=" + Uri.EscapeDataString(Cocoa), form);
    }

    [Theory]
    [InlineData("https://www.coles.com.au/search/products?q=cocoa", "That isn't a Coles product page.")]
    [InlineData("nothing here", "There was no web address in that.")]
    public void Anything_else_says_why_not(string shared, string error) =>
        Assert.Contains("&error=" + Uri.EscapeDataString(error), new FindingProduct("cocoa", null, null).Shared(shared), StringComparison.Ordinal);

    [Fact]
    public void What_is_being_looked_for_survives_the_trip_and_nonsense_is_nothing()
    {
        var http = new DefaultHttpContext();
        var finding = new FindingProduct("salt & pepper; ground", "recipe-1", "2026-12-19");
        finding.Remember(http.Response, DateTimeOffset.UnixEpoch);
        var cookie = http.Response.Headers.SetCookie.ToString();
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);

        var back = new DefaultHttpContext();
        back.Request.Headers.Cookie = cookie.Split(';')[0];
        Assert.Equal(finding, FindingProduct.FromRequest(back.Request));

        back.Request.Headers.Cookie = $"{FindingProduct.CookieName}=%%%";
        Assert.Equal(new FindingProduct("", null, null), FindingProduct.FromRequest(back.Request));
    }
}
