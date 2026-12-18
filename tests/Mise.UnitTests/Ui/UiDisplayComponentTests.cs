using Mise.Server.Web.Components.Ui;
using static Mise.UnitTests.Ui.UiRenderer;

namespace Mise.UnitTests.Ui;

public class UiDisplayComponentTests
{
    private static Dictionary<string, object?> P(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    private static string[] Classes(AngleSharp.Dom.IElement element) => element.ClassList.ToArray();

    [Fact]
    public async Task Every_icon_is_decorative_and_stroked()
    {
        foreach (var name in Enum.GetValues<IconName>())
        {
            var root = await RenderAsync<Icon>(P(("Name", name)));
            var svgs = root.QuerySelectorAll("svg");
            Assert.Single(svgs);
            var svg = svgs[0];
            Assert.Equal("true", svg.GetAttribute("aria-hidden"));
            Assert.Equal("false", svg.GetAttribute("focusable"));
            Assert.NotEmpty(svg.Children);
            if (name == IconName.Grip)
            {
                Assert.Equal("currentColor", svg.GetAttribute("fill"));
                Assert.Equal("0 0 12 18", svg.GetAttribute("viewBox"));
            }
            else
            {
                Assert.Equal("currentColor", svg.GetAttribute("stroke"));
                Assert.Equal("none", svg.GetAttribute("fill"));
                Assert.Equal("0 0 24 24", svg.GetAttribute("viewBox"));
            }
        }
    }

    [Fact]
    public async Task Minus_and_info_icons_exist()
    {
        var minus = await RenderAsync<Icon>(P(("Name", IconName.Minus)));
        Assert.NotNull(minus.QuerySelector("path[d='M5 12h14']"));
        var info = await RenderAsync<Icon>(P(("Name", IconName.Info)));
        Assert.NotNull(info.QuerySelector("circle[r='9']"));
    }

    [Fact]
    public async Task Button_with_href_is_a_link()
    {
        var root = await RenderAsync<Button>(P(("Href", "/recipes/new"), ("Variant", ButtonVariant.Primary),
            ("ChildContent", Text("New recipe"))));
        var a = root.QuerySelector("a.btn.btn--primary");
        Assert.NotNull(a);
        Assert.Equal("/recipes/new", a.GetAttribute("href"));
        Assert.False(a.HasAttribute("type"));
        Assert.Contains("New recipe", a.TextContent);
        Assert.Null(root.QuerySelector("button"));
    }

    [Fact]
    public async Task Button_defaults_to_a_submit_button()
    {
        var root = await RenderAsync<Button>(P(("ChildContent", Text("Save"))));
        var button = root.QuerySelector("button[type=submit].btn.btn--primary");
        Assert.NotNull(button);
        Assert.Equal("Save", button.TextContent.Trim());
    }

    [Fact]
    public async Task Button_variants_and_sizes_map_to_classes()
    {
        var root = await RenderAsync<Button>(P(("Variant", ButtonVariant.DangerSecondary), ("Size", UiSize.Sm),
            ("Block", true), ("Icon", IconName.Trash), ("ChildContent", Text("Delete"))));
        var button = root.QuerySelector("button")!;
        Assert.Equal(["btn", "btn--danger-secondary", "btn--sm", "btn--block"], Classes(button));
        Assert.NotNull(button.QuerySelector("svg"));
        Assert.Equal("svg", button.FirstElementChild!.LocalName);
    }

    [Fact]
    public async Task Button_merges_extra_class_and_passes_htmx()
    {
        var root = await RenderAsync<Button>(P(("class", "x"), ("hx-post", "/a"), ("ChildContent", Text("Go"))));
        var button = root.QuerySelector("button")!;
        Assert.Contains("btn", Classes(button));
        Assert.Contains("x", Classes(button));
        Assert.Equal("/a", button.GetAttribute("hx-post"));
    }

    [Fact]
    public async Task IconButton_has_an_accessible_name()
    {
        var root = await RenderAsync<IconButton>(P(("Icon", IconName.ChevronLeft), ("Label", "Previous week"),
            ("Primary", true)));
        var button = root.QuerySelector("button.btn-icon.btn-icon--primary")!;
        Assert.Equal("Previous week", button.GetAttribute("aria-label"));
        Assert.Equal("submit", button.GetAttribute("type"));
        Assert.NotNull(button.QuerySelector("svg[aria-hidden=true]"));

        var link = await RenderAsync<IconButton>(P(("Icon", IconName.Close), ("Label", "Close"), ("Small", true),
            ("Href", "/plan")));
        var a = link.QuerySelector("a.btn-icon.btn-icon--sm")!;
        Assert.Equal("/plan", a.GetAttribute("href"));
        Assert.Equal("Close", a.GetAttribute("aria-label"));
    }

    [Fact]
    public async Task Kind_chip_shows_colour_icon_and_word()
    {
        var root = await RenderAsync<Chip>(P(("Kind", KindTone.Freezer), ("Icon", IconName.Freezer),
            ("ChildContent", Text("Freezer"))));
        var chip = root.QuerySelector("span.chip.chip--kind.k-freezer")!;
        Assert.NotNull(chip.QuerySelector("svg"));
        Assert.Contains("Freezer", chip.TextContent);
    }

    [Fact]
    public async Task Chip_as_button_is_a_tap_target()
    {
        var root = await RenderAsync<Chip>(P(("Element", ChipElement.Button), ("Variant", ChipVariant.Selected),
            ("ChildContent", Text("Dinner"))));
        Assert.NotNull(root.QuerySelector("button[type=submit].chip.chip--tap.chip--selected"));

        var link = await RenderAsync<Chip>(P(("Element", ChipElement.Link), ("Href", "/recipes?tag=quick"),
            ("ChildContent", Text("Quick"))));
        Assert.Equal("/recipes?tag=quick", link.QuerySelector("a.chip")!.GetAttribute("href"));
    }

    [Fact]
    public async Task Magnet_takes_the_kind_colour()
    {
        var root = await RenderAsync<Magnet>(P(("Icon", IconName.Recipe), ("Kind", KindTone.Recipe), ("Size", UiSize.Lg)));
        var mag = root.QuerySelector("span.mag.mag--lg.k-recipe")!;
        Assert.Equal("true", mag.GetAttribute("aria-hidden"));
        Assert.NotNull(mag.QuerySelector("svg"));

        var success = await RenderAsync<Magnet>(P(("Icon", IconName.Check), ("Size", UiSize.Sm), ("Success", true)));
        Assert.NotNull(success.QuerySelector("span.mag.mag--sm.mag--success"));
    }

    [Fact]
    public async Task DayBlock_shows_short_day_and_date()
    {
        var date = new DateOnly(2026, 12, 19);
        var filled = await RenderAsync<DayBlock>(P(("Date", date), ("Kind", KindTone.Takeaway)));
        var block = filled.QuerySelector("span.dayblock.k-takeaway")!;
        Assert.Equal("Sat", block.QuerySelector("span")!.TextContent);
        Assert.Equal("19", block.QuerySelector("b")!.TextContent);

        var vote = await RenderAsync<DayBlock>(P(("Date", date), ("State", DayBlockState.Vote)));
        Assert.NotNull(vote.QuerySelector(".dayblock.dayblock--vote"));
        var empty = await RenderAsync<DayBlock>(P(("Date", date), ("State", DayBlockState.Empty)));
        Assert.NotNull(empty.QuerySelector(".dayblock.dayblock--empty"));
    }

    [Fact]
    public async Task Card_variants()
    {
        var outline = await RenderAsync<Card>(P(("Variant", CardVariant.Outline), ("ChildContent", Text("x"))));
        Assert.Equal(["card", "card--outline"], Classes(outline.QuerySelector("section")!));

        var link = await RenderAsync<Card>(P(("Href", "/recipes/1"), ("ChildContent", Text("Pie"))));
        Assert.Equal("/recipes/1", link.QuerySelector("a.card")!.GetAttribute("href"));

        var li = await RenderAsync<Card>(P(("Tag", "li"), ("Variant", CardVariant.Add), ("ChildContent", Text("Add"))));
        Assert.NotNull(li.QuerySelector("li.card.card--add"));

        await Assert.ThrowsAnyAsync<Exception>(() => RenderAsync<Card>(P(("Tag", "script"))));
    }

    [Fact]
    public async Task Avatar_initial_and_stable_colour()
    {
        var first = await RenderAsync<Avatar>(P(("Name", "ella")));
        var again = await RenderAsync<Avatar>(P(("Name", "ella")));
        var a = first.QuerySelector("span.avatar")!;
        Assert.Equal("E", a.TextContent);
        Assert.Equal("true", a.GetAttribute("aria-hidden"));
        Assert.Equal(a.ClassName, again.QuerySelector("span.avatar")!.ClassName);
        // "ELLA": 69 + 76 + 76 + 65 = 286; 286 % 5 = 1 → 2 → pb
        Assert.Contains("pb", Classes(a));

        var fixedColour = await RenderAsync<Avatar>(P(("Name", "Mum"), ("Colour", 3), ("Large", true), ("Alert", true)));
        Assert.Equal(["avatar", "pc", "avatar--lg", "avatar--alert"], Classes(fixedColour.QuerySelector("span")!));
    }

    [Fact]
    public async Task Error_alert_is_announced()
    {
        var error = await RenderAsync<Alert>(P(("Tone", AlertTone.Error), ("ChildContent", Text("Could not save"))));
        var e = error.QuerySelector("div.alert.alert--error[role=alert]")!;
        Assert.NotNull(e.QuerySelector("svg"));
        Assert.Contains("Could not save", e.TextContent);

        var info = await RenderAsync<Alert>(P(("Tone", AlertTone.Info), ("ChildContent", Text("Note"))));
        Assert.NotNull(info.QuerySelector("div.alert.alert--info[role=status]"));
    }

    [Fact]
    public async Task Toast_is_a_status()
    {
        var root = await RenderAsync<Toast>(P(("Icon", IconName.Check), ("ChildContent", Text("Planned"))));
        var toast = root.QuerySelector("div.toast[role=status]")!;
        Assert.NotNull(toast.QuerySelector("svg"));
        Assert.Contains("Planned", toast.TextContent);
    }

    [Fact]
    public async Task EmptyState_can_be_the_page_title()
    {
        var page = await RenderAsync<EmptyState>(P(("Title", "Nothing here"), ("IsPageTitle", true),
            ("Icon", IconName.Calendar), ("ChildContent", Text("Try again")), ("Actions", Text("act"))));
        Assert.Equal("Nothing here", page.QuerySelector("section.empty h1.t-h1")!.TextContent);
        Assert.NotNull(page.QuerySelector("section.empty span.mag.mag--lg svg"));
        Assert.Null(page.QuerySelector("h2"));

        var section = await RenderAsync<EmptyState>(P(("Title", "Nothing here")));
        Assert.Equal("Nothing here", section.QuerySelector("section.empty h2.t-h2")!.TextContent);
        Assert.Null(section.QuerySelector("h1"));
    }

    [Fact]
    public async Task PageHeader_renders_one_h1_and_a_phone_back_link()
    {
        var root = await RenderAsync<PageHeader>(P(("Title", "Pantry"), ("Sub", "What we have at home"),
            ("BackHref", "/more"), ("BackLabel", "Back to More")));
        Assert.Single(root.QuerySelectorAll("h1"));
        var header = root.QuerySelector("div.toolbar.page-header")!;
        Assert.Equal("Pantry", header.QuerySelector("h1.t-h1")!.TextContent);
        Assert.Equal("What we have at home", header.QuerySelector("p.t-small.muted")!.TextContent);
        var back = header.QuerySelector("a.only-phone")!;
        Assert.Equal("Back to More", back.GetAttribute("aria-label"));
        Assert.Equal("/more", back.GetAttribute("href"));

        var plain = await RenderAsync<PageHeader>(P(("Title", "Recipes")));
        Assert.Null(plain.QuerySelector("a"));
        Assert.Null(plain.QuerySelector("p"));
    }

    [Fact]
    public void Css_join_and_attrs_merge_classes()
    {
        Assert.Equal("a b", Css.Join("a", null, "", " ", "b"));
        var attrs = Css.Attrs("btn", new Dictionary<string, object> { ["class"] = "x", ["id"] = "go" });
        Assert.Equal("btn x", attrs["class"]);
        Assert.Equal("go", attrs["id"]);
        Assert.Equal("btn", Css.Attrs("btn", null)["class"]);
    }
}
