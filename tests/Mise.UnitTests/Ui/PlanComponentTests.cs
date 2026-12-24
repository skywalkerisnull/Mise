using AngleSharp.Dom;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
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
    public async Task A_slot_with_a_meal_offers_add_another_everywhere_for_parents()
    {
        var root = await RenderAsync(Model());

        // Tonight (Saturday, Rosso's): beside Change.
        var tonight = root.QuerySelector(".tonight .tonight__actions")!.QuerySelectorAll("a.btn").Single(a => a.TextContent.Trim() == "Add another");
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-19&slot=3", tonight.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_add?date=2026-12-19&slot=3", tonight.GetAttribute("hx-get"));
        Assert.Equal("#panel-host", tonight.GetAttribute("hx-target"));
        Assert.True(tonight.HasAttribute("data-panel"));

        // The phone week list: under Tuesday's tile (the tile itself opens the day sheet), not under an empty day's.
        var tuesday = root.QuerySelector(".week-tiles .tile[data-date='2026-12-22']")!;
        var more = tuesday.NextElementSibling!;
        Assert.True(more.ClassList.Contains("tile-add"), more.ClassName);
        Assert.Equal("Add another dinner", more.TextContent.Trim());
        Assert.Equal("Add another dinner on Tuesday", more.GetAttribute("aria-label"));
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-22&slot=3", more.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_add?date=2026-12-22&slot=3", more.GetAttribute("hx-get"));
        Assert.Equal(root.QuerySelectorAll(".week-tiles .tile:not(.tile--vote)").Count(t => t.QuerySelector(".dayblock--empty") is null),
            root.QuerySelectorAll(".week-tiles a.tile-add").Length);

        // The desktop board: an occupied cell's "+" says what it does.
        var cell = root.QuerySelector(".board__cell[data-date='2026-12-22'][data-slot='3']")!;
        var plus = cell.QuerySelector("a.board__more")!;
        Assert.Equal("Add another dinner on Tuesday", plus.GetAttribute("aria-label"));
        Assert.Equal("Add another dinner on Tuesday", plus.GetAttribute("title"));
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-22&slot=3", plus.GetAttribute("href"));

        // The day sheet: "Add another dinner" once there is one, "Add lunch" while there's none.
        var day = await RenderDayAsync(DayPanelModel.From(Model(), new DateOnly(2026, 12, 22), new Dictionary<string, string>()));
        var adds = day.QuerySelectorAll("a.day-panel__add").Select(a => (a.TextContent.Trim(), a.GetAttribute("href"))).ToArray();
        Assert.Contains(("Add another dinner", "/plan/2026-12-19/add?date=2026-12-22&slot=3"), adds);
        Assert.Contains(("Add lunch", "/plan/2026-12-19/add?date=2026-12-22&slot=2"), adds);

        var child = await RenderAsync(Model(isParent: false));
        Assert.Empty(child.QuerySelectorAll("a.tile-add, a.board__more"));
        Assert.DoesNotContain(child.QuerySelectorAll(".tonight a"), a => a.TextContent.Trim() == "Add another");
    }

    [Fact]
    public async Task Tonight_card_for_a_recipe_links_the_recipe()
    {
        var week = Week();
        week.Entries.Remove(week.Entries.Single(e => e.Id == "pizza"));
        var root = await RenderAsync(Model(week, today: new DateOnly(2026, 12, 22)));
        Assert.Equal("Spaghetti bolognese", root.QuerySelector(".tonight h1")!.TextContent.Trim());
        // Every recipe dinner, roast or not, starts cooking from the plan; the recipe is the secondary action.
        var start = root.QuerySelector(".tonight a.btn.btn--primary[href^='/recipes/r-bolognese/prep?entry=']")!;
        Assert.Equal("Start cooking", start.TextContent.Trim());
        Assert.StartsWith("/recipes/r-bolognese/_prep?entry=", start.GetAttribute("hx-get"));
        Assert.Equal("#panel-host", start.GetAttribute("hx-target"));
        Assert.True(start.HasAttribute("data-panel"));
        Assert.Equal("Recipe", root.QuerySelector(".tonight a.btn.btn--secondary[href='/recipes/r-bolognese']")!.TextContent.Trim());
        // "Recipe" once on the chip, not again in the line beside it.
        Assert.Equal("Recipe", root.QuerySelector(".tonight .tonight__kind .chip")!.TextContent.Trim());
        Assert.DoesNotContain("Recipe", root.QuerySelector(".tonight .tonight__kind .t-small")!.TextContent);
        Assert.StartsWith("Serves ", root.QuerySelector(".tonight .tonight__kind .t-small")!.TextContent);

        var roast = await RenderAsync(Model(week, today: new DateOnly(2026, 12, 20)));
        Assert.Equal("Start cooking", roast.QuerySelector(".tonight a[href^='/recipes/r-roast/prep?entry=']")!.TextContent.Trim());

        // The board's card for tonight's dinner offers it too; other days link the recipe.
        var tonightCard = root.QuerySelector(".board__cell--tonight .board__card")!;
        Assert.Equal("Start cooking", tonightCard.QuerySelector("a[href^='/recipes/r-bolognese/prep?entry=']")!.TextContent.Trim());
        Assert.StartsWith("/recipes/r-bolognese/_prep?entry=", tonightCard.QuerySelector("a[href^='/recipes/r-bolognese/prep?entry=']")!.GetAttribute("hx-get"));
        Assert.Null(root.QuerySelector(".board a[href^='/recipes/r-roast/prep?entry=']"));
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

        Assert.Equal("19 – 25 December", root.QuerySelector("h2.t-h2")!.TextContent.Trim());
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
        // One in each layout: the phone part and the desktop board are toggled by CSS.
        var root = await RenderAsync(Model());
        Assert.Single(root.QuerySelectorAll(".only-phone h1"));
        Assert.Single(root.QuerySelectorAll(".only-desktop h1"));
        Assert.Equal(2, root.QuerySelectorAll("h1").Length);

        var other = await RenderAsync(Model(new Week { WeekStart = "2026-12-26" }));
        var h1 = Assert.Single(other.QuerySelectorAll(".only-phone h1"));
        Assert.Equal("26 December – 1 January", h1.TextContent.Trim());
        // The week nav's trigger says which week it is, beside the range in the h1.
        Assert.Equal("Next week", other.QuerySelector(".week-head .week-nav__jump summary")!.TextContent.Trim());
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
    public async Task Day_panel_starts_cooking_any_recipe_without_a_roast_guide()
    {
        var plan = Model(today: new DateOnly(2026, 12, 22));
        var root = await RenderDayAsync(DayPanelModel.From(plan, new DateOnly(2026, 12, 22), new Dictionary<string, string>()), open: true);

        var entry = root.QuerySelector(".card.card--plain.entry.planned")!;
        Assert.DoesNotContain("Roast guide", entry.QuerySelector(".meta")!.TextContent);
        var start = entry.QuerySelector("a.btn[href^='/recipes/r-bolognese/prep?entry=']")!;
        Assert.Equal("Start cooking", start.TextContent.Trim());
        Assert.StartsWith("/recipes/r-bolognese/_prep?entry=", start.GetAttribute("hx-get"));
    }

    [Fact]
    public async Task Day_panel_shows_a_recipe_meals_picks_as_ticks_posting_to_its_picks_form()
    {
        var plan = Model(today: new DateOnly(2026, 12, 20));
        Ingredient[] lines =
        [
            new() { Name = "beef" },
            new() { Name = "pumpkin", PickGroup = "Vegetables", PickedByDefault = true },
            new() { Name = "carrot", PickGroup = "Vegetables" },
        ];
        var model = DayPanelModel.From(plan, new DateOnly(2026, 12, 20), new Dictionary<string, string>())
            with { PickLines = new Dictionary<string, IReadOnlyList<Ingredient>> { ["roast"] = lines } };
        var root = await RenderDayAsync(model, open: true);

        var picks = root.QuerySelector(".entry.planned details.meal-picks[data-picks=roast]")!;
        Assert.Equal("Vegetables: Pumpkin", picks.QuerySelector("summary")!.TextContent.Trim());
        var form = picks.QuerySelector("form[action='/plan/entries/roast/picks']")!;
        Assert.Equal("#plan", form.GetAttribute("hx-target"));
        Assert.Equal("2026-12-20", form.QuerySelector("input[name=date]")!.GetAttribute("value"));
        var ticks = form.QuerySelectorAll("input[type=checkbox][name=pick]").Select(i => (i.GetAttribute("value"), i.HasAttribute("checked"))).ToList();
        Assert.Equal([("pumpkin", true), ("carrot", false)], ticks);
        Assert.Equal("Vegetables", form.QuerySelector("legend")!.TextContent.Trim());
        // Only a meal whose recipe has groups shows them, and a meal on its defaults offers no reset.
        Assert.Single(root.QuerySelectorAll("details.meal-picks"));
        Assert.Null(form.QuerySelector("button[name=reset]"));
    }

    [Fact]
    public async Task Day_panel_offers_serve_at_on_a_recipe_meal_and_says_the_time()
    {
        var plan = Model(today: new DateOnly(2026, 12, 20));
        var root = await RenderDayAsync(DayPanelModel.From(plan, new DateOnly(2026, 12, 20), new Dictionary<string, string>()), open: true);
        var form = root.QuerySelector("form[action='/plan/entries/roast/serve-time']")!;
        Assert.Equal("#plan", form.GetAttribute("hx-target"));
        Assert.Equal("2026-12-20", form.QuerySelector("input[name=date]")!.GetAttribute("value"));
        Assert.Equal("time", form.QuerySelector("input[name=serve]")!.GetAttribute("type"));
        Assert.Null(form.QuerySelector("button[name=clear]"));

        plan.Find("roast")!.ServeTime = "18:00";
        root = await RenderDayAsync(DayPanelModel.From(plan, new DateOnly(2026, 12, 20), new Dictionary<string, string>()), open: true);
        var entry = root.QuerySelector("form[action='/plan/entries/roast/serve-time']")!.Closest(".entry.planned")!;
        Assert.Contains("Serve 6:00 pm", entry.QuerySelector(".meta")!.TextContent);
        Assert.Equal("18:00", entry.QuerySelector("input[name=serve]")!.GetAttribute("value"));
        Assert.NotNull(entry.QuerySelector("form[action='/plan/entries/roast/serve-time'] button[name=clear][value='1']"));
    }

    [Fact]
    public async Task Day_panel_lists_each_meal_with_its_actions()
    {
        var plan = Model(today: new DateOnly(2026, 12, 20));
        var model = DayPanelModel.From(plan, new DateOnly(2026, 12, 20), new Dictionary<string, string> { ["roast"] = "Beef, rolled rib eye" });
        var root = await RenderDayAsync(model, open: true);

        var dialog = root.QuerySelector("dialog#day-panel.panel-dialog[open]")!;
        // "Sunday" over "20 December · 1 meal planned": the date stays together on a phone.
        Assert.Equal("Sunday", dialog.QuerySelector("h2#day-panel-title")!.TextContent);
        Assert.Equal("20 December · 1 meal planned", dialog.QuerySelector(".overlay__title .t-small")!.TextContent);
        Assert.Equal(["Breakfast", "Lunch", "Dinner"], dialog.QuerySelectorAll("section.list h2.section-title").Select(h => h.TextContent));

        var roast = dialog.QuerySelector(".card.card--plain.entry.planned")!;
        Assert.NotNull(roast.QuerySelector(".mag.mag--lg.k-recipe"));
        Assert.Equal("/recipes/r-roast", roast.QuerySelector("h3.t-h3 a")!.GetAttribute("href"));
        Assert.Equal("Recipe", roast.QuerySelector(".chip.k-recipe")!.TextContent.Trim());
        // The chip says "Recipe": the line under it doesn't say it again.
        Assert.Equal("Serves 6 + 4 for Monday", roast.QuerySelector(".meta > span")!.TextContent);
        Assert.Contains("Roast guide: Beef, rolled rib eye", roast.QuerySelector(".meta")!.TextContent);
        var cookIt = roast.QuerySelector("a[href^='/recipes/r-roast/prep?entry=']")!;
        Assert.Equal("Start cooking", cookIt.TextContent.Trim());
        Assert.StartsWith("/recipes/r-roast/_prep?entry=", cookIt.GetAttribute("hx-get"));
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
        // A child may only say when it's served (anyone in the household may).
        Assert.All(child.QuerySelectorAll("form[method=post]"), f => Assert.EndsWith("/serve-time", f.GetAttribute("action")));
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

    [Fact]
    public async Task Past_days_are_shown_without_anything_to_add()
    {
        var root = await RenderAsync(Model(today: new DateOnly(2026, 12, 24)) with { Range = PlanRange.Week });

        var past = root.QuerySelectorAll(".week-tiles--past > *");
        Assert.Equal(["2026-12-22", "2026-12-23"], past.Select(t => t.GetAttribute("data-date")));
        Assert.All(past, t => Assert.Contains("tile--past", t.ClassList));
        Assert.Equal(["22", "23", "24", "25"], root.QuerySelectorAll(".board .board__day b").Select(b => b.TextContent));
        Assert.Contains("board--4", root.QuerySelector(".board")!.ClassList);

        var range = root.QuerySelector(".only-phone form[action='/plan/range']")!;
        Assert.Equal(["This week", "Rolling week", "Two weeks"], range.QuerySelectorAll("button[name=range]").Select(b => b.TextContent));
        Assert.Equal("week", range.QuerySelector("button[aria-checked=true]")!.GetAttribute("value"));
        Assert.Equal("/plan/2026-12-19?earlier=1", root.QuerySelector(".only-phone .plan-range__earlier")!.GetAttribute("href"));
    }

    [Fact]
    public async Task Board_has_a_cell_per_day_and_slot_with_drop_labels()
    {
        var root = await RenderAsync(Model());

        var board = root.QuerySelector(".only-desktop div.board[role=grid]")!;
        Assert.Equal("Meals for 19 – 25 December", board.GetAttribute("aria-label"));
        Assert.Equal("19 – 25 December", root.QuerySelector(".only-desktop .toolbar h1.t-h1")!.TextContent.Trim());
        // On this week the week nav's trigger says so (no separate "This week" link).
        Assert.Equal("This week", root.QuerySelector(".only-desktop .toolbar .week-nav__jump summary")!.TextContent.Trim());
        Assert.DoesNotContain(root.QuerySelectorAll(".only-desktop .toolbar a"), a => a.TextContent.Trim() == "This week");
        Assert.Equal("/shopping/2026-12-19", root.QuerySelectorAll(".only-desktop .toolbar a").Single(a => a.TextContent.Contains("Shopping list")).GetAttribute("href"));

        var days = board.QuerySelectorAll(".board__day");
        Assert.Equal(7, days.Length);
        var today = Assert.Single(board.QuerySelectorAll(".board__day--today"));
        Assert.Equal("Sat, today", today.QuerySelector("span")!.TextContent);
        Assert.Equal("19", today.QuerySelector("b")!.TextContent);
        Assert.Equal("Sun", days[1].QuerySelector("span")!.TextContent);
        Assert.Equal(["Breakfast", "Lunch", "Dinner"], board.QuerySelectorAll(".board__rowlabel").Select(l => l.TextContent));

        var cells = board.QuerySelectorAll(".board__cell[data-date][data-slot]");
        Assert.Equal(21, cells.Length);
        Assert.Equal(21, cells.Select(c => (c.GetAttribute("data-date"), c.GetAttribute("data-slot"))).Distinct().Count());
        var friday = board.QuerySelector(".board__cell[data-date='2026-12-25'][data-slot='3']")!;
        Assert.Equal("Drop to plan Friday dinner", friday.GetAttribute("data-drop-label"));
        Assert.Contains("board__cell--empty", friday.ClassList);
        var add = friday.QuerySelector("a.btn.btn--sm.btn--ghost[data-panel]")!;
        Assert.Equal("Add dinner", add.TextContent.Trim());
        Assert.Equal("/plan/2026-12-19/add?date=2026-12-25&slot=3", add.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_add?date=2026-12-25&slot=3", add.GetAttribute("hx-get"));

        var thursday = board.QuerySelector(".board__cell[data-date='2026-12-24'][data-slot='3']")!;
        Assert.Equal("Drop to plan Thursday dinner. The vote closes.", thursday.GetAttribute("data-drop-label"));
        Assert.Equal(["/plan/entries/tacos/vote", "/plan/entries/fritters/vote"],
            thursday.QuerySelectorAll("form[method=post]").Select(f => f.GetAttribute("action")));
        Assert.NotNull(thursday.QuerySelector("button.vote-btn.vote-btn--mine[aria-pressed=true]"));

        var tonight = board.QuerySelector(".board__cell--tonight")!;
        Assert.Equal(("2026-12-19", "3"), (tonight.GetAttribute("data-date"), tonight.GetAttribute("data-slot")));
        var pizza = tonight.QuerySelector(".board__card")!;
        Assert.Equal("Rosso's Pizza", pizza.QuerySelector(".board__title")!.TextContent);
        Assert.Equal("Takeaway · Two large, one garlic bread", pizza.QuerySelector(".board__sub")!.TextContent);
        Assert.NotNull(pizza.QuerySelector(".mag.mag--sm.k-takeaway"));
        Assert.Equal("Open menu", pizza.QuerySelector("a[href='https://rossos.example/menu']")!.TextContent.Trim());

        var sunday = board.QuerySelector(".board__cell[data-date='2026-12-20'][data-slot='3'] .board__card")!;
        Assert.Equal("Recipe · serves 6 + 4 for Monday", sunday.QuerySelector(".board__sub")!.TextContent);
        Assert.Equal("Recipe", sunday.QuerySelector("a[href='/recipes/r-roast']")!.TextContent.Trim());

        // The drop form board.js fills in.
        var drop = root.QuerySelector("form#board-drop")!;
        Assert.NotNull(drop.QuerySelector("input[name=__RequestVerificationToken]"));
        foreach (var name in new[] { "date", "slot", "week", "kind", "pick", "mode", "note" })
        {
            Assert.NotNull(drop.QuerySelector($"input[name={name}]"));
        }

        Assert.Equal("2026-12-19", drop.QuerySelector("input[name=week]")!.GetAttribute("value"));
        Assert.NotNull(root.QuerySelector(".only-desktop [aria-live=polite]#board-live"));
    }

    [Fact]
    public async Task Board_cards_have_menus_for_parents_only()
    {
        var week = Week();
        week.Entries.Single(e => e.Id == "soup").Cooked = true;
        var root = await RenderAsync(Model(week));

        var roast = root.QuerySelector(".board__card[data-entry-id=roast]")!;
        Assert.Equal("true", roast.GetAttribute("draggable"));
        var menu = roast.QuerySelector("details.menu-wrap")!;
        Assert.Equal("Actions for Rolled rib eye roast", menu.QuerySelector("summary .sr-only")!.TextContent);
        var items = menu.QuerySelectorAll(".menu__item");
        Assert.Equal(["Move to…", "Add a dish", "Didn't happen", "Remove"], items.Select(i => i.TextContent.Trim()));
        Assert.Equal("/plan/entries/roast/move-to?week=2026-12-19", items[0].GetAttribute("href"));
        Assert.Equal("/plan/entries/_move-to?id=roast&week=2026-12-19", items[0].GetAttribute("hx-get"));
        Assert.True(items[0].HasAttribute("data-panel"));
        Assert.Equal("/plan/entries/roast/didnt-happen?week=2026-12-19", items[2].GetAttribute("href"));
        Assert.True(items[2].HasAttribute("data-panel"));
        Assert.Equal("/plan/entries/roast/delete", items[3].Closest("form")!.GetAttribute("action"));

        // Had it: a chip, and nothing left to say didn't happen.
        var soup = root.QuerySelector(".board__card[data-entry-id=soup]")!;
        Assert.Equal("Had it", soup.QuerySelector(".chip.chip--success")!.TextContent.Trim());
        Assert.DoesNotContain(soup.QuerySelectorAll(".menu__item"), i => i.TextContent.Trim() == "Didn't happen");

        // The shelf is for parents.
        var shelf = Shelf.Build(null, Saturday, [], [], [], [], [], []);
        Assert.NotNull((await RenderAsync(Model(week) with { Shelf = shelf })).QuerySelector(".only-desktop aside.d-aside"));
        Assert.Null((await RenderAsync(Model(isParent: false) with { Shelf = shelf })).QuerySelector("aside.d-aside"));

        var child = await RenderAsync(Model(isParent: false));
        var cards = child.QuerySelectorAll(".board__card");
        Assert.NotEmpty(cards);
        Assert.All(cards, c => Assert.Null(c.GetAttribute("draggable")));
        Assert.All(cards, c => Assert.Null(c.GetAttribute("data-entry-id")));
        Assert.Empty(child.QuerySelectorAll(".board details.menu-wrap"));
        Assert.DoesNotContain(child.QuerySelectorAll(".board a[data-panel]"), a => a.TextContent.Trim().StartsWith("Add", StringComparison.Ordinal));
        Assert.Null(child.QuerySelector("aside.d-aside"));
        Assert.Null(child.QuerySelector("form#board-drop"));
        Assert.NotEmpty(child.QuerySelectorAll(".board button.vote-btn"));
    }

    [Fact]
    public async Task Shelf_lists_its_sections_with_drag_and_plus_links()
    {
        var korma = new FreezerBatch { Id = "korma", Name = "Chicken korma", Portions = 3, FrozenOn = "2026-08-15", Stale = true };
        var shelf = Shelf.Build(null, Saturday, [korma], [], [], [], [new TakeawayPlace { Id = "rossos", Name = "Rosso's Pizza", OrderCount = 2, Note = "Two large" }], []);
        var root = await RenderAsync(Model() with { Shelf = shelf });

        var aside = root.QuerySelector("aside.d-aside")!;
        Assert.Equal("Add to the week", aside.QuerySelector("h2")!.TextContent.Trim());
        var search = aside.QuerySelector("form[method=get][action='/plan/2026-12-19']")!;
        var q = search.QuerySelector("input[name=q]")!;
        Assert.Equal("/plan/2026-12-19/_shelf", q.GetAttribute("hx-get"));
        Assert.Equal("#shelf-results", q.GetAttribute("hx-target"));
        Assert.Contains("Drag onto a day, or press + to choose the day.", aside.TextContent);
        Assert.Equal(["Use soon", "Our takeaway places"], aside.QuerySelectorAll("#shelf-results h3.section-title").Select(h => h.TextContent));

        var place = aside.QuerySelector(".row[draggable=true][data-pick='t:rossos']")!;
        Assert.Equal("takeaway", place.GetAttribute("data-kind"));
        Assert.Equal("Two large", place.GetAttribute("data-note"));
        Assert.Equal("Rosso's Pizza", place.QuerySelector(".row__title")!.TextContent);
        Assert.Equal("Ordered twice", place.QuerySelector(".row__sub")!.TextContent);
        var plus = place.QuerySelector("a.btn-icon[aria-label=\"Add Rosso's Pizza to a day\"]")!;
        Assert.Equal("/plan/2026-12-19/add?kind=takeaway&pick=t%3Arossos", plus.GetAttribute("href"));
        Assert.True(plus.HasAttribute("data-panel"));
        Assert.Equal("/plan/2026-12-19/_add?kind=takeaway&pick=t%3Arossos", plus.GetAttribute("hx-get"));

        Assert.Equal("/recipes", aside.QuerySelectorAll("a.btn").Single(a => a.TextContent.Trim() == "Browse all recipes").GetAttribute("href"));
    }

    private static PlanModel WhosHomeModel(bool isParent = true, string? me = "mum")
    {
        var people = PeopleTextTests.Household();
        foreach (var p in people) p.IsMe = p.Id == me;
        return Model(isParent: isParent) with { People = people, Absences = [HomeTextTests.Out("ella", "Ella", note: "At Nan's")] };
    }

    [Fact]
    public async Task Day_panel_shows_who_is_home_for_dinner()
    {
        var friday = new DateOnly(2026, 12, 25);
        var root = await RenderDayAsync(DayPanelModel.From(WhosHomeModel(), friday, new Dictionary<string, string>()));

        Assert.Equal("25 December · nothing planned yet", root.QuerySelector(".overlay__title .t-small")!.TextContent);
        var home = root.QuerySelector("section.whos-home[role=group]")!;
        Assert.Equal("Who's home for dinner", home.QuerySelector("h2")!.TextContent);
        Assert.Equal("3 of 4", home.QuerySelector(".whos-home__count")!.TextContent);
        var forms = home.QuerySelectorAll("form[action='/plan/absences/toggle']");
        Assert.Equal(4, forms.Length);
        Assert.Equal("ella", forms[2].QuerySelector("input[name=person]")!.GetAttribute("value"));
        Assert.Equal("2026-12-25", forms[2].QuerySelector("input[name=date]")!.GetAttribute("value"));
        Assert.Equal("3", forms[2].QuerySelector("input[name=slot]")!.GetAttribute("value"));
        Assert.Equal("2026-12-19", forms[2].QuerySelector("input[name=week]")!.GetAttribute("value"));
        Assert.Equal("#panel-host", forms[2].GetAttribute("hx-target"));
        var ella = forms[2].QuerySelector("button.person-toggle.person-toggle--home")!;
        Assert.Equal("false", ella.GetAttribute("aria-pressed"));
        Assert.Equal("Ella, out for dinner at Nan's. Mark home", ella.GetAttribute("aria-label"));
        Assert.Contains("Out, at Nan's", ella.TextContent);
        var mum = forms[0].QuerySelector("button.person-toggle")!;
        Assert.Equal("true", mum.GetAttribute("aria-pressed"));
        Assert.Equal("Mum, home for dinner. Mark out", mum.GetAttribute("aria-label"));
        Assert.False(mum.HasAttribute("disabled"));
        Assert.Equal("Breakfast and lunch: everyone's home.", home.QuerySelector(".field__hint")!.TextContent);
        var markOut = home.QuerySelectorAll("a").Single(a => a.TextContent.Trim() == "Mark someone out");
        Assert.Equal("/plan/2026-12-19/out?date=2026-12-25&slot=3", markOut.GetAttribute("href"));
        Assert.Equal("/plan/2026-12-19/_out?date=2026-12-25&slot=3", markOut.GetAttribute("hx-get"));

        var dinner = root.QuerySelector(".card.dinner-empty")!;
        Assert.Equal("Nothing planned yet", dinner.QuerySelector(".row__title")!.TextContent);
        Assert.Equal(["3 home · serves 3", "Shopping counts 3"], dinner.QuerySelectorAll(".meta > span").Select(s => s.TextContent.Trim()));
        Assert.Equal("Mum, Dad and Sam: 2½ portions, rounded up to 3.", dinner.QuerySelector("p.t-small.muted")!.TextContent);
        Assert.Equal("Add dinner", dinner.QuerySelector("a.btn.btn--primary")!.TextContent.Trim());
    }

    [Fact]
    public async Task A_child_can_only_toggle_themselves()
    {
        var friday = new DateOnly(2026, 12, 25);
        var root = await RenderDayAsync(DayPanelModel.From(WhosHomeModel(isParent: false, me: "sam"), friday, new Dictionary<string, string>()));

        Assert.Equal("3 of 4", root.QuerySelector(".whos-home__count")!.TextContent);
        var toggles = root.QuerySelectorAll("button.person-toggle--home");
        Assert.Equal([true, true, true, false], toggles.Select(t => t.HasAttribute("disabled")));
        Assert.Null(root.QuerySelector(".card.dinner-empty a.btn--primary"));
    }

    [Fact]
    public async Task Without_people_the_day_panel_has_no_whos_home()
    {
        var root = await RenderDayAsync(DayPanelModel.From(Model(), new DateOnly(2026, 12, 25), new Dictionary<string, string>()));
        Assert.Null(root.QuerySelector(".whos-home"));
        Assert.Null(root.QuerySelector(".dinner-empty"));
    }

    [Fact]
    public async Task Mark_out_panel_ticks_the_opened_slot_and_labels_the_button()
    {
        var plan = WhosHomeModel();
        var model = MarkOutModel.Start(plan.WeekStart, new DateOnly(2026, 12, 25), MealSlot.Dinner, plan.People, plan.Absences, isParent: true);
        var root = await UiRenderer.RenderAsync<MarkOutPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Open"] = true });

        var dialog = root.QuerySelector("dialog#mark-out-panel.panel-dialog[open]")!;
        Assert.Equal("Who's out?", dialog.QuerySelector("h2")!.TextContent);
        Assert.Equal("Friday 25 December", dialog.QuerySelector(".overlay__title .t-small")!.TextContent);
        var form = dialog.QuerySelector("form[method=post][action='/plan/2026-12-19/out']")!;
        Assert.Equal("Turn on anyone who won't be home", form.QuerySelector("section.list .section-title")!.TextContent);
        var switches = form.QuerySelectorAll("input[type=checkbox][name=out].switch");
        Assert.Equal(["mum", "dad", "ella", "sam"], switches.Select(s => s.GetAttribute("value")));
        Assert.Equal([false, false, true, false], switches.Select(s => s.HasAttribute("checked")));
        Assert.Equal("Ella is out", switches[2].GetAttribute("aria-label"));
        Assert.Equal(["Home · portion 1", "Home · portion 1", "Out · portion ¾", "Home · portion ½"],
            form.QuerySelectorAll(".row .row__sub").Select(s => s.TextContent));
        Assert.Equal("At Nan's", form.QuerySelector("input[name=note]")!.GetAttribute("value"));
        Assert.Equal("Optional. Shows on the plan so everyone knows.", form.QuerySelector("#out-note-hint")!.TextContent);
        var slots = form.QuerySelectorAll("input[type=checkbox][name=slots]");
        Assert.Equal(["1", "2", "3"], slots.Select(s => s.GetAttribute("value")));
        Assert.Equal([false, false, true], slots.Select(s => s.HasAttribute("checked")));
        Assert.Equal("Friday dinner: 3 home, so it serves 3 and the shopping list buys for 3. If a meal is already planned, its servings change too.",
            form.QuerySelector(".alert.alert--info")!.TextContent.Trim());
        Assert.Equal("Mark Ella out for dinner", form.QuerySelector("button[type=submit].btn--primary")!.TextContent.Trim());

        var child = MarkOutModel.Start(plan.WeekStart, new DateOnly(2026, 12, 25), MealSlot.Dinner, WhosHomeModel(false, "sam").People, plan.Absences, isParent: false);
        var childRoot = await UiRenderer.RenderAsync<MarkOutPanel>(new Dictionary<string, object?> { ["Model"] = child, ["Open"] = false });
        Assert.Equal([true, true, true, false], childRoot.QuerySelectorAll("input[name=out]").Select(s => s.HasAttribute("disabled")));
    }

    [Fact]
    public async Task Tiles_say_who_is_out()
    {
        var model = WhosHomeModel();
        var week = Week();
        var root = await RenderAsync(model);

        var friday = root.QuerySelector(".tile[data-date='2026-12-25']")!;
        Assert.Equal("3 of 4 home · Ella at Nan's", friday.QuerySelector(".tile__sub")!.TextContent.Trim());
        Assert.Equal("/plan/2026-12-19/day/2026-12-25", friday.GetAttribute("href"));

        var soup = Model(week) with { People = model.People, Absences = [HomeTextTests.Out("sam", "Sam", date: "2026-12-23")] };
        var wednesday = (await RenderAsync(soup)).QuerySelector("a.tile.k-freezer .tile__sub")!;
        Assert.Equal("Freezer · frozen 3 October · 3 of 4 home", wednesday.TextContent);
    }

    [Fact]
    public async Task The_board_shows_who_is_out()
    {
        var root = await RenderAsync(WhosHomeModel());

        var cell = root.QuerySelector(".board__cell[data-date='2026-12-25'][data-slot='3']")!;
        var link = cell.QuerySelector("a.board__home")!;
        Assert.Equal("Who's home Friday dinner: 3 of 4. Ella is out, at Nan's. Change", link.GetAttribute("aria-label"));
        Assert.Equal("/plan/2026-12-19/out?date=2026-12-25&slot=3", link.GetAttribute("href"));
        var avatars = link.QuerySelectorAll(".avatar-stack .avatar.avatar--sm");
        Assert.Equal(["M", "D", "S", "E"], avatars.Select(a => a.TextContent));
        Assert.True(avatars[3].ClassList.Contains("avatar--out"));
        Assert.Equal("3 of 4 home", link.QuerySelector(".board__sub b")!.TextContent);
        Assert.Contains("Ella out, at Nan's", link.QuerySelector(".board__sub")!.TextContent);

        Assert.Null(root.QuerySelector(".board__cell[data-date='2026-12-25'][data-slot='2'] a.board__home"));
    }

    [Fact]
    public async Task An_empty_week_with_someone_out_still_shows_its_days()
    {
        var next = new Week { WeekStart = "2026-12-26" };
        var people = PeopleTextTests.Household();
        var empty = Model(next) with { People = people };
        Assert.Empty((await RenderAsync(empty)).QuerySelectorAll(".week-tiles .tile"));

        var away = empty with { Absences = [HomeTextTests.Out("sam", "Sam", date: "2027-01-01")] };
        var root = await RenderAsync(away);
        Assert.Equal(7, root.QuerySelectorAll(".week-tiles .tile").Length);
        Assert.Equal("3 of 4 home · Sam's out", root.QuerySelector(".tile[data-date='2027-01-01'] .tile__sub")!.TextContent.Trim());
    }

    /// <summary>Friday dinner split: Pasta for Ella and Sam (named), Curry for the rest (Mum and Dad).</summary>
    private static PlanModel StackedModel(bool isParent = true, DateOnly? today = null)
    {
        var week = new Week { WeekStart = WeekStart };
        var pasta = Entry("pasta", "2026-12-25", "Pasta", MealKind.Recipe, servings: 2);
        pasta.RecipeId = "r-pasta";
        pasta.EaterIds.Add("ella");
        pasta.EaterIds.Add("sam");
        pasta.EatingIds.Add("ella");
        pasta.EatingIds.Add("sam");
        pasta.CreateTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        var curry = Entry("curry", "2026-12-25", "Curry", MealKind.Recipe, servings: 2);
        curry.RecipeId = "r-curry";
        curry.EatingIds.Add("mum");
        curry.EatingIds.Add("dad");
        curry.CreateTime = Google.Protobuf.WellKnownTypes.Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 18, 9, 5, 0, TimeSpan.Zero));
        week.Entries.Add(curry);
        week.Entries.Add(pasta);
        return Model(week, today: today, isParent: isParent) with { People = PeopleTextTests.Household() };
    }

    [Fact]
    public async Task Stacked_meals_name_who_is_eating_each()
    {
        var root = await RenderAsync(StackedModel());
        var tile = root.QuerySelector("a.tile[data-date='2026-12-25']")!;
        Assert.Equal(["Pasta · Ella, Sam", "Curry · Mum, Dad"], tile.QuerySelectorAll(".tile__title").Select(t => t.TextContent));

        var cell = root.QuerySelector(".board__cell[data-date='2026-12-25'][data-slot='3']")!;
        Assert.Equal(["Pasta · Ella, Sam", "Curry · Mum, Dad"], cell.QuerySelectorAll(".board__title").Select(t => t.TextContent));

        var tonight = (await RenderAsync(StackedModel(today: new DateOnly(2026, 12, 25)))).QuerySelector("section.tonight")!;
        Assert.Equal("Pasta · Ella, Sam", tonight.QuerySelector("h1")!.TextContent.Trim());
        Assert.Equal("Curry · Mum, Dad", tonight.QuerySelector("p.t-h3")!.TextContent.Trim());

        // One meal in the slot keeps its plain title.
        var single = await RenderAsync(Model());
        Assert.Equal("Rolled rib eye roast", single.QuerySelector("a.tile[data-date='2026-12-20'] .tile__title")!.TextContent);
    }

    [Fact]
    public async Task A_stacked_meal_nobody_is_eating_says_no_one_yet_and_offers_who_is_eating()
    {
        var plan = StackedModel();
        plan.Find("curry")!.EatingIds.Clear(); // Pasta took everyone: the curry, later in the slot, defaults to nobody.

        var root = await RenderAsync(plan);
        Assert.Equal(["Pasta · Ella, Sam", "Curry · No one yet"],
            root.QuerySelectorAll("a.tile[data-date='2026-12-25'] .tile__title").Select(t => t.TextContent));
        var card = root.QuerySelector(".board__card[data-entry-id=curry]")!;
        Assert.Equal("Curry · No one yet", card.QuerySelector(".board__title")!.TextContent);
        var choose = card.QuerySelector("a.board__eaters")!;
        Assert.Equal("Who's eating?", choose.TextContent.Trim());
        Assert.Equal("/plan/entries/curry/eaters?week=2026-12-19", choose.GetAttribute("href"));
        Assert.Equal("/plan/entries/_eaters?id=curry&week=2026-12-19", choose.GetAttribute("hx-get"));
        Assert.Null(root.QuerySelector(".board__card[data-entry-id=pasta] a.board__eaters"));

        var day = await RenderDayAsync(DayPanelModel.From(plan, new DateOnly(2026, 12, 25), new Dictionary<string, string>()));
        var line = day.QuerySelectorAll(".entry.planned .eaters-line")[1];
        Assert.Equal("No one yet", line.QuerySelector(".eaters-line__text")!.TextContent);
        Assert.Equal("Choose who's eating", line.QuerySelector("a")!.TextContent.Trim());

        var childPlan = StackedModel(isParent: false);
        childPlan.Find("curry")!.EatingIds.Clear();
        Assert.Null((await RenderAsync(childPlan)).QuerySelector("a.board__eaters"));
    }

    [Fact]
    public async Task Day_sheet_entries_say_who_is_eating()
    {
        var friday = new DateOnly(2026, 12, 25);
        var root = await RenderDayAsync(DayPanelModel.From(StackedModel(), friday, new Dictionary<string, string>()));

        var lines = root.QuerySelectorAll(".entry.planned .eaters-line");
        Assert.Equal(2, lines.Length);
        Assert.Equal(["E", "S"], lines[0].QuerySelectorAll(".avatar-stack .avatar.avatar--sm").Select(a => a.TextContent));
        Assert.Equal("Ella and Sam", lines[0].QuerySelector(".eaters-line__text")!.TextContent);
        var change = lines[0].QuerySelector("a")!;
        Assert.Equal("Change", change.TextContent.Trim());
        Assert.Equal("Change who's eating Pasta", change.GetAttribute("aria-label"));
        Assert.Equal("/plan/entries/pasta/eaters?week=2026-12-19", change.GetAttribute("href"));
        Assert.Equal("/plan/entries/_eaters?id=pasta&week=2026-12-19", change.GetAttribute("hx-get"));
        Assert.Equal("#panel-host", change.GetAttribute("hx-target"));

        var child = await RenderDayAsync(DayPanelModel.From(StackedModel(isParent: false), friday, new Dictionary<string, string>()));
        Assert.Equal("Ella and Sam", child.QuerySelector(".eaters-line__text")!.TextContent);
        Assert.Null(child.QuerySelector(".eaters-line a"));

        var everyone = PlanView.Build(Week(), null, Saturday, true, [], null) with { People = PeopleTextTests.Household() };
        var roast = everyone.Find("roast")!;
        foreach (var p in everyone.People) roast.EatingIds.Add(p.Id);
        var sunday = await RenderDayAsync(DayPanelModel.From(everyone, new DateOnly(2026, 12, 20), new Dictionary<string, string>()));
        Assert.Equal("Everyone's eating", sunday.QuerySelector(".eaters-line__text")!.TextContent);
    }

    [Fact]
    public async Task Eaters_panel_ticks_who_is_eating_and_disables_who_is_out()
    {
        var plan = StackedModel();
        var curry = plan.Find("curry")!;
        var slot = plan.Days.Single(d => d.Date == new DateOnly(2026, 12, 25)).Entries;
        var model = EatersModel.Build(plan.WeekStart, curry, plan.People, [HomeTextTests.Out("ella", "Ella")], slot, null, null, null);
        var root = await UiRenderer.RenderAsync<EatersPanel>(new Dictionary<string, object?> { ["Model"] = model, ["Open"] = true });

        var dialog = root.QuerySelector("dialog#eaters-panel.panel-dialog[open]")!;
        Assert.Equal("Who's eating Curry?", dialog.QuerySelector("h2")!.TextContent);
        Assert.Equal("Friday 25 dinner", dialog.QuerySelector(".overlay__title .t-small")!.TextContent);
        var form = dialog.QuerySelector("form[method=post][action='/plan/entries/curry/eaters']")!;
        Assert.Equal("/plan/entries/curry/eaters", form.GetAttribute("hx-post"));
        Assert.Equal("2026-12-19", form.QuerySelector("input[type=hidden][name=week]")!.GetAttribute("value"));
        // Curry has no named eaters: unchanged, it keeps following who's home (everyone home not on the pasta).
        Assert.Equal("mum,dad", form.QuerySelector("input[type=hidden][name=eatersDefault]")!.GetAttribute("value"));
        var ticks = form.QuerySelectorAll("label.person-toggle input[type=checkbox][name=eaters]");
        Assert.Equal(["mum", "dad", "ella", "sam"], ticks.Select(t => t.GetAttribute("value")));
        Assert.Equal([true, true, false, false], ticks.Select(t => t.HasAttribute("checked")));
        Assert.Equal([false, false, true, false], ticks.Select(t => t.HasAttribute("disabled")));
        Assert.Contains("Out", form.QuerySelectorAll("label.person-toggle")[2].TextContent);
        var servings = form.QuerySelector("input#eaters-servings[name=servings]")!;
        Assert.Null(servings.GetAttribute("value"));
        Assert.Equal("Leave blank to work it out from who's eating", servings.Closest(".field")!.QuerySelector(".field__hint")!.TextContent);
        Assert.Equal("Save", form.QuerySelector("button[type=submit].btn--primary")!.TextContent.Trim());

        // Typed servings show; an out person named on the meal stays on it.
        var pasta = plan.Find("pasta")!;
        pasta.ServingsFixed = true;
        pasta.Servings = 5;
        var fixedModel = EatersModel.Build(plan.WeekStart, pasta, plan.People, [HomeTextTests.Out("ella", "Ella")], slot, null, null, "Try again");
        var fixedRoot = await UiRenderer.RenderAsync<EatersPanel>(new Dictionary<string, object?> { ["Model"] = fixedModel, ["Open"] = false });
        Assert.Equal("5", fixedRoot.QuerySelector("input#eaters-servings")!.GetAttribute("value"));
        Assert.Equal("ella", fixedRoot.QuerySelector("input[type=hidden][name=eaters]")!.GetAttribute("value"));
        Assert.Equal("Try again", fixedRoot.QuerySelector(".alert.alert--error")!.TextContent.Trim());
    }

    /// <summary>Sunday's roast: Ella is allergic to peanuts in it, Sam doesn't like the mushrooms.</summary>
    private static PlanModel WarnedModel(bool isParent = true, DateOnly? today = null)
    {
        var model = Model(today: today, isParent: isParent) with { People = PeopleTextTests.Household() };
        var roast = model.Find("roast")!;
        foreach (var p in model.People) roast.EatingIds.Add(p.Id);
        roast.Warnings.Add(WarningTextTests.Allergy("Ella", "peanuts", "peanut butter", "crushed peanuts"));
        roast.Warnings.Add(WarningTextTests.Dislike("Sam", "mushrooms", "button mushrooms"));
        return model;
    }

    [Fact]
    public async Task Allergy_warnings_show_on_the_tile_tonight_and_the_board()
    {
        var root = await RenderAsync(WarnedModel());

        var tile = root.QuerySelector("a.tile[data-date='2026-12-20']")!;
        var warn = tile.QuerySelector(".tile__warn")!;
        Assert.NotNull(warn.QuerySelector("svg"));
        Assert.Equal("Contains peanuts — Ella is allergic", warn.QuerySelector(".sr-only")!.TextContent);
        Assert.Null(root.QuerySelector("a.tile[data-date='2026-12-22'] .tile__warn"));

        var tonight = (await RenderAsync(WarnedModel(today: new DateOnly(2026, 12, 20)))).QuerySelector("section.tonight")!;
        var alert = tonight.QuerySelector(".food-alerts .alert.alert--error[role=alert]")!;
        Assert.Equal("Contains peanuts — Ella is allergic", alert.QuerySelector("strong")!.TextContent);
        Assert.Equal("Peanut butter and crushed peanuts are in this recipe.", alert.QuerySelector(".t-small")!.TextContent);
        Assert.Equal("Sam doesn't like mushrooms", tonight.QuerySelector(".food-alerts p.t-small.muted")!.TextContent);

        var card = root.QuerySelector(".board__cell[data-date='2026-12-20'][data-slot='3'] .board__card")!;
        Assert.Equal(["Peanuts"], card.QuerySelectorAll(".chip.chip--danger").Select(c => c.TextContent.Trim()));
    }

    [Fact]
    public async Task The_day_sheet_warns_but_every_action_still_works()
    {
        var root = await RenderDayAsync(DayPanelModel.From(WarnedModel(), new DateOnly(2026, 12, 20), new Dictionary<string, string>()));

        var entry = root.QuerySelector(".entry.planned")!;
        Assert.Equal("Contains peanuts — Ella is allergic", entry.QuerySelector(".food-alerts .alert--error strong")!.TextContent);
        Assert.Equal("Sam doesn't like mushrooms", entry.QuerySelector(".food-alerts p.t-small.muted")!.TextContent);
        Assert.Null(entry.QuerySelector(".food-alerts p.t-small.muted .alert"));
        var buttons = entry.QuerySelectorAll(".form-actions button, .form-actions a");
        Assert.NotEmpty(buttons);
        Assert.All(buttons, b => Assert.False(b.HasAttribute("disabled")));
        Assert.Contains(buttons, b => b.TextContent.Trim() == "Cooked");
    }
}
