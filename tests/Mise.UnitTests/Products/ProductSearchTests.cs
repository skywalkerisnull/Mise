using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Mise.Server.Coles;
using Mise.Server.Products;

namespace Mise.UnitTests.Products;

public class ProductSearchTests
{
    private static FoundProduct Found(string title, string grocery, string brand = "Coles", decimal size = 250, string unit = "g") => new("123", brand, title, grocery, size, unit, 500);

    [Theory]
    [InlineData("butter", "Butter Block Unsalted")]
    [InlineData("lemons", "I'm Perfect Lemons Prepack")]
    [InlineData("garlic", "Australian Garlic Loose")]
    public void The_ingredient_itself_comes_before_what_only_mentions_it(string words, string first)
    {
        FoundProduct[] products =
        [
            Found("All Butter Croissants 12 Pack", "Croissant"), Found("Butter Chicken Paste", "Butter chicken sauce"), Found("Butter Garlic", "Garlic butter", "Lurpak"),
            Found("Butter Block Unsalted", "Butter unsalted", "Devondale"), Found("Lemon Cheesecake", "Lemon cheesecake"), Found("Lemon Juice", "Lemon juice"),
            Found("I'm Perfect Lemons Prepack", "Lemon"), Found("Dip Garlic", "Garlic dip"), Found("Australian Garlic Loose", "Garlic Fresh"),
        ];
        Assert.Equal(first, ProductRanking.Best(words, products).First().Title);
    }

    [Theory]
    [InlineData("cocoa powder", "cocoa powder")]
    [InlineData("canned diced tomatoes", "canned diced tomatoes|canned tomatoes")]
    [InlineData("sprinkle of nut-meg", "sprinkle of nut-meg|nutmeg")]
    [InlineData("dark chocolate nestle", "dark chocolate nestle|chocolate nestle|dark chocolate")]
    [InlineData("cooking dark chocolate nestle", "cooking dark chocolate nestle|dark chocolate nestle|cooking dark chocolate|chocolate nestle|dark chocolate|cooking dark")]
    [InlineData("green peppercorns in brine", "green peppercorns in brine|green peppercorns")]
    [InlineData("lemon, juiced", "lemon, juiced|lemon")]
    [InlineData("butter", "butter")]
    public void Plainer_words_are_tried_when_nothing_is_found(string words, string tries) => Assert.Equal(tries.Split('|'), ProductRanking.Tries(words));

    [Theory]
    [InlineData("Coles", "Cocoa Powder", 250, "g", "Coles Cocoa Powder 250g", "https://www.coles.com.au/product/coles-cocoa-powder-250g-123", 250, "g")]
    [InlineData("NESTLÉ", "Bakers' Choice Cocoa", 0.19, "kg", "NESTLÉ Bakers' Choice Cocoa 190g", "https://www.coles.com.au/product/nestle-bakers-choice-cocoa-190g-123", 190, "g")]
    [InlineData("a2", "Milk", 1.5, "l", "a2 Milk 1.5l", "https://www.coles.com.au/product/a2-milk-1.5l-123", 1.5, "l")]
    [InlineData("Coles", "Lemons 5 Pack", 5, "pcs", "Coles Lemons 5 Pack", "https://www.coles.com.au/product/coles-lemons-5-pack-123", 5, "")]
    public void Its_address_reads_back_as_the_same_product(string brand, string title, double size, string unit, string name, string url, double pack, string packUnit)
    {
        var product = Found(title, "", brand, (decimal)size, unit).ToContract();
        Assert.Equal((name, url, pack, packUnit), (product.Name, product.Url, product.PackQuantity, product.PackUnit));

        Assert.Equal("https://productimages.coles.com.au/productimages/1/123.jpg", product.ImageUrl);

        var read = ProductAddress.Read(product.Url)!;
        Assert.Equal(("123", (decimal?)(decimal)pack, packUnit), (read.Stockcode, read.PackQuantity, read.PackUnit));
    }

    [Fact]
    public void A_brand_the_search_had_to_drop_still_goes_first() => Assert.Equal("Baking Dark Chocolate",
        ProductRanking.Best("dark chocolate", [Found("Dark Chocolate", "Dark chocolate"), Found("Baking Dark Chocolate", "Baking dark chocolate", "NESTLÉ")], "dark chocolate nestle").First().Title);

    [Fact]
    public async Task Its_own_errors_are_asked_again_a_few_times()
    {
        var shop = new Shop { Results = 1, Failures = 2 };
        var search = new ProductSearch(new HttpClient(shop), new SearchToken(), Options.Create(new ColesOptions { Enabled = true, SearchPartner = "someone" }));
        Assert.Single(await search.SearchAsync("salt", TestContext.Current.CancellationToken));

        shop.Failures = 3;
        await Assert.ThrowsAsync<HttpRequestException>(() => search.SearchAsync("salt", TestContext.Current.CancellationToken));
        Assert.Equal(0, shop.Failures);
    }

    [Fact]
    public async Task Every_page_is_read_and_the_token_is_kept_until_its_refused()
    {
        var shop = new Shop { Results = 101 };
        var search = new ProductSearch(new HttpClient(shop), new SearchToken(), Options.Create(new ColesOptions { Enabled = true, SearchPartner = "someone" }));

        var found = await search.SearchAsync("salt & pepper", TestContext.Current.CancellationToken);
        Assert.Equal(["10", "11"], found.Select(p => p.Stockcode));
        Assert.Equal(new FoundProduct("10", "Coles", "Salt", "Table salt", 0.5m, "kg", 180) { Barcode = "931", SubstituteGroup = "salts", Alcohol = true }, found[0]);
        Assert.Equal((1, 2), (shop.Tokens, shop.Searches.Count));
        Assert.Contains("query=salt%20%26%20pepper", shop.Searches[0], StringComparison.Ordinal);

        shop.Valid = "t2"; // the first has run out
        await search.SearchAsync("salt", TestContext.Current.CancellationToken);
        Assert.Equal(2, shop.Tokens);

        shop.Valid = "none";
        await Assert.ThrowsAsync<HttpRequestException>(() => search.SearchAsync("salt", TestContext.Current.CancellationToken));
    }

    private sealed class Shop : HttpMessageHandler
    {
        public int Results { get; set; }
        public int Tokens { get; private set; }
        public int Failures { get; set; }
        public string Valid { get; set; } = "t1";
        public List<string> Searches { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post) return Json($$"""{"data":{"accessToken":"t{{++Tokens}}"} }""");
            if (request.Headers.Authorization?.Parameter != Valid) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            if (Failures > 0 && Failures-- > 0) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            var page = Searches.Count;
            Searches.Add(request.RequestUri!.AbsoluteUri);
            return Json($$"""
                {"data":[{"external_id":"1{{page}}","ean":"931","substitute_identifier":"salts","has_alcohol":true,"grocery_name":"Table salt","meta":{"title":"Salt","brand_name":"Coles"},"price":{"price":180},"size":{"size":0.5,"unit_name":"kg"} },
                {"external_id":"x/../y","meta":{"title":"Not a code"} }],"pagination":{ "results":{{Results}} } }
                """);
        }

        private static Task<HttpResponseMessage> Json(string text) => Task.FromResult(new HttpResponseMessage { Content = new StringContent(text, Encoding.UTF8, "application/json") });
    }
}
