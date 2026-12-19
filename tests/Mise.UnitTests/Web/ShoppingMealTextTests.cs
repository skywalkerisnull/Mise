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
    public void Feeds_says_how_many_and_who_from_whos_eating()
    {
        var people = PeopleTextTests.Household();
        var all = Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 4);
        all.ServingsNeeded = 4;
        all.EatingIds.AddRange(people.Select(p => p.Id));
        var some = Entry("b", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 6);
        some.ServingsNeeded = 2;
        some.ServingsFixed = true;
        some.EatingIds.Add("mum");
        some.EatingIds.Add("sam");
        var none = Entry("c", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 0);

        Assert.Equal("Feeds 4 · Everyone", ShoppingMealText.Feeds(all, people));
        Assert.Equal("Feeds 2 · Mum and Sam", ShoppingMealText.Feeds(some, people)); // who's eating, not the typed 6
        Assert.Equal("Feeds nobody · Nobody's eating", ShoppingMealText.Feeds(none, people));
        Assert.Equal("Feeds 4", ShoppingMealText.Feeds(all, [])); // no household: what it serves
    }

    [Fact]
    public void Leftovers_are_added_to_what_it_feeds()
    {
        var entry = Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 5);
        entry.Leftovers.Add(new LeftoversUse { EntryId = "l", Date = "2026-12-23", Servings = 3 });

        Assert.Equal("+3 for leftovers Wed", ShoppingMealText.Leftovers(entry));
        Assert.Equal("", ShoppingMealText.Leftovers(Entry("b", "2026-12-22", "Bolognese", MealKind.Recipe)));
    }

    [Fact]
    public void Typed_servings_show_only_when_they_differ_from_whos_eating()
    {
        // The bug's leftovers: servings typed (by a stray step) equal to what who's eating works out to aren't a change.
        var same = Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 1);
        same.ServingsNeeded = 1;
        same.ServingsFixed = true;
        var changed = Entry("b", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 6);
        changed.ServingsNeeded = 4;
        changed.ServingsFixed = true;
        var following = Entry("c", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 4);
        following.ServingsNeeded = 4;

        Assert.False(ShoppingMealText.ServingsChanged(same));
        Assert.True(ShoppingMealText.ServingsChanged(changed));
        Assert.False(ShoppingMealText.ServingsChanged(following));
        Assert.Equal("Cooking 6 serves (you changed this)", ShoppingMealText.Cooking(changed));
    }

    [Theory]
    [InlineData(0, "None")]
    [InlineData(1, "+1 portion")]
    [InlineData(4, "+4 portions")]
    public void Extra_for_the_freezer_reads_as_portions(int extra, string text) => Assert.Equal(text, ShoppingMealText.Freezer(extra));

    [Fact]
    public void Buying_for_is_feeds_plus_leftovers_plus_freezer()
    {
        Assert.Equal("Buying for 8 serves", ShoppingMealText.BuyingFor(Meal(Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe), 8)));
        Assert.Equal("Buying for 1 serve", ShoppingMealText.BuyingFor(Meal(Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe), 1)));
    }

    [Fact]
    public void A_freezer_cook_says_so_with_its_portions()
    {
        var bulk = Entry("a", "2026-12-22", "Lasagne", MealKind.Recipe, servings: 0);
        bulk.FreezerCook = true;
        bulk.ExtraToFreeze = 8;

        Assert.Equal("Freezer cook · 8 portions", ShoppingMealText.Feeds(bulk, PeopleTextTests.Household()));
        Assert.True(ShoppingMealText.Buys(Meal(bulk, 8)));
    }

    [Fact]
    public void A_recipe_meal_nobody_eats_buys_nothing()
    {
        Assert.Equal("Nothing to buy", ShoppingMealText.Adds(Meal(Entry("c", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 0), 0)));
        Assert.Equal("", ShoppingMealText.Adds(Meal(Entry("a", "2026-12-22", "Bolognese", MealKind.Recipe, servings: 5), 9)));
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
