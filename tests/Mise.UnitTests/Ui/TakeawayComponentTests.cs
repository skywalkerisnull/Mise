using Mise.Contracts.Plans.V1;
using Mise.Server.Web.Components.Plan;
using static Mise.UnitTests.Ui.UiRenderer;

namespace Mise.UnitTests.Ui;

public class TakeawayComponentTests
{
    private static readonly TakeawayPlace Rossos = new()
    {
        Id = "p1", Name = "Rosso's Pizza", MenuUrl = "https://www.rossospizza.com.au/menu", Note = "Two large, one garlic bread", OrderCount = 6,
    };

    private static readonly TakeawayPlace Jetty = new() { Id = "p2", Name = "Fish and chips at the jetty", OrderCount = 2 };

    private static Dictionary<string, object?> P(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    [Fact]
    public async Task Places_list_counts_orders_and_links_menus_safely()
    {
        var root = await RenderAsync<TakeawayPlaceList>(P(("Places", new[] { Rossos, Jetty }), ("IsParent", true)));
        var places = root.QuerySelector("#places[data-closes-panel]")!;
        Assert.NotNull(places);
        var rows = places.QuerySelectorAll("ul.list > li.row.takeaway-place");
        Assert.Equal(2, rows.Length);

        Assert.NotNull(rows[0].QuerySelector(".mag.k-takeaway"));
        var title = rows[0].QuerySelector(".row__title a")!;
        Assert.Equal("Rosso's Pizza", title.TextContent);
        Assert.Equal("/takeaway/p1/edit", title.GetAttribute("href"));
        Assert.Equal("/takeaway/_edit?id=p1", title.GetAttribute("hx-get"));
        Assert.Equal("#panel-host", title.GetAttribute("hx-target"));
        Assert.True(title.HasAttribute("data-panel"));
        Assert.Equal("Ordered 6 times", rows[0].QuerySelector(".row__sub")!.TextContent);
        Assert.Equal("Usual order: Two large, one garlic bread", rows[0].QuerySelector("p.t-small.muted")!.TextContent);
        var menu = rows[0].QuerySelector("a.btn-icon[aria-label='Open Rosso\\'s Pizza menu']")!;
        Assert.Equal("https://www.rossospizza.com.au/menu", menu.GetAttribute("href"));
        Assert.Equal("_blank", menu.GetAttribute("target"));
        Assert.Equal("noopener noreferrer", menu.GetAttribute("rel"));

        Assert.Equal("Ordered twice, no menu link", rows[1].QuerySelector(".row__sub")!.TextContent);
        Assert.Null(rows[1].QuerySelector("a.btn-icon"));
        Assert.Null(rows[1].QuerySelector("p.t-small.muted"));
    }

    [Fact]
    public async Task A_menu_link_that_is_not_a_web_link_is_never_rendered()
    {
        var odd = new TakeawayPlace { Id = "p3", Name = "Odd", MenuUrl = "javascript:alert(1)" };
        var root = await RenderAsync<TakeawayPlaceList>(P(("Places", new[] { odd }), ("IsParent", false)));
        Assert.Null(root.QuerySelector("a[href^=javascript]"));
        Assert.Equal("Not ordered yet, no menu link", root.QuerySelector(".row__sub")!.TextContent);
    }

    [Fact]
    public async Task Children_get_names_without_edit_links()
    {
        var root = await RenderAsync<TakeawayPlaceList>(P(("Places", new[] { Rossos }), ("IsParent", false)));
        Assert.Null(root.QuerySelector(".row__title a"));
        Assert.Equal("Rosso's Pizza", root.QuerySelector(".row__title")!.TextContent);
        Assert.NotNull(root.QuerySelector("a.btn-icon[href='https://www.rossospizza.com.au/menu']"));
    }

    [Fact]
    public async Task No_places_shows_an_empty_state()
    {
        var root = await RenderAsync<TakeawayPlaceList>(P(("Places", Array.Empty<TakeawayPlace>()), ("IsParent", true)));
        Assert.NotNull(root.QuerySelector("#places .empty"));
        Assert.Null(root.QuerySelector("#places ul"));
    }

    [Fact]
    public async Task New_place_form_is_a_panel_that_posts_to_save()
    {
        var root = await RenderAsync<TakeawayPlaceForm>(P(("Place", new TakeawayPlace())));
        var dialog = root.QuerySelector("dialog#place-panel.panel-dialog")!;
        Assert.NotNull(dialog);
        Assert.False(dialog.HasAttribute("open"));
        Assert.Equal("Add place", dialog.QuerySelector("h2")!.TextContent);
        var form = dialog.QuerySelector("form[method=post][action='/takeaway/save']")!;
        Assert.Equal("/takeaway/save", form.GetAttribute("hx-post"));
        Assert.Equal("#places", form.GetAttribute("hx-target"));
        Assert.Equal("", form.QuerySelector("input[type=hidden][name=id]")!.GetAttribute("value") ?? "");
        Assert.NotNull(form.QuerySelector("input#t-name[name=name]"));
        Assert.NotNull(form.QuerySelector("input#t-menu[name=menuUrl][type=url]"));
        Assert.Equal("Must start with https://", form.QuerySelector("#t-menu-hint")!.TextContent);
        Assert.NotNull(form.QuerySelector("textarea#t-note[name=note]"));
        Assert.Equal("Save place", form.QuerySelector("button.btn--primary.btn--lg.btn--block")!.TextContent.Trim());
        Assert.Null(dialog.QuerySelector("form[action$='/delete']"));
    }

    [Fact]
    public async Task Edit_form_keeps_values_shows_errors_and_offers_delete()
    {
        var root = await RenderAsync<TakeawayPlaceForm>(P(("Place", Rossos), ("Open", true),
            ("Errors", new Dictionary<string, string> { ["menu_url"] = "Give a web link starting https:// or http://." })));
        var dialog = root.QuerySelector("dialog#place-panel[open]")!;
        Assert.Equal("Edit place", dialog.QuerySelector("h2")!.TextContent);
        Assert.Equal("p1", dialog.QuerySelector("input[name=id]")!.GetAttribute("value"));
        Assert.Equal("Rosso's Pizza", dialog.QuerySelector("#t-name")!.GetAttribute("value"));
        Assert.Equal("Two large, one garlic bread", dialog.QuerySelector("#t-note")!.TextContent);
        Assert.Equal("Give a web link starting https:// or http://.", dialog.QuerySelector("#t-menu-error")!.TextContent);
        var delete = dialog.QuerySelector("form[method=post][action='/takeaway/p1/delete']")!;
        Assert.Equal("Delete Rosso's Pizza", delete.QuerySelector("button")!.TextContent.Trim());
        Assert.Contains("Nights already planned keep the name.", dialog.TextContent);
    }
}
