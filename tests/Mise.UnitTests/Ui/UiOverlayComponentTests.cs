using Microsoft.AspNetCore.Components;
using Mise.Server.Web.Components.Ui;
using static Mise.UnitTests.Ui.UiRenderer;

namespace Mise.UnitTests.Ui;

public class UiOverlayComponentTests
{
    private static Dictionary<string, object?> P(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    private static string[] Classes(AngleSharp.Dom.IElement element) => element.ClassList.ToArray();

    private static Task<AngleSharp.Dom.IElement> RenderOverlay<TComponent>(string id, bool open, RenderFragment? actions = null)
        where TComponent : IComponent =>
        RenderAsync<TComponent>(P(("Id", id), ("Title", "Add dinner"), ("Open", open),
            ("ChildContent", Text("Body text")), ("Actions", actions)));

    [Fact]
    public async Task BottomSheet_is_a_labelled_dialog()
    {
        var root = await RenderOverlay<BottomSheet>("add", open: true, actions: Text("Save"));
        var dialog = root.QuerySelector("dialog#add")!;
        Assert.NotNull(dialog);
        Assert.Equal(["sheet-dialog"], Classes(dialog));
        Assert.True(dialog.HasAttribute("open"));
        Assert.Equal("add-title", dialog.GetAttribute("aria-labelledby"));
        var sheet = dialog.QuerySelector(":scope > div.sheet")!;
        Assert.NotNull(sheet);
        Assert.NotNull(sheet.QuerySelector(".sheet__handle[aria-hidden=true]"));
        var heading = sheet.QuerySelector("h2.t-h2#add-title")!;
        Assert.Equal("Add dinner", heading.TextContent);
        Assert.Contains("Body text", sheet.TextContent);
        Assert.Equal("Save", sheet.QuerySelector(".toolbar")!.TextContent);
    }

    [Fact]
    public async Task Panel_renders_a_sheet_that_becomes_a_drawer_with_a_subtitle()
    {
        var root = await RenderAsync<Overlay>(P(("Kind", OverlayKind.Panel), ("Id", "x"), ("Title", "Friday dinner"),
            ("Subtitle", "Friday 25 December"), ("ChildContent", Text("Body text"))));
        var dialog = root.QuerySelector("dialog#x")!;
        Assert.NotNull(dialog);
        Assert.Equal(["panel-dialog"], Classes(dialog));
        Assert.False(dialog.HasAttribute("open"));
        Assert.Equal("x-title", dialog.GetAttribute("aria-labelledby"));
        var panel = dialog.QuerySelector(":scope > div.sheet.panel")!;
        Assert.NotNull(panel);
        Assert.NotNull(panel.QuerySelector(".sheet__handle[aria-hidden=true]"));
        Assert.Equal("Friday dinner", panel.QuerySelector("h2#x-title")!.TextContent);
        Assert.Equal("Friday 25 December", panel.QuerySelector("h2#x-title + span.t-small.muted")!.TextContent);
        Assert.NotNull(panel.QuerySelector("form[method=dialog] button[aria-label=Close]"));
        Assert.Contains("Body text", panel.TextContent);
    }

    [Fact]
    public async Task Overlays_without_a_subtitle_render_none()
    {
        var root = await RenderOverlay<BottomSheet>("a", open: true);
        Assert.Null(root.QuerySelector(".overlay__head span.t-small"));
    }

    [Fact]
    public async Task Closed_overlay_has_no_open_attribute()
    {
        foreach (var root in new[]
                 {
                     await RenderOverlay<BottomSheet>("a", open: false),
                     await RenderOverlay<Drawer>("b", open: false),
                     await RenderOverlay<Dialog>("c", open: false),
                 })
        {
            var dialog = root.QuerySelector("dialog")!;
            Assert.False(dialog.HasAttribute("open"));
            Assert.Null(dialog.QuerySelector(".toolbar"));
        }
    }

    [Fact]
    public async Task Overlays_close_without_javascript()
    {
        foreach (var root in new[]
                 {
                     await RenderOverlay<BottomSheet>("a", open: true),
                     await RenderOverlay<Drawer>("b", open: true),
                     await RenderOverlay<Dialog>("c", open: true),
                 })
        {
            var close = root.QuerySelector("form[method=dialog] button.btn-icon[aria-label=Close]")!;
            Assert.NotNull(close);
            Assert.Equal("submit", close.GetAttribute("type"));
            Assert.NotNull(close.QuerySelector("svg"));
        }
    }

    [Fact]
    public async Task Drawer_and_dialog_classes()
    {
        var drawer = await RenderOverlay<Drawer>("edit", open: true);
        Assert.NotNull(drawer.QuerySelector("dialog#edit.drawer-dialog[aria-labelledby=edit-title] > .drawer"));
        Assert.Null(drawer.QuerySelector(".sheet__handle"));

        var dialog = await RenderOverlay<Dialog>("confirm", open: true);
        Assert.NotNull(dialog.QuerySelector("dialog#confirm.dialog-modal[aria-labelledby=confirm-title] > .dialog"));
        Assert.Equal("Add dinner", dialog.QuerySelector("h2#confirm-title")!.TextContent);
    }

    [Fact]
    public async Task Overlay_passes_extra_attributes_and_needs_an_id()
    {
        var root = await RenderAsync<Dialog>(P(("Id", "x"), ("Title", "T"), ("class", "wide"), ("hx-target", "this")));
        var dialog = root.QuerySelector("dialog#x")!;
        Assert.Equal(["dialog-modal", "wide"], Classes(dialog));
        Assert.Equal("this", dialog.GetAttribute("hx-target"));

        await Assert.ThrowsAnyAsync<Exception>(() => RenderAsync<BottomSheet>(P(("Title", "No id"))));
    }

    [Fact]
    public async Task Menu_is_a_details_disclosure()
    {
        var root = await RenderAsync<Menu>(P(("Label", "Actions for Tuesday dinner"),
            ("ChildContent", (RenderFragment)(b => b.AddMarkupContent(0, "<a class=\"menu__item\" href=\"/x\">Edit</a>")))));
        var details = root.QuerySelector("details.menu-wrap")!;
        Assert.NotNull(details);
        var summary = details.QuerySelector(":scope > summary.btn-icon")!;
        Assert.NotNull(summary.QuerySelector("svg[aria-hidden=true]"));
        Assert.Equal("Actions for Tuesday dinner", summary.QuerySelector(".sr-only")!.TextContent);
        Assert.NotNull(details.QuerySelector(":scope > div.menu > a.menu__item"));
        Assert.Null(root.QuerySelector("[role=menu]"));
        Assert.Null(root.QuerySelector("[role=menuitem]"));
    }

    [Fact]
    public async Task MenuItem_link_or_button()
    {
        var link = await RenderAsync<MenuItem>(P(("Text", "Edit recipe"), ("Href", "/recipes/1/edit"), ("Icon", IconName.Edit)));
        var a = link.QuerySelector("a.menu__item")!;
        Assert.Equal("/recipes/1/edit", a.GetAttribute("href"));
        Assert.Null(a.GetAttribute("type"));
        Assert.NotNull(a.QuerySelector("svg"));
        Assert.Contains("Edit recipe", a.TextContent);

        var button = await RenderAsync<MenuItem>(P(("Text", "Remove"), ("Danger", true), ("hx-post", "/plan/e1/remove")));
        var b = button.QuerySelector("button[type=submit]")!;
        Assert.Equal(["menu__item", "menu__item--danger"], Classes(b));
        Assert.Equal("/plan/e1/remove", b.GetAttribute("hx-post"));
        Assert.Null(b.QuerySelector("svg"));
        Assert.Equal("Remove", b.TextContent.Trim());
    }
}
