using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Mise.Server.Coles;
using Mise.Server.Data;

namespace Mise.IntegrationTests;

/// <summary>Products found are kept, and the same words answered from what was kept.</summary>
[Collection(MiseCollection.Name)]
public class ProductCacheTests(MiseFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Shop shop = new();
    private readonly Clock clock = new();
    private readonly string tag = Guid.NewGuid().ToString("N")[..6];

    [Fact]
    public async Task The_same_words_are_asked_once_until_theyre_old()
    {
        FoundProduct butter = new("70001", "Coles", "Butter", "Butter salted", 0.25m, "kg", 400) { Barcode = "931", SubstituteGroup = "butters", Alcohol = false };
        FoundProduct wine = new("70002", "Tamar", "Butter Chardonnay", "White wine", 750, "ml", 1800) { Alcohol = true };
        shop.Found = [wine, butter];
        Assert.Equal([wine, butter], await SearchAsync($"Butter {tag}"));
        Assert.Equal([wine, butter], await SearchAsync($"  butter   {tag.ToUpperInvariant()} ")); // everything, in the order it came
        Assert.Equal(1, shop.Asked);

        await SearchAsync($"butter {tag} unsalted"); // other words
        Assert.Equal(2, shop.Asked);

        clock.Now += ProductCache.Fresh;
        shop.Down = true;
        Assert.Equal([wine, butter], await SearchAsync($"butter {tag}")); // old beats nothing
        shop.Down = false;
        shop.Found = [butter with { PriceCents = 450 }];
        Assert.Equal(450, Assert.Single(await SearchAsync($"butter {tag}")).PriceCents);
        Assert.Equal(450, Assert.Single(await SearchAsync($"butter {tag}")).PriceCents);
        Assert.Equal(4, shop.Asked);

        using var scope = fixture.Factory.Services.CreateScope();
        var kept = await scope.ServiceProvider.GetRequiredService<MiseDbContext>().ShopProducts.Where(p => p.Stockcode == "70001" || p.Stockcode == "70002").ToListAsync(Ct);
        Assert.Equal(2, kept.Count); // one no longer found is still known
    }

    [Fact]
    public async Task Nothing_found_is_asked_again_the_next_day_and_a_failure_isnt_kept()
    {
        shop.Down = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => SearchAsync($"zzz {tag}"));
        shop.Down = false;
        Assert.Empty(await SearchAsync($"zzz {tag}"));
        Assert.Empty(await SearchAsync($"zzz {tag}"));
        Assert.Equal(2, shop.Asked);
        clock.Now += ProductCache.FreshNothing;
        await SearchAsync($"zzz {tag}");
        Assert.Equal(3, shop.Asked);
    }

    [Fact]
    public async Task Searches_at_the_same_time_can_find_the_same_new_product()
    {
        shop.Found = [new($"8{Random.Shared.Next(1_000_000, 9_999_999)}", "Coles", "Salt", "Table salt", 1, "kg", 100)];
        var all = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => SearchAsync($"salt {tag} {i / 2}")));
        Assert.All(all, found => Assert.Equal(shop.Found, found));
    }

    private async Task<IReadOnlyList<FoundProduct>> SearchAsync(string words)
    {
        using var scope = fixture.Factory.Services.CreateScope(); // a request each
        return await new ProductCache(scope.ServiceProvider.GetRequiredService<MiseDbContext>(), shop, clock).SearchAsync(words, Ct);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Shop : IProductSearch
    {
        private int asked;
        public int Asked => asked;
        public bool Down { get; set; }
        public IReadOnlyList<FoundProduct> Found { get; set; } = [];

        public Task<IReadOnlyList<FoundProduct>> SearchAsync(string words, CancellationToken ct)
        {
            Interlocked.Increment(ref asked);
            return Down ? throw new HttpRequestException("down") : Task.FromResult(Found);
        }
    }
}
