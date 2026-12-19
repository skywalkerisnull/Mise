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
        var bolognese = Entry("bolognese", "2026-12-22", "Spaghetti bolognese", MealKind.Recipe, servings: 5);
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
    public async Task Parents_step_a_meals_servings_and_the_whole_list_is_swapped()
    {
        var root = await RenderAsync(isParent: true);

        var meals = root.QuerySelector("#shopping-list section.shopping-meals")!;
        Assert.Equal("This week's meals", meals.QuerySelector("h2")!.TextContent.Trim());
        var row = meals.QuerySelector(".shopping-meal[data-entry-id='bolognese']")!;
        Assert.Equal("Spaghetti bolognese", row.QuerySelector(".row__title")!.TextContent.Trim());
        Assert.Contains("Tue 22 · Dinner", row.TextContent);
        Assert.Contains("Mum and Dad", row.TextContent);
        Assert.Contains("+2 to freeze", row.TextContent);
        Assert.Contains("1 to buy", row.TextContent);

        var stepper = row.QuerySelector("[role=group].stepper")!;
        Assert.Equal("Servings of Spaghetti bolognese", stepper.GetAttribute("aria-label"));
        Assert.Equal("5", stepper.QuerySelector(".stepper__value")!.TextContent);
        var forms = stepper.QuerySelectorAll("form");
        Assert.Equal(2, forms.Length);
        Assert.All(forms, f =>
        {
            Assert.Equal("/shopping/2026-12-19/meals/bolognese/servings", f.GetAttribute("action"));
            Assert.Equal("/shopping/2026-12-19/meals/bolognese/servings", f.GetAttribute("hx-post"));
            Assert.Equal("#shopping-list", f.GetAttribute("hx-target"));
        });
        Assert.Equal(["-1", "1"], forms.Select(f => f.QuerySelector("input[name=delta]")!.GetAttribute("value")));
        // Following who's eating: nothing to reset.
        Assert.Null(row.QuerySelector("form[action$='/reset']"));

        // A freezer meal buys nothing: muted, no stepper.
        var soup = meals.QuerySelector(".shopping-meal[data-entry-id='soup']")!;
        Assert.Contains("shopping-meal--none", soup.ClassList);
        Assert.Contains("Nothing to buy: it's in the freezer", soup.TextContent);
        Assert.Null(soup.QuerySelector(".stepper"));
    }

    [Fact]
    public async Task Typed_servings_can_go_back_to_who_is_eating()
    {
        var root = await RenderAsync(isParent: true, typed: true);

        var reset = root.QuerySelector(".shopping-meal[data-entry-id='bolognese'] form[action='/shopping/2026-12-19/meals/bolognese/reset']")!;
        Assert.Equal("/shopping/2026-12-19/meals/bolognese/reset", reset.GetAttribute("hx-post"));
        Assert.Equal("#shopping-list", reset.GetAttribute("hx-target"));
        Assert.Equal("Reset to who's eating", reset.QuerySelector("button")!.TextContent.Trim());
    }

    [Fact]
    public async Task Children_see_the_servings_but_cannot_change_them()
    {
        var root = await RenderAsync(isParent: false, typed: true);

        var row = root.QuerySelector(".shopping-meal[data-entry-id='bolognese']")!;
        Assert.Null(row.QuerySelector(".stepper"));
        Assert.Empty(row.QuerySelectorAll("form"));
        Assert.Equal("5 servings", row.QuerySelector(".shopping-meal__servings")!.TextContent.Trim());
    }
}
