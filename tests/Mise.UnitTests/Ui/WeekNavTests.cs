using AngleSharp.Dom;
using Mise.Server.Web.Components.Plan;

namespace Mise.UnitTests.Ui;

/// <summary>Planning ahead: Previous / This week / Next week and a "Week of…" jump over the next four weeks.</summary>
public class WeekNavTests
{
    private static readonly DateOnly Today = new(2026, 12, 21); // a Monday; this week starts Saturday 19 December

    private static Task<IElement> RenderAsync(string basePath, DateOnly start) =>
        UiRenderer.RenderAsync<WeekNav>(new Dictionary<string, object?> { ["BasePath"] = basePath, ["Start"] = start, ["Today"] = Today });

    private static IElement Link(IElement root, string text) =>
        root.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == text);

    [Fact]
    public async Task Previous_this_and_next_week_are_labelled_links()
    {
        var root = await RenderAsync("/plan", new DateOnly(2026, 12, 26));

        Assert.Equal("Weeks", root.QuerySelector("nav.week-nav")!.GetAttribute("aria-label"));
        Assert.Equal("/plan/2026-12-19", Link(root, "Previous").GetAttribute("href"));
        Assert.Equal("Previous week", Link(root, "Previous").GetAttribute("aria-label"));
        Assert.Equal("/plan/2026-12-19", Link(root, "This week").GetAttribute("href"));
        Assert.Null(Link(root, "This week").GetAttribute("aria-current"));
        Assert.Equal("/plan/2027-01-02", Link(root, "Next week").GetAttribute("href"));
    }

    [Fact]
    public async Task This_week_is_marked_current()
    {
        var root = await RenderAsync("/plan", new DateOnly(2026, 12, 19));

        Assert.Equal("date", Link(root, "This week").GetAttribute("aria-current"));
    }

    [Fact]
    public async Task Week_of_jumps_to_each_of_the_next_four_weeks()
    {
        var root = await RenderAsync("/shopping", new DateOnly(2026, 12, 19));

        var jump = root.QuerySelector("details.week-nav__jump")!;
        Assert.Equal("Week of…", jump.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal(
            ["Week of 26 December", "Week of 2 January", "Week of 9 January", "Week of 16 January"],
            jump.QuerySelectorAll("a").Select(a => a.TextContent.Trim()));
        Assert.Equal(
            ["/shopping/2026-12-26", "/shopping/2027-01-02", "/shopping/2027-01-09", "/shopping/2027-01-16"],
            jump.QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public async Task The_week_shown_is_marked_in_the_jump()
    {
        var root = await RenderAsync("/plan", new DateOnly(2027, 1, 2));

        var current = Assert.Single(root.QuerySelectorAll("details.week-nav__jump a[aria-current]"));
        Assert.Equal("Week of 2 January", current.TextContent.Trim());
    }
}
