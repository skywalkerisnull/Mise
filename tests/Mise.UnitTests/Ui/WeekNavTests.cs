using AngleSharp.Dom;
using Mise.Server.Web.Components.Plan;

namespace Mise.UnitTests.Ui;

/// <summary>
/// Planning ahead in one compact row: ‹ (previous week), the week as the trigger for a "Week of…" jump over the next four
/// weeks, › (next week), and a small "This week" link only when another week is shown.
/// </summary>
public class WeekNavTests
{
    private static readonly DateOnly Today = new(2026, 12, 21); // a Monday; this week starts Saturday 19 December

    private static Task<IElement> RenderAsync(string basePath, DateOnly start, string? label = null) =>
        UiRenderer.RenderAsync<WeekNav>(new Dictionary<string, object?> { ["BasePath"] = basePath, ["Start"] = start, ["Today"] = Today, ["Label"] = label });

    [Fact]
    public async Task Previous_and_next_week_are_icon_links_either_side_of_the_week()
    {
        var root = await RenderAsync("/plan", new DateOnly(2026, 12, 26));

        var nav = root.QuerySelector("nav.week-nav")!;
        Assert.Equal("Weeks", nav.GetAttribute("aria-label"));
        var previous = nav.QuerySelector("a.btn-icon[aria-label='Previous week']")!;
        Assert.Equal("/plan/2026-12-19", previous.GetAttribute("href"));
        Assert.Equal("", previous.TextContent.Trim());
        Assert.Equal("/plan/2027-01-02", nav.QuerySelector("a.btn-icon[aria-label='Next week']")!.GetAttribute("href"));

        // In order: ‹, the week, › on one row.
        var row = nav.QuerySelector(".week-nav__row")!;
        Assert.Equal(["Previous week", null, "Next week"], row.Children.Select(c => c.GetAttribute("aria-label")));
        Assert.Equal("Sat 26 December – Fri 1 January", row.QuerySelector("summary")!.TextContent.Trim());
    }

    [Fact]
    public async Task This_week_shows_only_away_from_this_week()
    {
        var away = await RenderAsync("/plan", new DateOnly(2026, 12, 26));
        var link = away.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == "This week");
        Assert.Equal("/plan/2026-12-19", link.GetAttribute("href"));
        Assert.Contains("chip", link.ClassList);

        var current = await RenderAsync("/plan", new DateOnly(2026, 12, 19));
        Assert.DoesNotContain(current.QuerySelectorAll("a"), a => a.TextContent.Trim() == "This week");
    }

    [Fact]
    public async Task The_week_opens_a_jump_to_each_of_the_next_four_weeks()
    {
        var root = await RenderAsync("/shopping", new DateOnly(2026, 12, 19));

        var jump = root.QuerySelector("details.week-nav__jump")!;
        Assert.Equal("Sat 19 – Fri 25 December", jump.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal(
            ["Week of 26 December", "Week of 2 January", "Week of 9 January", "Week of 16 January"],
            jump.QuerySelectorAll("a").Select(a => a.TextContent.Trim()));
        Assert.Equal(
            ["/shopping/2026-12-26", "/shopping/2027-01-02", "/shopping/2027-01-09", "/shopping/2027-01-16"],
            jump.QuerySelectorAll("a").Select(a => a.GetAttribute("href")));
    }

    [Fact]
    public async Task A_page_that_already_titles_the_week_can_label_the_trigger()
    {
        var root = await RenderAsync("/plan", new DateOnly(2026, 12, 19), "This week");

        Assert.Equal("This week", root.QuerySelector("details.week-nav__jump summary")!.TextContent.Trim());
    }

    [Fact]
    public async Task The_week_shown_is_marked_in_the_jump()
    {
        var root = await RenderAsync("/plan", new DateOnly(2027, 1, 2));

        var current = Assert.Single(root.QuerySelectorAll("details.week-nav__jump a[aria-current]"));
        Assert.Equal("Week of 2 January", current.TextContent.Trim());
    }
}
