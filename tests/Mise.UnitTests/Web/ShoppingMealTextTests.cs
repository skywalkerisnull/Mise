using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Web;

/// <summary>The shopping page's "This week's meals" copy, with the sample household (Mum, Dad, Ella, Sam).</summary>
public class ShoppingMealTextTests
{
    private static ShoppingMeal Meal(MealEntry entry, int toBuy) => new() { Entry = entry, ServingsToBuy = toBuy };

    [Fact]
    public void When_is_the_short_day_and_the_slot() =>
        Assert.Equal(("Tue 22 · Dinner", "Sun 20 · Breakfast"),
            (ShoppingMealText.When(Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe)),
             ShoppingMealText.When(Entry("b", "2026-12-20", "Pancakes", MealKind.Recipe, slot: MealSlot.Breakfast))));

    [Fact]
    public void Eating_names_who_or_everyone_or_nobody()
    {
        var people = PeopleTextTests.Household();
        var some = Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe);
        some.EatingIds.Add("mum");
        some.EatingIds.Add("sam");
        var all = Entry("b", "2026-12-22", "Bolognese", MealKind.Recipe);
        all.EatingIds.AddRange(people.Select(p => p.Id));
        var none = Entry("c", "2026-12-22", "Bolognese", MealKind.Recipe);

        Assert.Equal("Mum and Sam", ShoppingMealText.Eating(some, people));
        Assert.Equal("Everyone", ShoppingMealText.Eating(all, people));
        Assert.Equal("Nobody's eating", ShoppingMealText.Eating(none, people));
        Assert.Equal("", ShoppingMealText.Eating(none, []));
    }

    [Fact]
    public void A_recipe_meal_says_what_it_buys_for_beyond_its_servings()
    {
        var plain = Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 5);
        var extra = Entry("b", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 5);
        extra.ExtraToFreeze = 4;
        extra.Leftovers.Add(new LeftoversUse { EntryId = "l", Date = "2026-12-23", Servings = 3 });

        Assert.Equal("", ShoppingMealText.Adds(Meal(plain, 5)));
        Assert.Equal("+4 to freeze · +3 for leftovers Wed", ShoppingMealText.Adds(Meal(extra, 12)));
        Assert.Equal("Nothing to buy", ShoppingMealText.Adds(Meal(Entry("c", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 0), 0)));
    }

    [Fact]
    public void Meals_that_buy_nothing_say_why()
    {
        var rolls = Entry("rolls", "2026-12-21", "Leftovers: Roast", MealKind.Leftovers);
        rolls.LeftoversSourceDate = "2026-12-20";

        Assert.Equal("Nothing to buy: it's in the freezer", ShoppingMealText.Adds(Meal(Entry("s", "2026-12-23", "Soup", MealKind.Freezer), 0)));
        Assert.Equal("Nothing to buy: takeaway", ShoppingMealText.Adds(Meal(Entry("p", "2026-12-19", "Pizza", MealKind.Takeaway), 0)));
        Assert.Equal("Bought with Sunday's meal", ShoppingMealText.Adds(Meal(rolls, 0)));
    }

    [Fact]
    public void To_buy_counts_the_unticked_items_a_meal_uses()
    {
        var items = new[] { Item("a", false, "m1"), Item("b", true, "m1"), Item("c", false, "m1", "m2"), Item("d", false, "m2") };

        Assert.Equal("2 to buy", ShoppingMealText.ToBuy("m1", items));
        Assert.Equal("Nothing left to buy", ShoppingMealText.ToBuy("m3", items));
        Assert.Equal("1 to buy", ShoppingMealText.ToBuy("m1", items.Take(2).ToArray()));
    }

    private static ShoppingItem Item(string key, bool ticked, params string[] entries)
    {
        var item = new ShoppingItem { Key = key, Name = key, Checked = ticked };
        item.EntryIds.AddRange(entries);
        return item;
    }
}
