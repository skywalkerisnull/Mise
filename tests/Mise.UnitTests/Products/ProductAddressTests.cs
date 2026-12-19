using Mise.Contracts.Products.V1;
using Mise.Server.Products;

namespace Mise.UnitTests.Products;

public class ProductAddressTests
{
    [Theory]
    [InlineData("https://www.coles.com.au/product/coles-beef-mince-500g-1234567?pid=x#y", Store.Coles, "1234567", "Coles beef mince 500g", 500, "g")]
    [InlineData("https://www.coles.com.au/product/free-range-eggs-12-pack-7654321", Store.Coles, "7654321", "Free range eggs 12 pack", 12, "")]
    [InlineData("https://www.woolworths.com.au/shop/productdetails/123456/diced-tomatoes-400g", Store.Woolworths, "123456", "Diced tomatoes 400g", 400, "g")]
    [InlineData("https://www.woolworths.com.au/shop/productdetails/123456", Store.Woolworths, "123456", "", null, "")]
    [InlineData("https://www.aldi.com.au/product/olive-oil-1l-000000000000123456", Store.Aldi, "", "Olive oil 1l", 1, "l")]
    [InlineData("https://www.igashop.com.au/product/passata-700g-99887", Store.Iga, "", "Passata 700g", 700, "g")]
    [InlineData("https://butcher.example/shop/scotch-fillet", Store.Other, "", "Scotch fillet", null, "")]
    [InlineData("https://notcoles.com.au/product/beef-500g-1234567", Store.Other, "", "Beef 500g", 500, "g")]
    public void The_address_names_the_store_code_product_and_pack(string url, Store store, string code, string name, int? quantity, string unit)
    {
        var read = ProductAddress.Read(url)!;

        Assert.Equal((store, code, name, (decimal?)quantity, unit), (read.Store, read.Stockcode, read.Name, read.PackQuantity, read.PackUnit));
    }

    [Fact]
    public void Tracking_is_dropped_at_known_shops_and_kept_elsewhere()
    {
        Assert.Equal("https://www.coles.com.au/product/beef-1", ProductAddress.Read("https://www.coles.com.au/product/beef-1?utm=1")!.Url);
        Assert.Equal("https://butcher.example/p?id=4", ProductAddress.Read("https://butcher.example/p?id=4")!.Url);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("beef mince")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://user:pass@coles.com.au/product/beef-1")]
    public void Anything_but_a_full_web_address_is_refused(string? text) => Assert.Null(ProductAddress.Read(text));

    [Theory]
    [InlineData("Tuna 4 x 95g", "380", "g")]
    [InlineData("Milk 1.25L", "1.25", "l")]
    [InlineData("Stock 7up", null, "")]
    public void The_pack_size_comes_from_the_name(string name, string? quantity, string unit) =>
        Assert.Equal((quantity is null ? null : decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), unit), ProductAddress.PackOf(name));
}
