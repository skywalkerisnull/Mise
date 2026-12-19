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
            ["Plan", "Recipes", "What can we make", "Cook", "Shopping", "Pantry", "Products", "Freezer", "Takeaway places", "People", "Roast guides"],
            AppNav.Sidebar(isParent: true).Select(i => i.Text));
        var sidebar = AppNav.Sidebar(isParent: false);
        Assert.Equal(("/what-can-we-make", IconName.Search), sidebar.Where(i => i.Text == "What can we make").Select(i => (i.Href, i.Icon)).Single());
        Assert.Equal(("/cook", IconName.Flame), sidebar.Where(i => i.Text == "Cook").Select(i => (i.Href, i.Icon)).Single());
    }

    [Fact]
    public void What_can_we_make_lights_the_recipes_tab_only_on_phone()
    {
        var recipesTab = AppNav.Tabs.Single(t => t.Text == "Recipes");
        Assert.True(AppNav.IsActive(recipesTab, "/what-can-we-make"));
        Assert.False(AppNav.IsActive(AppNav.Tabs.Single(t => t.Text == "Cook"), "/what-can-we-make"));
        Assert.True(AppNav.IsActive(AppNav.Tabs.Single(t => t.Text == "Cook"), "/cook/sessions/abc"));

        // On desktop only "What can we make" lights up, not Recipes too.
        var active = AppNav.Sidebar(isParent: true).Where(i => AppNav.IsActive(i, "/what-can-we-make")).Select(i => i.Text);
        Assert.Equal(["What can we make"], active);
        Assert.Equal(["Cook"], AppNav.Sidebar(isParent: true).Where(i => AppNav.IsActive(i, "/cook")).Select(i => i.Text));
    }

    [Fact]
    public void Takeaway_places_are_in_the_sidebar_and_more_for_everyone()
    {
        foreach (var isParent in new[] { true, false })
        {
            var sidebar = AppNav.Sidebar(isParent).Select(i => i.Text).ToList();
            Assert.Equal(sidebar.IndexOf("Freezer") + 1, sidebar.IndexOf("Takeaway places"));
            var more = AppNav.More(isParent).Select(i => i.Text).ToList();
            Assert.Equal(more.IndexOf("Freezer") + 1, more.IndexOf("Takeaway places"));
        }

        var item = AppNav.Sidebar(false).Single(i => i.Text == "Takeaway places");
        Assert.Equal("/takeaway", item.Href);
        Assert.Equal(IconName.Takeaway, item.Icon);
        var moreTab = AppNav.Tabs.Single(t => t.Text == "More");
        Assert.True(AppNav.IsActive(moreTab, "/takeaway/new"));
    }

    [Fact]
    public void People_come_after_takeaway_places_for_everyone()
    {
        foreach (var isParent in new[] { true, false })
        {
            var sidebar = AppNav.Sidebar(isParent).Select(i => i.Text).ToList();
            Assert.Equal(sidebar.IndexOf("Takeaway places") + 1, sidebar.IndexOf("People"));
            var more = AppNav.More(isParent).Select(i => i.Text).ToList();
            Assert.Equal(more.IndexOf("Takeaway places") + 1, more.IndexOf("People"));
        }

        var item = AppNav.Sidebar(false).Single(i => i.Text == "People");
        Assert.Equal("/people", item.Href);
        Assert.Equal(IconName.People, item.Icon);
        var moreTab = AppNav.Tabs.Single(t => t.Text == "More");
        Assert.True(AppNav.IsActive(moreTab, "/people"));
        Assert.True(AppNav.IsActive(moreTab, "/people/x/edit"));
    }

    [Fact]
    public void Roast_guides_are_for_parents_only()
    {
        Assert.Contains(AppNav.Sidebar(true), i => i.Text == "Roast guides");
        Assert.DoesNotContain(AppNav.Sidebar(false), i => i.Text == "Roast guides");
        Assert.Contains(AppNav.More(true), i => i.Text == "Roast guides");
        Assert.DoesNotContain(AppNav.More(false), i => i.Text == "Roast guides");
        Assert.Equal(["Pantry", "Freezer", "Takeaway places", "People"], AppNav.More(false).Select(i => i.Text));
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
