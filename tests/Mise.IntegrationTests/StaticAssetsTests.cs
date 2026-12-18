using System.Net;

namespace Mise.IntegrationTests;

/// <summary>The design system's assets come from our own origin, without a session.</summary>
[Collection(MiseCollection.Name)]
public class StaticAssetsTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rubik_is_served_from_our_own_origin()
    {
        var client = await fixture.ApiClientAsync(null);

        var response = await client.GetAsync("/fonts/rubik-latin-wght-normal.woff2", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("font/woff2", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal("wOF2"u8.ToArray(), body.Take(4).ToArray());
    }

    [Fact]
    public async Task The_stylesheet_loads_no_third_party_fonts()
    {
        var client = await fixture.ApiClientAsync(null);

        var response = await client.GetAsync("/css/mise.css", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var css = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("url(\"../fonts/rubik-latin-wght-normal.woff2\")", css, StringComparison.Ordinal);
        Assert.DoesNotContain("googleapis", css, StringComparison.Ordinal);
        Assert.DoesNotContain("gstatic", css, StringComparison.Ordinal);
    }
}
