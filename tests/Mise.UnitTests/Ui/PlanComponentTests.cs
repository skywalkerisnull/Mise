using AngleSharp.Dom;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Plan;
using Mise.UnitTests.Web;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Ui;

public class PlanComponentTests
{
    private static PlanModel Model(Week? week = null, DateOnly? today = null, bool isParent = true, string? myName = "Mum",
        Week? previous = null, IReadOnlyList<FreezerBatch>? freezer = null) =>
        PlanView.Build(week ?? Week(), previous, today ?? Saturday, isParent, freezer ?? [], null) with { MyName = myName };

    private static Task<IElement> RenderAsync(PlanModel model) =>
        UiRenderer.RenderAsync<PlanBody>(new Dictionary<string, object?> { ["Model"] = model });

    private static Task<IElement> RenderDayAsync(DayPanelModel model, bool open = false) =>
        UiRenderer.RenderAsync<DayPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Open"] = open });

    [Fact]
    public async Task Tonight_card_for_takeaway_offers_the_menu()
    {
        var root = await RenderAsync(Model());

        var plan = root.QuerySelector("div#plan[data-closes-panel]")!;
        var tonight = plan.QuerySelector("section.tonight")!;
        Assert.Equal("Tonight · Saturday 19", tonight.QuerySelector(".tonight__label")!.TextContent);
        Assert.Equal("Rosso's Pizza", tonight.QuerySelector("h1")!.TextContent.Trim());
        Assert.Equal("Takeaway", tonight.QuerySelector(".chip.chip--kind.k-takeaway")!.TextContent.Trim());
        Assert.Contains("Two large, one garlic bread", tonight.TextContent);
        var menu = tonight.QuerySelector("a[href='https://rossos.example/menu']")!;
        Assert.Equal("Open menu", menu.TextContent.Trim());
        Assert.Contains("noopener", menu.GetAttribute("rel")!);
        Assert.Equal("_blank", menu.GetAttribute("target"));
        var change = tonight.QuerySelectorAll("a.btn").Single(a => a.TextContent.Trim() == "Change");
        Assert.Equal("/plan/2026-12-19/day/2026-12-19", change.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_day/2026-12-19", change.GetAttribute("hx-get"));

        var child = await RenderAsync(Model(isParent: false));
        Assert.DoesNotContain(child.QuerySelectorAll(".tonight a"), a => a.TextContent.Trim() == "Change");
        Assert.NotNull(child.QuerySelector(".tonight a[href='https://rossos.example/menu']"));
    }

    [Fact]
    public async Task Tonight_card_for_a_recipe_links_the_recipe()
    {
        var week = Week();
        week.Entries.Remove(week.Entries.Single(e => e.Id == "pizza"));
        var root = await RenderAsync(Model(week, today: new DateOnly(2026, 12, 22)));
        Assert.Equal("Spaghetti bolognese", root.QuerySelector(".tonight h1")!.TextContent.Trim());
        Assert.Equal("Recipe", root.QuerySelector(".tonight a[href='/recipes/r-bolognese']")!.TextContent.Trim());

        var roast = await RenderAsync(Model(week, today: new DateOnly(2026, 12, 20)) with { TonightHasRoastGuide = true });
        Assert.Equal("Start prepping", roast.QuerySelector(".tonight a[href='/recipes/r-roast/prep']")!.TextContent.Trim());
    }

    [Fact]
    public async Task Tonight_card_without_dinner_offers_to_add_one()
    {
        var week = Week();
        week.Entries.Remove(week.Entries.Single(e => e.Id == "pizza"));

        var root = await RenderAsync(Model(week));
        var tonight = root.QuerySelector("section.tonight")!;
        Assert.Equal("Nothing planned for tonight", tonight.QuerySelector("h1")!.TextContent.Trim());
        var add = tonight.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == "Add dinner");
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-19&slot=3", add.GetAttribute("href"));
        Assert.True(add.HasAttribute("data-panel"));
        Assert.Equal("#panel-host", add.GetAttribute("hx-target"));

        var child = await RenderAsync(Model(week, isParent: false));
        Assert.DoesNotContain(child.QuerySelectorAll(".tonight a"), a => a.TextContent.Trim() == "Add dinner");
    }

    [Fact]
    public async Task Tile_shows_kind_colour_icon_word_and_detail()
    {
        var root = await RenderAsync(Model());

        Assert.Equal("Rest of the week", root.QuerySelector("h2.t-h2")!.TextContent.Trim());
        var tiles = root.QuerySelectorAll(".week-tiles > .tile");
        Assert.Equal(["2026-12-20", "2026-12-21", "2026-12-22", "2026-12-23", "2026-12-24", "2026-12-25"], tiles.Select(t => t.GetAttribute("data-date")));

        var sunday = root.QuerySelector("a.tile.k-recipe[data-date='2026-12-20']")!;
        Assert.Equal("/plan/2026-12-19/day/2026-12-20", sunday.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_day/2026-12-20", sunday.GetAttribute("hx-get"));
        Assert.True(sunday.HasAttribute("data-panel"));
        Assert.Equal("Rolled rib eye roast", sunday.QuerySelector(".tile__title")!.TextContent);
        Assert.Equal("Recipe · serves 6 + 4 for Monday", sunday.QuerySelector(".tile__sub")!.TextContent);
        Assert.NotNull(sunday.QuerySelector(".dayblock.k-recipe"));
        Assert.NotNull(sunday.QuerySelector("svg.tile__icon"));

        Assert.Equal("Leftovers from Sunday", root.QuerySelector("a.tile.k-leftovers .tile__sub")!.TextContent);
        Assert.Equal("Freezer · frozen 3 October", root.QuerySelector("a.tile.k-freezer .tile__sub")!.TextContent);

        var friday = root.QuerySelector(".tile[data-date='2026-12-25']")!;
        Assert.Equal("Nothing yet", friday.QuerySelector(".tile__title")!.TextContent);
        Assert.Equal("Tap to add dinner", friday.QuerySelector(".tile__sub")!.TextContent);
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-25&slot=3", friday.GetAttribute("href"));
        Assert.NotNull(friday.QuerySelector(".dayblock--empty"));
        Assert.NotNull(friday.QuerySelector(".btn-icon--primary[aria-hidden=true]"));

        var child = await RenderAsync(Model(isParent: false));
        var childFriday = child.QuerySelector(".tile[data-date='2026-12-25']")!;
        Assert.Equal("div", childFriday.LocalName);
        Assert.Equal("Nothing planned", childFriday.QuerySelector(".tile__sub")!.TextContent);
    }

    [Fact]
    public async Task Breakfast_lunch_and_skipped_meals_are_small_lines_on_the_tile()
    {
        var week = Week();
        week.Entries.Add(Entry("eggs", "2026-12-20", "Scrambled eggs", MealKind.Recipe, slot: MealSlot.Breakfast));
        var skipped = Entry("skipped", "2026-12-20", "Fish fingers", MealKind.Recipe, MealEntryStatus.Skipped, MealSlot.Lunch);
        week.Entries.Add(skipped);

        var root = await RenderAsync(Model(week));
        var lines = root.QuerySelectorAll(".tile[data-date='2026-12-20'] .tile__body .t-small.muted").Select(e => e.TextContent).ToList();
        Assert.Equal(["Breakfast: Scrambled eggs", "Skipped: Fish fingers"], lines);
    }

    [Fact]
    public async Task Vote_tile_marks_my_vote_and_names_voters()
    {
        var root = await RenderAsync(Model());

        var vote = root.QuerySelector("div.tile.tile--vote[role=group][data-date='2026-12-24']")!;
        Assert.NotNull(vote.QuerySelector(".dayblock.dayblock--vote"));
        Assert.Equal("Vote for dinner", vote.QuerySelector(".tile__title")!.TextContent);
        Assert.Equal("3 votes so far", vote.QuerySelector(".tile__sub")!.TextContent);
        var pick = vote.QuerySelector("a[aria-label=\"Pick Thursday's dinner\"]")!;
        Assert.Equal("/plan/2026-12-19/day/2026-12-24", pick.GetAttribute("href"));

        var forms = vote.QuerySelectorAll(".vote-options form[method=post]");
        Assert.Equal(["/plan/entries/tacos/vote", "/plan/entries/fritters/vote"], forms.Select(f => f.GetAttribute("action")));
        Assert.All(forms, f => Assert.Equal("#plan", f.GetAttribute("hx-target")));
        var mine = vote.QuerySelector("button.vote-btn.vote-btn--mine[aria-pressed=true]")!;
        Assert.Contains("Zucchini fritters", mine.TextContent);
        Assert.Equal("Mum (your vote)", mine.QuerySelector("small")!.TextContent);
        var other = vote.QuerySelector("button.vote-btn[aria-pressed=false]")!;
        Assert.Equal("Ella, Sam", other.QuerySelector("small")!.TextContent);
        Assert.Null(vote.QuerySelector(".vote-hint"));

        var child = await RenderAsync(Model(isParent: false));
        var childVote = child.QuerySelector(".tile--vote")!;
        Assert.Equal("Your vote: Zucchini fritters", childVote.QuerySelector(".tile__title")!.TextContent);
        Assert.Null(childVote.QuerySelector("a[aria-label^=Pick]"));
        Assert.Equal("Tap the other one to change your vote, or tap yours again to take it back.", childVote.QuerySelector(".vote-hint")!.TextContent);
    }

    [Fact]
    public async Task Several_planned_dinners_stack_on_one_tile()
    {
        var week = Week();
        week.Entries.Add(Entry("pasta", "2026-12-22", "Kids' pasta", MealKind.Recipe));

        var root = await RenderAsync(Model(week));
        var tuesday = root.QuerySelector("a.tile[data-date='2026-12-22']")!;
        Assert.Equal(["Spaghetti bolognese", "Kids' pasta"], tuesday.QuerySelectorAll(".tile__title").Select(t => t.TextContent));
        Assert.Single(tuesday.QuerySelectorAll(".tile__sub"));

        week.Entries.Add(Entry("curry", "2026-12-19", "Curry", MealKind.Recipe));
        var tonight = (await RenderAsync(Model(week))).QuerySelector(".tonight")!;
        Assert.Equal("Rosso's Pizza", tonight.QuerySelector("h1")!.TextContent.Trim());
        Assert.Equal("Curry", tonight.QuerySelector("p.t-h3")!.TextContent.Trim());
    }

    [Fact]
    public async Task Plan_has_exactly_one_h1()
    {
        Assert.Single((await RenderAsync(Model())).QuerySelectorAll("h1"));

        var other = await RenderAsync(Model(new Week { WeekStart = "2026-12-26" }));
        var h1 = Assert.Single(other.QuerySelectorAll("h1"));
        Assert.Equal("26 December – 1 January", h1.TextContent.Trim());
        Assert.Equal("Next week", other.QuerySelector(".week-head .t-small.muted")!.TextContent);
        Assert.Equal("/plan/2026-12-19", other.QuerySelectorAll(".week-head a").Single(a => a.TextContent.Trim() == "This week").GetAttribute("href"));
        Assert.Equal("/plan/2027-01-02", other.QuerySelector(".week-head a[aria-label='Next week']")!.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19", other.QuerySelector(".week-head a[aria-label='Previous week']")!.GetAttribute("href"));
    }

    [Fact]
    public async Task An_empty_week_starts_with_saturday_and_mentions_what_to_use_soon()
    {
        var korma = new FreezerBatch { Id = "k", Name = "Chicken korma", Portions = 3, FrozenOn = "2026-08-10", Stale = true };
        var root = await RenderAsync(Model(new Week { WeekStart = "2026-12-26" }, freezer: [korma]));

        var empty = root.QuerySelector("section.empty.card")!;
        Assert.Equal("Nothing planned yet", empty.QuerySelector("h2")!.TextContent.Trim());
        Assert.Contains("Start with Saturday.", empty.TextContent);
        Assert.Equal("/plan/2026-12-26/add?date=2026-12-26&slot=3", empty.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == "Plan Saturday").GetAttribute("href"));
        Assert.Null(root.QuerySelector(".week-tiles"));
        Assert.Equal("Use soon: Chicken korma in the freezer is 4 months old (3 portions).", root.QuerySelector(".alert.alert--warn")!.TextContent.Trim());

        var child = await RenderAsync(Model(new Week { WeekStart = "2026-12-26" }, isParent: false));
        Assert.DoesNotContain(child.QuerySelectorAll("a"), a => a.TextContent.Trim() == "Plan Saturday");
    }

    [Fact]
    public async Task The_morning_prompt_asks_about_last_night()
    {
        var root = await RenderAsync(Model(today: new DateOnly(2026, 12, 21)));

        var ask = root.QuerySelector("section.card.card--plain.morning")!;
        Assert.NotNull(ask.QuerySelector(".mag.mag--lg.k-recipe"));
        Assert.Equal("Last night · Sunday 20", ask.QuerySelector(".tonight__label")!.TextContent);
        Assert.Equal("Did you have Rolled rib eye roast?", ask.QuerySelector("h2")!.TextContent);
        Assert.Equal("Monday's Leftovers: Rolled rib eye roast are made from it.", ask.QuerySelector("p.t-small.muted")!.TextContent);
        var form = ask.QuerySelector("form[method=post][action='/plan/entries/roast/had']")!;
        Assert.Equal("#plan", form.GetAttribute("hx-target"));
        Assert.Equal("2026-12-21", form.QuerySelector("input[name=date]")!.GetAttribute("value"));
        Assert.Equal("Yes, we did", form.QuerySelector("button")!.TextContent.Trim());
        var didnt = form.QuerySelectorAll("a.btn.btn--secondary").Single(a => a.TextContent.Trim() == "Didn't happen");
        Assert.Equal("/plan/entries/roast/didnt-happen?week=2026-12-19", didnt.GetAttribute("href"));
        Assert.Equal("/plan/entries/_didnt-happen?id=roast&week=2026-12-19", didnt.GetAttribute("hx-get"));
        Assert.Equal("#panel-host", didnt.GetAttribute("hx-target"));
        Assert.Equal("Monday 21", root.QuerySelector(".tonight .tonight__label")!.TextContent.Split(" · ")[1]);
    }

    [Fact]
    public async Task Day_panel_lists_each_meal_with_its_actions()
    {
        var plan = Model(today: new DateOnly(2026, 12, 20));
        var model = DayPanelModel.From(plan, new DateOnly(2026, 12, 20), new Dictionary<string, string> { ["roast"] = "Beef, rolled rib eye" });
        var root = await RenderDayAsync(model, open: true);

        var dialog = root.QuerySelector("dialog#day-panel.panel-dialog[open]")!;
        Assert.Equal("Sunday 20", dialog.QuerySelector("h2#day-panel-title")!.TextContent);
        Assert.Equal("December · 1 meal planned", dialog.QuerySelector(".overlay__title .t-small")!.TextContent);
        Assert.Equal(["Breakfast", "Lunch", "Dinner"], dialog.QuerySelectorAll("section.list h2.section-title").Select(h => h.TextContent));

        var roast = dialog.QuerySelector(".card.card--plain.entry.planned")!;
        Assert.NotNull(roast.QuerySelector(".mag.mag--lg.k-recipe"));
        Assert.Equal("/recipes/r-roast", roast.QuerySelector("h3.t-h3 a")!.GetAttribute("href"));
        Assert.Equal("Recipe", roast.QuerySelector(".chip.k-recipe")!.TextContent.Trim());
        Assert.Contains("Recipe · serves 6 + 4 for Monday", roast.QuerySelector(".meta")!.TextContent);
        Assert.Contains("Roast guide: Beef, rolled rib eye", roast.QuerySelector(".meta")!.TextContent);
        Assert.Equal("Start prepping", roast.QuerySelector("a[href='/recipes/r-roast/prep']")!.TextContent.Trim());
        var cook = roast.QuerySelector("form[action='/plan/entries/roast/cook']")!;
        Assert.Equal("Cooked", cook.QuerySelector("button")!.TextContent.Trim());
        Assert.Equal("2026-12-20", cook.QuerySelector("input[name=date]")!.GetAttribute("value"));
        Assert.Equal("#plan", cook.GetAttribute("hx-target"));
        Assert.Equal("Remove", roast.QuerySelector("form[action='/plan/entries/roast/delete'] button")!.TextContent.Trim());
        Assert.Equal("Move", roast.QuerySelector("a[href='/plan/entries/roast/move-to?week=2026-12-19']")!.TextContent.Trim());
        Assert.Equal("Didn't happen", roast.QuerySelector("a[href='/plan/entries/roast/didnt-happen?week=2026-12-19']")!.TextContent.Trim());

        Assert.Equal("Monday's leftovers come from this meal: Leftovers: Rolled rib eye roast for 4.", dialog.QuerySelector(".alert.alert--info")!.TextContent.Trim());
        var addLunch = dialog.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == "Add lunch");
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-20&slot=2", addLunch.GetAttribute("href"));

        var child = await RenderDayAsync(DayPanelModel.From(Model(isParent: false), new DateOnly(2026, 12, 20), new Dictionary<string, string>()));
        Assert.Empty(child.QuerySelectorAll("form[method=post]"));
        Assert.Empty(child.QuerySelectorAll("a[href*='/move-to'], a[href*='/didnt-happen']"));
        Assert.DoesNotContain(child.QuerySelectorAll("a"), a => a.TextContent.Trim().StartsWith("Add", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Day_panel_shows_options_and_skipped_meals()
    {
        var week = Week();
        var skipped = Entry("skipped", "2026-12-24", "Fish fingers", MealKind.Recipe, MealEntryStatus.Skipped, MealSlot.Lunch);
        skipped.Reason = "Didn't happen";
        week.Entries.Add(skipped);
        var cooked = week.Entries.Single(e => e.Id == "bolognese");
        cooked.Cooked = true;

        var thursday = await RenderDayAsync(DayPanelModel.From(Model(week), new DateOnly(2026, 12, 24), new Dictionary<string, string>()));
        var options = thursday.QuerySelectorAll(".row.entry.candidate");
        Assert.Equal(2, options.Length);
        Assert.NotNull(options[1].QuerySelector("form[action='/plan/entries/fritters/vote'] button[aria-pressed=true]"));
        Assert.Equal("Pick", options[0].QuerySelector("form[action='/plan/entries/tacos/choose'] button")!.TextContent.Trim());
        Assert.NotNull(options[0].QuerySelector("form[action='/plan/entries/tacos/delete']"));
        Assert.Equal("Skipped: Fish fingers · Didn't happen", thursday.QuerySelector("p.t-small.muted.skipped")!.TextContent);

        var tuesday = await RenderDayAsync(DayPanelModel.From(Model(week), new DateOnly(2026, 12, 22), new Dictionary<string, string>()));
        Assert.Equal("Had it", tuesday.QuerySelector(".entry.planned .chip.chip--success")!.TextContent.Trim());
        Assert.Null(tuesday.QuerySelector("form[action$='/cook']"));
    }
}
