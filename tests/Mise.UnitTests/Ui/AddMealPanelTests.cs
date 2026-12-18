using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Plan;
using static Mise.UnitTests.Ui.UiRenderer;

namespace Mise.UnitTests.Ui;

public class AddMealPanelTests
{
    private static readonly DateOnly Friday = new(2026, 12, 25);

    private static AddMealModel Model(MealKind kind, IReadOnlyList<AddChoice> choices, DateOnly? date = null, string? pick = null,
        IReadOnlyList<AddChoice>? unusable = null, int? servings = null, string? note = null) =>
        new("2026-12-19", date, MealSlot.Dinner, kind, null, pick, choices, unusable ?? [], servings, null, note, null);

    private static Task<AngleSharp.Dom.IElement> RenderAsync(AddMealModel model, bool open = false) =>
        UiRenderer.RenderAsync<AddMealPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Open"] = open });

    [Fact]
    public async Task Takeaway_panel_offers_places_and_prefills_the_usual_order()
    {
        var places = new[]
        {
            new AddChoice("t:p1", "Rosso's Pizza", "Ordered 6 times", Note: "Two large, one garlic bread"),
            new AddChoice("t:p2", "Thai Orchid", "Ordered 4 times", Note: ""),
        };
        var root = await RenderAsync(Model(MealKind.Takeaway, places, Friday, "t:p1", note: "Two large, one garlic bread"), open: true);

        var dialog = root.QuerySelector("dialog#add-panel.panel-dialog[open]")!;
        Assert.Equal("Friday dinner", dialog.QuerySelector("h2#add-panel-title")!.TextContent);
        Assert.Equal("Friday 25 December", dialog.QuerySelector(".overlay__title .t-small")!.TextContent);

        var picker = dialog.QuerySelector("nav.kind-picker[aria-label='What kind of meal']")!;
        var links = picker.QuerySelectorAll("a");
        Assert.Equal(["Cook", "Freezer", "Leftovers", "Takeaway"], links.Select(a => a.TextContent.Trim()));
        Assert.Equal("true", links[3].GetAttribute("aria-current"));
        Assert.Null(links[0].GetAttribute("aria-current"));
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-25&slot=3&kind=recipe", links[0].GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_add?date=2026-12-25&slot=3&kind=recipe", links[0].GetAttribute("hx-get"));
        Assert.Equal("closest .panel-body", links[0].GetAttribute("hx-target"));
        Assert.NotNull(links[3].QuerySelector(".mag.k-takeaway"));

        var form = dialog.QuerySelector("form[method=post][action='/plan/2026-12-19/entries']")!;
        Assert.Equal("takeaway", form.QuerySelector("input[type=hidden][name=kind]")!.GetAttribute("value"));
        Assert.Equal("2026-12-25", form.QuerySelector("input[type=hidden][name=date]")!.GetAttribute("value"));
        Assert.Equal("3", form.QuerySelector("input[type=hidden][name=slot]")!.GetAttribute("value"));
        var radios = form.QuerySelectorAll("label.row input[type=radio][name=pick]");
        Assert.Equal(["t:p1", "t:p2"], radios.Select(r => r.GetAttribute("value")));
        Assert.True(radios[0].HasAttribute("checked"));
        Assert.Equal("Two large, one garlic bread", radios[0].GetAttribute("data-note"));
        Assert.Equal("Plan Thai Orchid for Friday", radios[1].GetAttribute("data-plan"));
        Assert.Equal("Two large, one garlic bread", form.QuerySelector("#t-note")!.GetAttribute("value"));
        Assert.Equal("New place", form.QuerySelector("a[href='/takeaway/new']")!.TextContent.Trim());

        var submit = form.QuerySelectorAll(".add-actions button[name=mode]");
        Assert.Equal(("plan", "Plan Rosso's Pizza for Friday"), (submit[0].GetAttribute("value"), submit[0].TextContent.Trim()));
        Assert.Equal(("vote", "Add as an option to vote on"), (submit[1].GetAttribute("value"), submit[1].TextContent.Trim()));
    }

    [Fact]
    public async Task No_places_yet_says_so()
    {
        var root = await RenderAsync(Model(MealKind.Takeaway, [], Friday));
        Assert.Equal("No takeaway places yet", root.QuerySelector(".empty h2")!.TextContent);
        Assert.NotNull(root.QuerySelector(".empty a[href='/takeaway/new']"));
        Assert.Equal("Plan it", root.QuerySelector("[data-plan-button]")!.TextContent.Trim());
    }

    [Fact]
    public async Task Leftovers_panel_explains_the_fridge_window()
    {
        var usable = new[] { new AddChoice("l:tue", "Spaghetti bolognese", "Tuesday 22 · 3 days earlier, within the fridge window", Day: "Tuesday") };
        var unusable = new[] { new AddChoice("l:sun", "Rolled rib eye roast", "Sunday 20 · 5 days earlier, past the fridge window") };
        var root = await RenderAsync(Model(MealKind.Leftovers, usable, Friday, unusable: unusable, servings: 4));

        Assert.Equal("Leftovers from", root.QuerySelector("h2#add-from")!.TextContent);
        Assert.True(root.QuerySelector("input[name=pick][value='l:tue']")!.HasAttribute("checked"));
        Assert.Equal("Can't use these", root.QuerySelector("h3.section-title")!.TextContent);
        Assert.True(root.QuerySelector("label.row--disabled input[value='l:sun']")!.HasAttribute("disabled"));
        Assert.Equal("4", root.QuerySelector("input#add-servings")!.GetAttribute("value"));
        Assert.Equal("Tuesday will cook 4 more so there's enough.", root.QuerySelector("[data-leftovers-alert]")!.TextContent.Trim());
        Assert.Equal("Plan Spaghetti bolognese for Friday", root.QuerySelector("[data-plan-button]")!.TextContent.Trim());
    }

    [Fact]
    public async Task Without_a_day_the_panel_asks_which_night_and_meal()
    {
        var root = await RenderAsync(Model(MealKind.Recipe, [new AddChoice("r:1", "Zucchini slice", "Serves 4", Servings: 4)]));
        Assert.Equal("Add a meal", root.QuerySelector("h2")!.TextContent);
        Assert.Equal(7, root.QuerySelectorAll(".night-picker input[type=radio][name=date]").Length);
        Assert.True(root.QuerySelector("input[type=radio][name=slot][value='3']")!.HasAttribute("checked"));
        Assert.Null(root.QuerySelector("input[type=hidden][name=date]"));

        var search = root.QuerySelector("input#add-q[name=q][form=add-search]")!;
        Assert.Equal("Search 1 recipes", search.GetAttribute("placeholder"));
        Assert.Equal("#meal-choices", search.GetAttribute("hx-target"));
        Assert.NotNull(root.QuerySelector("form#add-search[method=get][action='/plan/2026-12-19/add']"));
        Assert.Equal("4", root.QuerySelector("input[name=pick]")!.GetAttribute("data-servings"));
        Assert.NotNull(root.QuerySelector("input#add-servings[name=servings]"));
        Assert.Equal("0", root.QuerySelector("input#add-extra[name=extraToFreeze]")!.GetAttribute("value"));

        var noDay = await RenderAsync(Model(MealKind.Leftovers, []));
        Assert.Contains("Choose a day first.", noDay.TextContent);
    }
}
