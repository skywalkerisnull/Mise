using System.Security.Claims;
using Mise.Server.Auth;
using Mise.Server.Web;
using Mise.Server.Web.Components.Ui;

namespace Mise.UnitTests;

public class AppNavTests
{
    [Fact]
    public void Tabs_are_plan_recipes_cook_shopping_more()
    {
        Assert.Equal(["Plan", "Recipes", "Cook", "Shopping", "More"], AppNav.Tabs.Select(t => t.Text));
        Assert.Equal(
            [IconName.Calendar, IconName.Book, IconName.Flame, IconName.Cart, IconName.Menu],
            AppNav.Tabs.Select(t => t.Icon));
        Assert.Equal(["/plan", "/recipes", "/cook", "/shopping", "/more"], AppNav.Tabs.Select(t => t.Href));
    }

    [Fact]
    public void Sidebar_lists_the_pages_that_exist()
    {
        Assert.Equal(
            ["Plan", "Recipes", "What can we make", "Shopping", "Pantry", "Freezer", "Roast guides"],
            AppNav.Sidebar(isParent: true).Select(i => i.Text));
    }

    [Fact]
    public void Roast_guides_are_for_parents_only()
    {
        Assert.Contains(AppNav.Sidebar(true), i => i.Text == "Roast guides");
        Assert.DoesNotContain(AppNav.Sidebar(false), i => i.Text == "Roast guides");
        Assert.Contains(AppNav.More(true), i => i.Text == "Roast guides");
        Assert.DoesNotContain(AppNav.More(false), i => i.Text == "Roast guides");
        Assert.Equal(["Pantry", "Freezer"], AppNav.More(false).Select(i => i.Text));
    }

    [Theory]
    [InlineData("Plan", "/plan", true)]
    [InlineData("Plan", "/plan/2026-12-19", true)]
    [InlineData("Recipes", "/recipes/abc/prep", true)]
    [InlineData("Recipes", "/recipesx", false)]
    [InlineData("More", "/freezer", true)]
    [InlineData("More", "/settings", true)]
    [InlineData("More", "/roasts/abc/edit", true)]
    [InlineData("Shopping", "/shopping/2026-12-19", true)]
    [InlineData("Plan", "/", false)]
    public void IsActive_matches_whole_path_segments(string tab, string path, bool expected)
    {
        var item = AppNav.Tabs.Single(t => t.Text == tab);
        Assert.Equal(expected, AppNav.IsActive(item, path));
    }

    [Theory]
    [InlineData(MiseRoles.Parent, true)]
    [InlineData(MiseRoles.Child, true)]
    [InlineData("guest", false)]
    [InlineData(null, false)]
    public void Members_are_parents_and_children(string? role, bool expected)
    {
        var claims = role is null ? [] : new[] { new Claim(MiseRoles.ClaimType, role) };
        var user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        Assert.Equal(expected, SignedIn.IsMember(user));
    }

    [Fact]
    public void An_anonymous_user_is_not_a_member() =>
        Assert.False(SignedIn.IsMember(new ClaimsPrincipal(new ClaimsIdentity())));
}
