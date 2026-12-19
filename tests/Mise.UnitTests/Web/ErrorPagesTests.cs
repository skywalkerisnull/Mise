using Microsoft.AspNetCore.Http;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>Where the error page's Try again goes.</summary>
public class ErrorPagesTests
{
    private static readonly HostString Host = new("mise.example");

    [Fact]
    public void A_failed_page_is_loaded_again() =>
        Assert.Equal("/plan/2026-12-19?q=pie", ErrorPages.TryAgainUrl("GET", "/plan/2026-12-19?q=pie", null, Host));

    [Fact]
    public void A_failed_post_goes_back_to_the_page_it_came_from() =>
        Assert.Equal("/pantry?x=1", ErrorPages.TryAgainUrl("POST", "/pantry", "https://mise.example/pantry?x=1", Host));

    [Theory]
    [InlineData("https://evil.example/pantry")]
    [InlineData("not a url")]
    [InlineData(null)]
    public void A_post_from_elsewhere_or_nowhere_goes_to_the_plan(string? referrer) =>
        Assert.Equal("/plan", ErrorPages.TryAgainUrl("POST", "/pantry", referrer, Host));

    [Fact]
    public void An_unsafe_failed_url_goes_to_the_plan() =>
        Assert.Equal("/plan", ErrorPages.TryAgainUrl("GET", "//evil.example", null, Host));

    [Fact]
    public void Api_hub_health_and_htmx_requests_keep_their_own_errors()
    {
        static HttpRequest Request(string path, bool htmx = false)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = path;
            if (htmx) context.Request.Headers["HX-Request"] = "true";
            return context.Request;
        }

        Assert.True(ErrorPages.KeepsItsOwnErrors(Request("/v1/recipes")));
        Assert.True(ErrorPages.KeepsItsOwnErrors(Request("/hubs/cook")));
        Assert.True(ErrorPages.KeepsItsOwnErrors(Request("/health/ready")));
        Assert.True(ErrorPages.KeepsItsOwnErrors(Request("/plan", htmx: true)));
        Assert.False(ErrorPages.KeepsItsOwnErrors(Request("/plan")));
    }
}
