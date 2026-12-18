using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public class TakeawayRulesTests
{
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hi")]
    [InlineData("//evil.example")]
    [InlineData("ftp://x.example")]
    [InlineData("rossos.com.au/menu")]
    [InlineData("https://")]
    public void Menu_url_must_be_absolute_http_or_https(string url)
    {
        Assert.Contains("menu_url", TakeawayRules.Validate(new TakeawayPlace { Name = "Rosso's", MenuUrl = url }).Keys);
    }

    [Fact]
    public void Menu_urls_are_capped_at_500()
    {
        var tooLong = "https://rossos.example/" + new string('a', 501 - "https://rossos.example/".Length);
        Assert.Equal(501, tooLong.Length);

        Assert.Contains("menu_url", TakeawayRules.Validate(new TakeawayPlace { Name = "Rosso's", MenuUrl = tooLong }).Keys);
    }

    [Theory]
    [InlineData("https://rossos.example/menu")]
    [InlineData("http://rossos.example")]
    [InlineData("")]
    public void Web_links_and_no_link_are_fine(string url)
    {
        Assert.Empty(TakeawayRules.Validate(new TakeawayPlace { Name = "Rosso's", MenuUrl = url }));
    }

    [Fact]
    public void Name_is_required_and_at_most_80()
    {
        Assert.Contains("name", TakeawayRules.Validate(new TakeawayPlace { Name = "  " }).Keys);
        Assert.Contains("name", TakeawayRules.Validate(new TakeawayPlace { Name = new string('a', 81) }).Keys);
        Assert.Empty(TakeawayRules.Validate(new TakeawayPlace { Name = new string('a', 80) }));
    }

    [Fact]
    public void Notes_are_capped_at_200()
    {
        Assert.Contains("note", TakeawayRules.Validate(new TakeawayPlace { Name = "Rosso's", Note = new string('a', 201) }).Keys);
    }

    [Fact]
    public void NameKey_ignores_case_and_spacing()
    {
        Assert.Equal("rosso's pizza", TakeawayRules.NameKey("  Rosso's   PIZZA "));
    }
}
