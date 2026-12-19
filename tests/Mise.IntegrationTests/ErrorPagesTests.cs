using System.Net;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Mise.IntegrationTests;

/// <summary>
/// A failure or a missing page renders a styled page inside the app shell (m-error, d-notfound), never the framework's
/// error page or the exception's details; the API keeps its own error shape.
/// </summary>
[Collection(MiseCollection.Name)]
public class ErrorPagesTests(MiseFixture fixture)
{
    private static readonly CancellationToken Ct = TestContext.Current.CancellationToken;

    private static async Task<(HttpStatusCode Status, IHtmlDocument Page, string Body)> ReadAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, new HtmlParser().ParseDocument(body), body);
    }

    private static void AssertInTheShell(IHtmlDocument page)
    {
        Assert.NotNull(page.QuerySelector("aside.sidebar nav.nav"));
        Assert.NotNull(page.QuerySelector("nav.tabbar"));
        Assert.NotNull(page.QuerySelector("main#main"));
    }

    private static void AssertNothingLeaks(string body)
    {
        Assert.DoesNotContain(MiseFactory.FailureSecret, body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Stack", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Mise.IntegrationTests", body, StringComparison.Ordinal);
    }

    private static void AssertTheErrorPage(IHtmlDocument page)
    {
        var alert = page.QuerySelector("main .alert.alert--error[role=alert]")!;
        Assert.NotNull(alert);
        Assert.Equal("Couldn't reach Mise. Your changes weren't saved.", alert.QuerySelector("b")!.TextContent);
        Assert.Contains("Check the Wi-Fi, then try again.", alert.TextContent);
        Assert.Equal("Try again", alert.QuerySelector("a.btn")!.TextContent.Trim());
        Assert.Single(page.QuerySelectorAll("h1"));
    }

    [Fact]
    public async Task A_failing_page_shows_the_error_page_in_the_shell_without_internals()
    {
        var client = await fixture.PageClientAsync($"Errol{Guid.NewGuid():N}"[..12]);

        var (status, page, body) = await ReadAsync(await client.GetAsync("/_test/fail?week=1", Ct));

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        AssertTheErrorPage(page);
        AssertInTheShell(page);
        AssertNothingLeaks(body);
        Assert.Equal("Couldn't reach Mise · Mise", page.Title);
        // Try again repeats what failed.
        Assert.Equal("/_test/fail?week=1", page.QuerySelector("main .alert a.btn")!.GetAttribute("href"));
    }

    [Fact]
    public async Task A_failing_form_post_without_javascript_gets_the_error_page()
    {
        var client = await fixture.PageClientAsync($"Errol{Guid.NewGuid():N}"[..12]);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/_test/fail")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["name"] = "Soup" }),
        };
        request.Headers.Referrer = new Uri("https://localhost/plan/2039-01-01");

        var (status, page, body) = await ReadAsync(await client.SendAsync(request, Ct));

        Assert.Equal(HttpStatusCode.InternalServerError, status);
        AssertTheErrorPage(page);
        AssertInTheShell(page);
        AssertNothingLeaks(body);
        // A post can't be repeated by a link: Try again goes back to the page it came from.
        Assert.Equal("/plan/2039-01-01", page.QuerySelector("main .alert a.btn")!.GetAttribute("href"));
    }

    [Fact]
    public async Task A_missing_page_shows_not_found_in_the_shell()
    {
        var client = await fixture.PageClientAsync($"Errol{Guid.NewGuid():N}"[..12]);

        var (status, page, body) = await ReadAsync(await client.GetAsync("/no-such-page", Ct));

        Assert.Equal(HttpStatusCode.NotFound, status);
        AssertInTheShell(page);
        Assert.Equal("We couldn't find that page", page.QuerySelector("main h1")!.TextContent.Trim());
        Assert.Contains("The link may be old, or the recipe was deleted.", page.QuerySelector("main")!.TextContent);
        Assert.Equal(["/plan", "/recipes"], page.QuerySelectorAll("main a.btn").Select(a => a.GetAttribute("href")));
        Assert.Equal("Not found · Mise", page.Title);
        AssertNothingLeaks(body);
    }

    [Fact]
    public async Task The_api_and_htmx_keep_their_own_error_responses()
    {
        var api = await fixture.ApiClientAsync("parent");
        var missing = await api.GetAsync("/v1/no-such-route", Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.DoesNotContain("<html", await missing.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);

        // htmx shows its own toast for a failed request: no page is rendered into the response.
        var client = await fixture.PageClientAsync($"Errol{Guid.NewGuid():N}"[..12]);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/no-such-page");
        request.Headers.Add("HX-Request", "true");
        var fragment = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.NotFound, fragment.StatusCode);
        Assert.DoesNotContain("<html", await fragment.Content.ReadAsStringAsync(Ct), StringComparison.OrdinalIgnoreCase);
    }
}
