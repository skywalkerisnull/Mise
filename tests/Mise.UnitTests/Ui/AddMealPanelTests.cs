using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Plan;
using Mise.UnitTests.Web;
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
    public async Task The_actions_sit_in_a_footer_bar_at_the_end_of_the_form()
    {
        // The bar is sticky (mise.css .panel-actions), so Plan and vote stay in sight however long the list is.
        var root = await RenderAsync(Model(MealKind.Recipe, Fritters, Friday, "r:1"), open: true);
        var form = root.QuerySelector("form.add-form")!;
        var bar = form.Children.Last();
        Assert.True(bar.ClassList.Contains("actionbar") && bar.ClassList.Contains("panel-actions"), bar.ClassName);
        Assert.Equal(["plan", "vote"], bar.QuerySelectorAll("button[name=mode]").Select(b => b.GetAttribute("value")));
    }

    private static readonly AddChoice[] Dinners =
    [
        new("r:1", "Pasta", "Serves 4", Servings: 4), new("r:2", "Chicken curry", "Serves 6", Servings: 6), new("r:3", "Tacos", "Serves 4", Servings: 4),
    ];

    private static (string? Value, bool Checked)[] Picks(AngleSharp.Dom.IElement root, string type) =>
        root.QuerySelectorAll($"#meal-choices label.add-choice input[type={type}][name=pick]").Select(i => (i.GetAttribute("value"), i.HasAttribute("checked"))).ToArray();

    [Fact]
    public async Task Several_recipes_can_be_ticked_at_once()
    {
        var root = await RenderAsync(Model(MealKind.Recipe, Dinners, Friday) with { Picks = ["r:1", "r:2"] });

        Assert.Equal("group", root.QuerySelector("#meal-choices")!.GetAttribute("role"));
        Assert.Equal([("r:1", true), ("r:2", true), ("r:3", false)], Picks(root, "checkbox"));
        Assert.Equal(3, root.QuerySelectorAll("#meal-choices label.add-choice .check[aria-hidden=true]").Length); // a box on each row, ticked or not
        var plan = root.QuerySelector("[data-plan-button]")!;
        Assert.Equal("Plan 2 meals for Friday", plan.TextContent.Trim());
        Assert.Equal("Plan {n} meals for Friday", plan.GetAttribute("data-plan-many"));
        Assert.Equal("Plan it", plan.GetAttribute("data-plan-none"));
        Assert.Equal("Plan Tacos for Friday", root.QuerySelector("input[name=pick][value='r:3']")!.GetAttribute("data-plan"));
        Assert.Contains("Tick one or more", root.QuerySelector("form.add-form")!.TextContent);
        // A search keeps what's ticked: it sends the ticked rows along.
        Assert.Equal("#meal-choices", root.QuerySelector("#add-q")!.GetAttribute("hx-include"));

        var one = await RenderAsync(Model(MealKind.Recipe, Dinners, Friday, "r:3"));
        Assert.Equal([("r:1", false), ("r:2", false), ("r:3", true)], Picks(one, "checkbox"));
        Assert.Equal("Plan Tacos for Friday", one.QuerySelector("[data-plan-button]")!.TextContent.Trim());
    }

    [Fact]
    public async Task Several_freezer_meals_can_be_ticked_but_leftovers_and_takeaway_are_one_choice()
    {
        var batches = new[] { new AddChoice("f:a", "Korma", "4 portions left"), new AddChoice("f:b", "Lasagne", "2 portions left") };
        var freezer = await RenderAsync(Model(MealKind.Freezer, batches, Friday) with { Picks = ["f:b"] });
        Assert.Equal([("f:a", false), ("f:b", true)], Picks(freezer, "checkbox"));

        var places = await RenderAsync(Model(MealKind.Takeaway, [new AddChoice("t:p1", "Rosso's", "Ordered 6 times")], Friday));
        Assert.Equal("radiogroup", places.QuerySelector("#meal-choices")!.GetAttribute("role"));
        Assert.Empty(Picks(places, "checkbox"));
        Assert.Single(Picks(places, "radio"));
        Assert.DoesNotContain("Tick one or more", places.TextContent);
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

    private static readonly AddChoice[] Fritters = [new AddChoice("r:1", "Zucchini fritters", "Serves 6", Servings: 6)];

    private static AddMealModel WithHousehold(IReadOnlyList<MealEntry>? slot = null, IReadOnlyList<Absence>? absences = null,
        IReadOnlyList<string>? posted = null) =>
        Model(MealKind.Recipe, Fritters, Friday, "r:1").WithEaters(PeopleTextTests.Household(), absences ?? [], slot ?? [], posted);

    private static (string? Value, bool Checked, bool Disabled)[] Ticks(AngleSharp.Dom.IElement root) =>
        root.QuerySelectorAll(".eaters label.person-toggle input[type=checkbox][name=eaters]")
            .Select(i => (i.GetAttribute("value"), i.HasAttribute("checked"), i.HasAttribute("disabled"))).ToArray();

    [Fact]
    public async Task A_recipe_row_warns_about_the_ticked_eaters_allergies()
    {
        var warnings = new[]
        {
            WarningTextTests.Allergy("Ella", "peanuts", "peanut butter"),
            WarningTextTests.Dislike("Sam", "zucchini", "zucchini"),
        };
        foreach (var w in warnings) w.RecipeId = "1";
        var root = await RenderAsync(WithHousehold() with { Warnings = warnings });

        var row = root.QuerySelector("#meal-choices label.add-choice")!;
        Assert.Equal(["Peanuts · Ella"], row.QuerySelectorAll(".chip.chip--danger").Select(c => c.TextContent.Trim()));
        Assert.False(row.QuerySelector("input[name=pick]")!.HasAttribute("disabled"));

        // Ella unticked: no chip.
        var without = await RenderAsync(WithHousehold(posted: ["mum", "dad", "sam"]) with { Warnings = warnings });
        Assert.Null(without.QuerySelector("#meal-choices .chip--danger"));
    }

    [Fact]
    public async Task Who_is_eating_ticks_everyone_home_by_default()
    {
        var root = await RenderAsync(WithHousehold());

        var group = root.QuerySelector("form.add-form .field.eaters[role=group]")!;
        Assert.Equal("Who's eating", root.QuerySelector("#" + group.GetAttribute("aria-labelledby"))!.TextContent);
        Assert.Equal([("mum", true, false), ("dad", true, false), ("ella", true, false), ("sam", true, false)], Ticks(root));
        Assert.Equal(["Mum", "Dad", "Ella", "Sam"], group.QuerySelectorAll("label.person-toggle > span:not(.avatar)").Select(l => l.TextContent));
        Assert.Equal("mum,dad,ella,sam", root.QuerySelector("input[type=hidden][name=eatersDefault]")!.GetAttribute("value"));
        Assert.Equal("/plan/2026-12-19/_add", group.GetAttribute("hx-get"));
        Assert.Equal("closest form", group.GetAttribute("hx-include"));
        Assert.Equal("closest .panel-body", group.GetAttribute("hx-target"));

        var servings = root.QuerySelector("input#add-servings")!;
        Assert.Equal("4", servings.GetAttribute("placeholder"));
        Assert.Null(servings.GetAttribute("value"));
        Assert.Equal("Leave blank for 4: Mum, Dad, Ella and Sam: 3¼ portions, rounded up to 4.",
            root.QuerySelector("#add-servings")!.Closest(".field")!.QuerySelector(".field__hint")!.TextContent);
    }

    [Fact]
    public async Task A_second_meal_in_a_slot_ticks_only_the_rest()
    {
        var curry = new MealEntry { Id = "curry", Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Planned };
        curry.EaterIds.Add("mum");
        curry.EaterIds.Add("dad");
        var root = await RenderAsync(WithHousehold([curry]));

        Assert.Equal([("mum", false, false), ("dad", false, false), ("ella", true, false), ("sam", true, false)], Ticks(root));
        Assert.Equal("ella,sam", root.QuerySelector("input[name=eatersDefault]")!.GetAttribute("value"));
        Assert.Equal("2", root.QuerySelector("input#add-servings")!.GetAttribute("placeholder"));

        // A re-render keeps what was ticked.
        var posted = await RenderAsync(WithHousehold([curry], posted: ["sam"]));
        Assert.Equal([("mum", false, false), ("dad", false, false), ("ella", false, false), ("sam", true, false)], Ticks(posted));
        Assert.Equal("1", posted.QuerySelector("input#add-servings")!.GetAttribute("placeholder"));
    }

    [Fact]
    public async Task People_out_are_not_ticked()
    {
        var root = await RenderAsync(WithHousehold(absences: [HomeTextTests.Out("ella", "Ella", note: "At Nan's")]));

        Assert.Equal([("mum", true, false), ("dad", true, false), ("ella", false, true), ("sam", true, false)], Ticks(root));
        Assert.Contains("Out", root.QuerySelectorAll(".eaters label.person-toggle")[2].TextContent);
        Assert.Equal("mum,dad,sam", root.QuerySelector("input[name=eatersDefault]")!.GetAttribute("value"));
        Assert.Equal("3", root.QuerySelector("input#add-servings")!.GetAttribute("placeholder"));
    }

    [Fact]
    public async Task Without_people_there_is_no_who_is_eating()
    {
        var root = await RenderAsync(Model(MealKind.Recipe, Fritters, Friday, "r:1"));
        Assert.Null(root.QuerySelector(".eaters"));
        Assert.Equal("6", root.QuerySelector("input#add-servings")!.GetAttribute("placeholder"));
    }
}
