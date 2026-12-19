using AngleSharp.Dom;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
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
        Assert.Contains("Tue 22 · Dinner", row.TextContent);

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

        // Following who's eating: nothing to reset; servings only through "Adjust serves…".
        Assert.Null(row.QuerySelector("[data-servings-changed]"));
        var adjust = row.QuerySelector("details.shopping-meal__adjust form")!;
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
        Assert.Null(row.QuerySelector("details.shopping-meal__adjust"));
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
        Assert.Equal("+2 portions", row.QuerySelector("[data-freezer-value]")!.TextContent.Trim());
    }
}
