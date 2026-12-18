using AngleSharp.Dom;
using Mise.Server.Web;
using Mise.Server.Web.Components.Cooking;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Ui;

/// <summary>The start sheet and its timeline (m-start-cooking, m-start-roast, d-start-cooking).</summary>
public class CookingComponentTests
{
    private static async Task<StartCookingModel> Model(bool roast, StartCookingQuery? q = null)
    {
        q ??= new StartCookingQuery();
        var recipe = roast ? RibEye() : Bolognese();
        var profile = roast ? RibEyeProfile() : null;
        var choices = StartCookingModel.Resolve(q, recipe, profile, People(), At(14, 0), Zone);
        var plan = choices.Request is null ? null : roast ? RibEyePlan(choices.Request.WeightGrams, choices.Request.Doneness) : BolognesePlan(choices.Request.Servings);
        await Task.CompletedTask;
        return new StartCookingModel(recipe, profile, People(), choices, plan, choices.Errors, At(14, 0), Zone);
    }

    private static async Task<IElement> Panel(StartCookingModel model) =>
        await UiRenderer.RenderAsync<StartCookingPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Open"] = true });

    [Fact]
    public async Task The_sheet_asks_for_weight_only_when_needed()
    {
        var bolognese = await Panel(await Model(roast: false));
        Assert.Null(bolognese.QuerySelector("#kg"));
        Assert.Null(bolognese.QuerySelector("input[name=doneness]"));

        var roast = await Panel(await Model(roast: true));
        var kg = roast.QuerySelector("input#kg")!;
        Assert.Equal("decimal", kg.GetAttribute("inputmode"));
        Assert.Contains("From the label on the meat", roast.QuerySelector("#kg")!.Closest(".field")!.TextContent);
        var doneness = roast.QuerySelectorAll(".segmented--radios input[name=doneness]");
        Assert.Contains("Medium rare", doneness.Select(d => d.ParentElement!.TextContent.Trim()));
        Assert.NotNull(roast.QuerySelector("input[name=doneness][value=MediumRare][checked]"));
        Assert.Contains("Probe 54 °C in the centre for medium rare", roast.TextContent);
        Assert.Contains("Enter the weight to see the timeline.", roast.QuerySelector("#prep-preview")!.TextContent);
    }

    [Fact]
    public async Task The_sheet_starts_with_a_start_submit()
    {
        var root = await Panel(await Model(roast: false));

        var dialog = root.QuerySelector("dialog#start-panel.panel-dialog.panel--wide")!;
        Assert.Equal("Start cooking", dialog.QuerySelector("h2")!.TextContent.Trim());
        Assert.Contains("Spaghetti bolognese · base recipe serves 4", dialog.TextContent);
        var form = dialog.QuerySelector("form[method=get][action='/recipes/r1/prep']")!;
        Assert.Equal("/recipes/r1/_prep-preview", form.GetAttribute("hx-get"));
        Assert.Equal("#prep-preview", form.GetAttribute("hx-target"));
        var start = form.QuerySelector("button[name=start][value='1']")!;
        Assert.Equal("Start cooking", start.TextContent.Trim());
        Assert.NotNull(form.QuerySelector("button:not([name])[type=submit]"));
        Assert.Equal(4, form.QuerySelectorAll("input[type=checkbox][name=eater][checked]").Length);
        Assert.Equal("1", form.QuerySelector("input[type=hidden][name=eaters_posted]")!.GetAttribute("value"));
        Assert.Equal("4", form.QuerySelector("input#servings")!.GetAttribute("placeholder"));
        Assert.Contains("3¼ portions round up to 4.", form.TextContent);
        Assert.NotNull(form.QuerySelector("input[name=when][value=at][checked]"));
        Assert.Equal("18:30", form.QuerySelector("input#serve[type=time]")!.GetAttribute("value"));
    }

    [Fact]
    public async Task The_preview_summarises_the_scale_and_times()
    {
        var root = await Panel(await Model(roast: false, new StartCookingQuery { Servings = "5" }));

        var preview = root.QuerySelector("section#prep-preview[aria-live=polite]")!;
        Assert.Equal("Ingredients scaled ×1.25", preview.QuerySelector(".alert b")!.TextContent);
        Assert.Contains("Start 5:10 pm · eat 6:30 pm", preview.TextContent);
        Assert.Contains("You changed it to 5.", root.TextContent);
        Assert.Equal("Reset to 4", root.QuerySelector("a.btn--ghost[href*='/recipes/r1/prep']")!.TextContent.Trim());
    }

    [Fact]
    public async Task A_roast_preview_lists_the_timeline()
    {
        var root = await Panel(await Model(roast: true, new StartCookingQuery { Kg = "2.6" }));

        var preview = root.QuerySelector("#prep-preview")!;
        Assert.Equal("Your timeline", preview.QuerySelector("h3")!.TextContent.Trim());
        Assert.Equal("Beef, rolled rib eye", preview.QuerySelector(".rule")!.TextContent.Trim());
        var rows = preview.QuerySelectorAll("ol.cook-timeline > li.row");
        Assert.Equal(7, rows.Length);
        Assert.Equal("3:53 pm", rows[0].QuerySelector(".t-num")!.TextContent.Trim());
        Assert.Equal("Out of the fridge", rows[0].QuerySelector(".row__title")!.TextContent.Trim());
        Assert.Contains("Change the weight and every time updates.", preview.TextContent);
    }

    [Fact]
    public async Task A_bad_weight_is_shown_on_the_field()
    {
        var root = await Panel(await Model(roast: true, new StartCookingQuery { Kg = "40" }));

        Assert.Equal("Weigh it between 0.1 and 15 kg.", root.QuerySelector("#kg-error")!.TextContent.Trim());
        Assert.Equal("40", root.QuerySelector("input#kg")!.GetAttribute("value"));
        Assert.Null(root.QuerySelector(".cook-timeline"));
    }

    [Fact]
    public async Task The_timeline_marks_done_and_next()
    {
        IReadOnlyList<TimelineRow> rows =
        [
            new("5:00 pm", "Start", "", At(17, 0), 10),
            new("5:30 pm", "Simmer", "45 min", At(17, 30), 45),
            new("6:30 pm", "Serve", "", At(18, 30), 0),
        ];

        var root = await UiRenderer.RenderAsync<CookTimeline>(new Dictionary<string, object?> { ["Rows"] = rows, ["Now"] = At(17, 15) });

        Assert.NotNull(root.QuerySelector("ol.list.list--divided.cook-timeline > li:nth-child(1).row.row--done"));
        var next = root.QuerySelector("li:nth-child(2).row--selected")!;
        Assert.Equal("Next", next.QuerySelector(".chip.chip--accent")!.TextContent.Trim());
        Assert.Null(root.QuerySelector("li:nth-child(3).row--selected"));
        Assert.Null(root.QuerySelector("li[data-start]"));

        var live = await UiRenderer.RenderAsync<CookTimeline>(new Dictionary<string, object?> { ["Rows"] = rows, ["Live"] = true });
        Assert.Equal("2026-12-20T07:30:00.0000000Z", live.QuerySelector("li:nth-child(2)")!.GetAttribute("data-start"));
        Assert.Equal("45", live.QuerySelector("li:nth-child(2)")!.GetAttribute("data-minutes"));
    }
}
