using AngleSharp.Dom;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Partials;
using Mise.UnitTests.Web;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Ui;

public class ShoppingComponentTests
{
    private static (IReadOnlyList<ShoppingMeal> Meals, IReadOnlyList<ShoppingItem> Items) Sample(bool typed = false)
    {
        var bolognese = Entry("bolognese", "2026-12-22", "Spaghetti bolognese", MealKind.Recipe, servings: typed ? 5 : 2);
        bolognese.ServingsNeeded = 2;
        bolognese.ExtraToFreeze = 2;
        bolognese.ServingsFixed = typed;
        bolognese.EatingIds.AddRange(["mum", "dad"]);
        var soup = Entry("soup", "2026-12-23", "Beef and barley soup", MealKind.Freezer);
        var mince = new ShoppingItem { Key = "beef mince", Name = "beef mince" };
        mince.Amounts.Add(new Amount { Quantity = 700, Unit = "g" });
        mince.RecipeTitles.Add("Spaghetti bolognese");
        mince.EntryIds.Add("bolognese");
        return ([new ShoppingMeal { Entry = bolognese, ServingsToBuy = 7 }, new ShoppingMeal { Entry = soup }], [mince]);
    }

    private static Task<IElement> RenderAsync(bool isParent, bool typed = false)
    {
        var (meals, items) = Sample(typed);
        return UiRenderer.RenderAsync<ShoppingListView>(new Dictionary<string, object?>
        {
            ["WeekStart"] = WeekStart,
            ["Items"] = items,
            ["Meals"] = meals,
            ["People"] = (IReadOnlyList<Person>)PeopleTextTests.Household(),
            ["IsParent"] = isParent,
        });
    }

    [Fact]
    public async Task Parents_see_who_a_meal_feeds_and_step_its_extra_for_the_freezer()
    {
        var root = await RenderAsync(isParent: true);

        var meals = root.QuerySelector("#shopping-list section.shopping-meals")!;
        Assert.Equal("This week's meals", meals.QuerySelector("h2")!.TextContent.Trim());
        var row = meals.QuerySelector(".shopping-meal[data-entry-id='bolognese']")!;
        Assert.Equal("Spaghetti bolognese", row.QuerySelector(".row__title")!.TextContent.Trim());
        Assert.Equal("Tue 22", Assert.Single(row.QuerySelectorAll(".shopping-meal__badges .chip")).TextContent.Trim());
        // Closed, a dish is its days and its total: who it feeds and what can be changed are in the expander.
        Assert.False(row.QuerySelector("details.shopping-meal__more")!.HasAttribute("open"));
        Assert.Null(row.QuerySelector(".row__body .shopping-meal__feeds"));

        // Who it feeds opens who's eating, back to the shopping list.
        var feeds = row.QuerySelector(".shopping-meal__feeds a")!;
        Assert.Equal("Feeds 2 · Mum and Dad", feeds.TextContent.Trim());
        Assert.Equal("/plan/entries/bolognese/eaters?week=2026-12-19&from=shopping", feeds.GetAttribute("href"));
        Assert.Equal("/plan/entries/_eaters?id=bolognese&week=2026-12-19&from=shopping", feeds.GetAttribute("hx-get"));
        Assert.Contains("Buying for 7 serves", row.QuerySelector(".shopping-meal__buying")!.TextContent);
        Assert.Contains("1 to buy", row.TextContent);

        var stepper = row.QuerySelector(".shopping-meal__freezer [role=group].stepper")!;
        Assert.Equal("Extra for the freezer: Spaghetti bolognese", stepper.GetAttribute("aria-label"));
        Assert.Equal("+2 portions", row.QuerySelector("[data-freezer-value]")!.TextContent.Trim());
        Assert.Equal("polite", row.QuerySelector("[data-freezer-value]")!.GetAttribute("aria-live"));
        var forms = stepper.QuerySelectorAll("form");
        Assert.All(forms, f =>
        {
            Assert.Equal("/shopping/2026-12-19/meals/bolognese/freeze", f.GetAttribute("action"));
            Assert.Equal("#shopping-list", f.GetAttribute("hx-target"));
        });
        Assert.Equal(["-1", "1"], forms.Select(f => f.QuerySelector("input[name=delta]")!.GetAttribute("value")));

        // Following who's eating: nothing to reset; servings only typed behind the expander.
        Assert.Null(row.QuerySelector("[data-servings-changed]"));
        var adjust = row.QuerySelector("details.shopping-meal__more form.shopping-meal__adjust-form")!;
        Assert.Equal("/shopping/2026-12-19/meals/bolognese/servings", adjust.GetAttribute("action"));
        Assert.Equal("2", adjust.QuerySelector("input[name=servings]")!.GetAttribute("placeholder"));

        // A freezer meal buys nothing: muted, no stepper.
        var soup = meals.QuerySelector(".shopping-meal[data-entry-id='soup']")!;
        Assert.Contains("shopping-meal--none", soup.ClassList);
        Assert.Contains("Nothing to buy: it's in the freezer", soup.TextContent);
        Assert.Null(soup.QuerySelector(".stepper"));
        Assert.True(root.QuerySelector("#shopping-list")!.HasAttribute("data-closes-panel")); // who's eating closes as the list swaps in
    }

    [Fact]
    public async Task Typed_servings_say_so_and_can_go_back_to_who_is_eating()
    {
        var root = await RenderAsync(isParent: true, typed: true);

        var row = root.QuerySelector(".shopping-meal[data-entry-id='bolognese']")!;
        var changed = row.QuerySelector("[data-servings-changed]")!;
        Assert.Contains("Cooking 5 serves (you changed this)", changed.TextContent);
        var reset = changed.QuerySelector("form[action='/shopping/2026-12-19/meals/bolognese/reset']")!;
        Assert.Equal("#shopping-list", reset.GetAttribute("hx-target"));
        Assert.Equal("Reset Spaghetti bolognese to who's eating (2)", reset.QuerySelector("button")!.GetAttribute("aria-label"));
        Assert.Null(row.QuerySelector(".shopping-meal__adjust-form"));
    }

    [Fact]
    public async Task Children_see_who_a_meal_feeds_but_cannot_change_it()
    {
        var root = await RenderAsync(isParent: false, typed: true);

        var row = root.QuerySelector(".shopping-meal[data-entry-id='bolognese']")!;
        Assert.Null(row.QuerySelector(".stepper"));
        Assert.Empty(row.QuerySelectorAll("form"));
        Assert.Null(row.QuerySelector(".shopping-meal__feeds a"));
        Assert.Equal("Feeds 2 · Mum and Dad", row.QuerySelector(".shopping-meal__feeds")!.TextContent.Trim());
        Assert.Equal("Buying for 7 serves, 2 for the freezer · 1 to buy", row.QuerySelector(".shopping-meal__buying")!.TextContent.Trim());
        Assert.StartsWith("Details", row.QuerySelector("details summary")!.TextContent.Trim());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_dish_on_two_days_is_one_row_with_its_days_and_total(bool isParent)
    {
        ShoppingMeal Curry(string id, string date, int serves)
        {
            var entry = Entry(id, date, "Beef curry", MealKind.Recipe, servings: serves);
            entry.RecipeId = "r-curry";
            entry.ServingsNeeded = 2;
            entry.ServingsFixed = serves != 2;
            entry.EatingIds.AddRange(["mum", "dad"]);
            return new ShoppingMeal { Entry = entry, ServingsToBuy = serves };
        }

        var beef = new ShoppingItem { Key = "beef", Name = "beef", EntryIds = { "sat", "mon" } };
        var root = await UiRenderer.RenderAsync<ShoppingListView>(new Dictionary<string, object?>
        {
            ["WeekStart"] = WeekStart,
            ["Items"] = (IReadOnlyList<ShoppingItem>)[beef],
            ["Meals"] = (IReadOnlyList<ShoppingMeal>)[Curry("sat", "2026-12-19", 2), Curry("mon", "2026-12-21", 1)],
            ["People"] = (IReadOnlyList<Person>)PeopleTextTests.Household(),
            ["IsParent"] = isParent,
        });

        var row = Assert.Single(root.QuerySelectorAll(".shopping-meal"));
        Assert.Equal(["Sat 19", "Mon 21"], row.QuerySelectorAll(".shopping-meal__badges .chip").Select(c => c.TextContent.Trim()));
        Assert.Equal("Buying for 3 serves · 1 to buy", row.QuerySelector(".shopping-meal__buying")!.TextContent.Trim());

        // Each day's own serves and freezer are folded away, each serves control naming its day.
        var more = row.QuerySelector("details.shopping-meal__more")!;
        Assert.False(more.HasAttribute("open"));
        Assert.StartsWith(isParent ? "Change serves or freezer" : "Details", more.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal(["Sat 19 · Dinner", "Mon 21 · Dinner"], more.QuerySelectorAll("h3").Select(h => h.TextContent.Trim()));
        Assert.Null(row.QuerySelector(".row__body .shopping-meal__feeds"));
        Assert.Contains("Cooking 1 serve (you changed this)", more.QuerySelector("[data-day-entry=mon]")!.TextContent);
        // The freezer extra is the dish's: one stepper, not one a day.
        Assert.Single(more.QuerySelectorAll("[data-freezer-value]"));
        Assert.Empty(more.QuerySelectorAll(".shopping-meal__day [data-freezer-value]"));
        Assert.Equal(isParent ? 1 : 0, more.QuerySelectorAll("button[aria-label='One more portion to freeze of Beef curry']").Length);
        if (!isParent) Assert.Empty(row.QuerySelectorAll("form"));
    }

    private static string[] AllAnswers(IElement root) =>
        [.. root.QuerySelectorAll(".shopping-check__all button").Select(b => b.TextContent.Trim())];

    [Fact]
    public async Task All_the_checks_can_be_answered_at_once()
    {
        var oil = CheckItem("oil", ShoppingItemCheck.OnHand, "Pantry");
        var salt = CheckItem("salt", ShoppingItemCheck.Staple);
        var rice = CheckItem("rice", ShoppingItemCheck.Staple, answered: true, isChecked: true);

        var fresh = await RenderItemsAsync(oil, salt);
        Assert.Equal(["Have them all", "Need to buy all"], AllAnswers(fresh));

        // Some answered: only the rest are posted.
        var some = await RenderItemsAsync(oil, salt, rice);
        Assert.Equal(["Have the rest", "Need to buy the rest"], AllAnswers(some));
        var forms = some.QuerySelectorAll(".shopping-check__all form");
        Assert.Equal(["true", "false"], forms.Select(f => f.QuerySelector("input[name=checked]")!.GetAttribute("value")));
        Assert.All(forms, f => Assert.Equal(["oil", "salt"], f.QuerySelectorAll("input[name=keys]").Select(i => i.GetAttribute("value"))));

        Assert.Empty(AllAnswers(await RenderItemsAsync(oil, rice))); // one left: its own answers will do
    }
    // ---- Check you have these ----

    private static ShoppingItem CheckItem(string name, ShoppingItemCheck check, string onHand = "", bool answered = false, bool? isChecked = null)
    {
        var item = new ShoppingItem
        {
            Key = name, Name = name, Check = check, OnHand = onHand, Answered = answered,
            Checked = isChecked ?? check == ShoppingItemCheck.OnHand,
        };
        item.Amounts.Add(new Amount { Quantity = 2, Unit = "tbsp" });
        item.RecipeTitles.Add("Spaghetti bolognese");
        item.EntryIds.Add("bolognese");
        return item;
    }

    private static Task<IElement> RenderItemsAsync(params ShoppingItem[] items)
    {
        var (meals, mince) = Sample();
        return UiRenderer.RenderAsync<ShoppingListView>(new Dictionary<string, object?>
        {
            ["WeekStart"] = WeekStart,
            ["Items"] = (IReadOnlyList<ShoppingItem>)[.. mince, .. items],
            ["Meals"] = meals,
            ["People"] = (IReadOnlyList<Person>)PeopleTextTests.Household(),
            ["IsParent"] = false,
        });
    }

    [Fact]
    public async Task Items_worth_checking_at_home_come_first_with_where_they_are()
    {
        var root = await RenderItemsAsync(
            CheckItem("olive oil", ShoppingItemCheck.OnHand, "Pantry"),
            CheckItem("basil", ShoppingItemCheck.OnHand, "Garden"),
            CheckItem("parmesan", ShoppingItemCheck.OnHand, "Fridge"),
            CheckItem("salt", ShoppingItemCheck.Staple),
            CheckItem("zucchini", ShoppingItemCheck.GardenOutOfSeason));

        var section = root.QuerySelector("#shopping-check")!;
        // First in the list, above this week's meals and what to buy.
        Assert.Same(root.QuerySelector(".shopping-layout"), section.NextElementSibling);
        Assert.Equal("Check you have these", section.QuerySelector("h2")!.TextContent.Trim());
        Assert.Equal("5 to check", section.QuerySelector(".shopping-check__count")!.TextContent.Trim());
        string Where(string key) => section.QuerySelector($"[data-check-key='{key}'] .shopping-check__where")!.TextContent.Trim();
        Assert.Equal("Pantry", Where("olive oil"));
        Assert.Equal("Garden · in season", Where("basil"));
        Assert.Equal("Fridge", Where("parmesan"));
        Assert.Equal("Usually in the pantry", Where("salt"));
        Assert.Equal("In the garden? (out of season)", Where("zucchini"));
        Assert.Equal("2 tbsp", section.QuerySelector("[data-check-key='salt'] .item-amount")!.TextContent.Trim());

        // Two answers, each a form that posts without JS and swaps the list with htmx.
        var forms = section.QuerySelectorAll("[data-check-key='salt'] form");
        Assert.Equal(["Have it", "Need to buy"], forms.Select(f => f.QuerySelector("button")!.TextContent.Trim()));
        Assert.Equal(["true", "false"], forms.Select(f => f.QuerySelector("input[name=checked]")!.GetAttribute("value")));
        Assert.All(forms, f =>
        {
            Assert.Equal("/shopping/2026-12-19/check", f.GetAttribute("action"));
            Assert.Equal("#shopping-list", f.GetAttribute("hx-target"));
            Assert.Equal("salt", f.QuerySelector("input[name=key]")!.GetAttribute("value"));
        });
        Assert.All(section.QuerySelectorAll("button[aria-pressed]"), b => Assert.Equal("false", b.GetAttribute("aria-pressed")));

        // Unanswered, they're in neither list below: only the mince is to buy.
        var lists = root.QuerySelectorAll(".shopping-main .shopping-items .shopping-item");
        Assert.Equal(["beef mince"], lists.Select(l => l.QuerySelector(".row__title")!.TextContent.Trim()));
    }

    [Fact]
    public async Task An_answer_shows_and_moves_the_item_to_its_list()
    {
        var root = await RenderItemsAsync(
            CheckItem("passata", ShoppingItemCheck.OnHand, "Pantry", answered: true, isChecked: false),
            CheckItem("salt", ShoppingItemCheck.Staple, answered: true, isChecked: true),
            CheckItem("rice", ShoppingItemCheck.Staple));

        var section = root.QuerySelector("#shopping-check")!;
        Assert.Equal("1 to check", section.QuerySelector(".shopping-check__count")!.TextContent.Trim());
        Assert.Equal("true", section.QuerySelector("[data-check-key='passata'] form:last-of-type button")!.GetAttribute("aria-pressed"));
        Assert.Equal("true", section.QuerySelector("[data-check-key='salt'] form:first-of-type button")!.GetAttribute("aria-pressed"));

        // A staple we have: offer to remember it's in the pantry (any member may).
        var remember = section.QuerySelector("[data-check-key='salt'] form[action='/shopping/2026-12-19/remember']")!;
        Assert.Equal("Remember it's in the pantry", remember.QuerySelector("button")!.TextContent.Trim());
        Assert.Equal("salt", remember.QuerySelector("input[name=key]")!.GetAttribute("value"));
        Assert.Null(section.QuerySelector("[data-check-key='passata'] form[action$='/remember']"));
        Assert.Null(section.QuerySelector("[data-check-key='rice'] form[action$='/remember']"));

        var toBuy = root.QuerySelectorAll(".shopping-main .shopping-items:not(.have) .row__title").Select(t => t.TextContent.Trim());
        var have = root.QuerySelectorAll(".shopping-main .shopping-items.have .row__title").Select(t => t.TextContent.Trim());
        Assert.Equal(["beef mince", "passata"], toBuy);
        Assert.Equal(["salt"], have);
    }

    [Fact]
    public async Task All_answered_collapses_to_all_checked_with_edit()
    {
        var root = await RenderItemsAsync(
            CheckItem("passata", ShoppingItemCheck.OnHand, "Pantry", answered: true, isChecked: true),
            CheckItem("salt", ShoppingItemCheck.Staple, answered: true, isChecked: false));

        var section = root.QuerySelector("#shopping-check")!;
        Assert.Equal("DETAILS", section.TagName);
        Assert.False(section.HasAttribute("open"));
        var summary = section.QuerySelector("summary")!;
        Assert.Contains("All checked ✓", summary.TextContent);
        Assert.Contains("Edit", summary.TextContent);
        Assert.NotNull(section.QuerySelector("[data-check-key='salt'] form"));
    }

    [Fact]
    public async Task Nothing_to_check_shows_no_section()
    {
        var root = await RenderItemsAsync();
        Assert.Null(root.QuerySelector("#shopping-check"));
    }
    // ---- All items / By meal ----

    private static Task<IElement> RenderViewAsync(ShoppingView view)
    {
        var (meals, items) = Sample();
        var onion = new ShoppingItem { Key = "onion", Name = "onion", Checked = true };
        onion.Amounts.Add(new Amount { Quantity = 2 });
        onion.EntryIds.AddRange(["bolognese", "soup"]);
        onion.Shares.Add(new ShoppingItemShare { EntryId = "bolognese", Amounts = { new Amount { Quantity = 1 } } });
        return UiRenderer.RenderAsync<ShoppingListView>(new Dictionary<string, object?>
        {
            ["WeekStart"] = WeekStart,
            ["Items"] = (IReadOnlyList<ShoppingItem>)[.. items, onion],
            ["Meals"] = meals,
            ["People"] = (IReadOnlyList<Person>)PeopleTextTests.Household(),
            ["IsParent"] = true,
            ["View"] = view,
        });
    }

    [Fact]
    public async Task A_switch_above_the_list_picks_all_items_or_by_meal_with_or_without_htmx()
    {
        var root = await RenderViewAsync(ShoppingView.All);

        var items = root.QuerySelector("#shopping-items")!;
        var form = items.QuerySelector("form.shopping-view")!;
        Assert.Equal("get", form.GetAttribute("method"));
        Assert.Equal("/shopping/2026-12-19", form.GetAttribute("action"));
        var buttons = form.QuerySelectorAll("button[name=view]");
        Assert.Equal(["All items", "By meal"], buttons.Select(b => b.TextContent.Trim()));
        Assert.Equal(["all", "meal"], buttons.Select(b => b.GetAttribute("value")));
        Assert.Equal(["true", "false"], buttons.Select(b => b.GetAttribute("aria-checked")));
        var meal = buttons[1];
        Assert.Equal("/shopping/2026-12-19/_items?view=meal", meal.GetAttribute("hx-get"));
        Assert.Equal("#shopping-items", meal.GetAttribute("hx-target"));
        Assert.Equal("#shopping-items", meal.GetAttribute("hx-select"));
        Assert.Equal("/shopping/2026-12-19?view=meal", meal.GetAttribute("hx-push-url"));

        // All items: the combined list, summed.
        Assert.NotNull(items.QuerySelector(".shopping-items .shopping-item[data-item-key='beef mince']"));
        Assert.Null(items.QuerySelector(".shopping-group"));
    }

    [Fact]
    public async Task By_meal_groups_each_meals_share_under_its_heading()
    {
        var root = await RenderViewAsync(ShoppingView.Meal);

        var items = root.QuerySelector("#shopping-items")!;
        Assert.Equal("true", items.QuerySelector("button[value=meal]")!.GetAttribute("aria-checked"));
        var group = Assert.Single(items.QuerySelectorAll(".shopping-group"));
        Assert.Equal("Tue 22 · Dinner · Spaghetti bolognese · Buying for 7", group.QuerySelector("h3")!.TextContent.Trim());
        Assert.Contains("1 to buy", group.TextContent);
        var onion = group.QuerySelector(".shopping-item[data-item-key='onion']")!;
        Assert.Equal("1", onion.QuerySelector(".item-amount")!.TextContent.Trim());
        Assert.Equal("also in Wed dinner", onion.QuerySelector(".item-sources")!.TextContent.Trim());
        Assert.Contains("checked", onion.ClassList);
        // The same tick form as All items, so a tick shows in both.
        Assert.Equal("/shopping/2026-12-19/check", onion.QuerySelector("form")!.GetAttribute("action"));
    }
}
