using Microsoft.AspNetCore.Http;
using Mise.Server.Web;

namespace Mise.UnitTests;

public class ThemeTests
{
    [Theory]
    [InlineData("light", ThemeChoice.Light)]
    [InlineData("DARK", ThemeChoice.Dark)]
    [InlineData("auto", ThemeChoice.Auto)]
    public void Parse_reads_the_three_values(string value, ThemeChoice expected) =>
        Assert.Equal(expected, Theme.Parse(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("purple")]
    [InlineData("dark\"><script>")]
    [InlineData(" light")]
    public void Parse_unknown_or_hostile_values_fall_back_to_auto(string? value) =>
        Assert.Equal(ThemeChoice.Auto, Theme.Parse(value));

    [Fact]
    public void Attribute_and_color_scheme_match_the_choice()
    {
        Assert.Equal("dark", Theme.ToAttribute(ThemeChoice.Dark));
        Assert.Equal("dark", Theme.ColorScheme(ThemeChoice.Dark));
        Assert.Equal("light", Theme.ToAttribute(ThemeChoice.Light));
        Assert.Equal("light", Theme.ColorScheme(ThemeChoice.Light));
        Assert.Equal("auto", Theme.ToAttribute(ThemeChoice.Auto));
        Assert.Equal("light dark", Theme.ColorScheme(ThemeChoice.Auto));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cookie_lasts_a_year_and_is_lax(bool secure)
    {
        var now = new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.FromHours(10));

        var options = Theme.CookieOptions(secure, now);

        Assert.Equal(now.AddDays(365), options.Expires);
        Assert.Equal(SameSiteMode.Lax, options.SameSite);
        Assert.True(options.HttpOnly);
        Assert.True(options.IsEssential);
        Assert.Equal("/", options.Path);
        Assert.Equal(secure, options.Secure);
    }

    [Fact]
    public void FromRequest_reads_the_cookie()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers.Cookie = "mise-theme=dark";

        Assert.Equal(ThemeChoice.Dark, Theme.FromRequest(http.Request));
        Assert.Equal(ThemeChoice.Auto, Theme.FromRequest(new DefaultHttpContext().Request));
    }

    [Theory]
    [InlineData("/recipes?q=pie", "/recipes?q=pie")]
    [InlineData("/more", "/more")]
    [InlineData("/", "/")]
    [InlineData("https://evil.example/", "/plan")]
    [InlineData("//evil.example", "/plan")]
    [InlineData("/\\evil.example", "/plan")]
    [InlineData("/plan\r\nLocation: https://evil.example", "/plan")]
    [InlineData("", "/plan")]
    [InlineData(null, "/plan")]
    [InlineData("javascript:alert(1)", "/plan")]
    public void SafeReturnUrl_only_allows_local_paths(string? input, string expected) =>
        Assert.Equal(expected, Theme.SafeReturnUrl(input));
}
