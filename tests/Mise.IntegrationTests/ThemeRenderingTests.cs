using AngleSharp.Html.Parser;

namespace Mise.IntegrationTests;

/// <summary>The theme preference is rendered by the server on the html element, so there is no flash.</summary>
[Collection(MiseCollection.Name)]
public class ThemeRenderingTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private async Task<(AngleSharp.Html.Dom.IHtmlDocument Document, string Body)> GetNotFoundAsync(string? cookie)
    {
        var client = await fixture.ApiClientAsync(null);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/not-found");
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        var response = await client.SendAsync(request, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        return (new HtmlParser().ParseDocument(body), body);
    }

    [Fact]
    public async Task The_theme_cookie_is_rendered_on_the_html_element()
    {
        var (document, _) = await GetNotFoundAsync("mise-theme=dark");

        var html = document.DocumentElement;
        Assert.Contains("mise", html.ClassList);
        Assert.Equal("dark", html.GetAttribute("data-theme"));
        Assert.Equal("dark", document.QuerySelector("meta[name=color-scheme]")?.GetAttribute("content"));
    }

    [Fact]
    public async Task No_cookie_renders_auto()
    {
        var (document, _) = await GetNotFoundAsync(null);

        Assert.Equal("auto", document.DocumentElement.GetAttribute("data-theme"));
        Assert.Equal("light dark", document.QuerySelector("meta[name=color-scheme]")?.GetAttribute("content"));
    }

    [Fact]
    public async Task A_hostile_cookie_renders_auto()
    {
        var (document, body) = await GetNotFoundAsync("mise-theme=dark%22%3E%3Cscript%3E");

        Assert.Equal("auto", document.DocumentElement.GetAttribute("data-theme"));
        Assert.DoesNotContain("dark\"><script>", body, StringComparison.Ordinal);
        Assert.DoesNotContain("dark%22%3E%3Cscript%3E", body, StringComparison.Ordinal);
    }
}
