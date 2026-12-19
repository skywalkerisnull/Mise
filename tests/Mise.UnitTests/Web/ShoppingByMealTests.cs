using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Web;

public class ShoppingByMealTests
{
    private static ShoppingItem Item(string name, params (string Entry, double Grams)[] shares)
    {
        var item = new ShoppingItem { Key = name, Name = name };
        item.Amounts.Add(new Amount { Quantity = shares.Sum(s => s.Grams), Unit = "g" });
        foreach (var (entry, grams) in shares)
        {
            item.EntryIds.Add(entry);
            var share = new ShoppingItemShare { EntryId = entry };
            share.Amounts.Add(new Amount { Quantity = grams, Unit = "g" });
            item.Shares.Add(share);
        }

        return item;
    }

    private static readonly IReadOnlyList<ShoppingMeal> Meals =
    [
        new() { Entry = Entry("curry", "2026-12-19", "Beef curry", MealKind.Recipe), ServingsToBuy = 8 },
        new() { Entry = Entry("pizza", "2026-12-20", "Rosso's Pizza", MealKind.Takeaway) },
        new() { Entry = Entry("stew", "2026-12-21", "Beef stew", MealKind.Recipe), ServingsToBuy = 4 },
        new() { Entry = Entry("toast", "2026-12-22", "Cheese toast", MealKind.Recipe, slot: MealSlot.Lunch), ServingsToBuy = 2 },
    ];

    [Fact]
    public void Each_buying_meal_gets_a_group_in_day_order_with_its_share_and_the_other_meals()
    {
        var beef = Item("beef", ("curry", 800), ("stew", 400));
        var rice = Item("rice", ("curry", 300));
        var cheese = Item("cheese", ("toast", 50));

        var groups = ShoppingByMeal.Groups([beef, cheese, rice], Meals);

        Assert.Equal(["curry", "stew", "toast"], groups.Select(g => g.Dish.Entry.Id));
        Assert.Equal("Sat 19 · Dinner · Beef curry · Buying for 8", groups[0].Heading);
        Assert.Equal("Tue 22 · Lunch · Cheese toast · Buying for 2", groups[2].Heading);
        Assert.Equal(["beef", "rice"], groups[0].Rows.Select(r => r.Item.Name));
        Assert.Equal(("800 g", "also in Mon dinner"), (groups[0].Rows[0].Amount, groups[0].Rows[0].AlsoIn));
        Assert.Equal(("400 g", "also in Sat dinner"), (groups[1].Rows[0].Amount, groups[1].Rows[0].AlsoIn));
        Assert.Equal(("300 g", ""), (groups[0].Rows[1].Amount, groups[0].Rows[1].AlsoIn));
    }

    [Fact]
    public void Ticked_items_stay_in_their_meal_after_the_ones_to_buy_and_unanswered_checks_are_left_out()
    {
        var beef = Item("beef", ("curry", 800));
        beef.Checked = true;
        var onion = Item("onion", ("curry", 100));
        var salt = Item("salt", ("curry", 5));
        salt.Check = ShoppingItemCheck.Staple;
        var oil = Item("oil", ("curry", 20));
        oil.Check = ShoppingItemCheck.OnHand;
        oil.Answered = true;
        oil.Checked = false;

        var group = Assert.Single(ShoppingByMeal.Groups([beef, oil, onion, salt], Meals));

        Assert.Equal(["oil", "onion", "beef"], group.Rows.Select(r => r.Item.Name));
        Assert.Equal(2, group.ToBuy);
    }

    private static ShoppingMeal Curry(string id, string date, int serves, MealSlot slot = MealSlot.Dinner)
    {
        var entry = Entry(id, date, "Beef curry", MealKind.Recipe, slot: slot);
        entry.RecipeId = "r-curry";
        return new ShoppingMeal { Entry = entry, ServingsToBuy = serves };
    }

    [Fact]
    public void A_dish_on_two_days_is_one_group_with_both_days_and_its_shares_added_up()
    {
        var beef = Item("beef", ("sat", 800), ("mon", 400), ("stew", 100));
        var stew = new ShoppingMeal { Entry = Entry("stew", "2026-12-22", "Beef stew", MealKind.Recipe), ServingsToBuy = 4 };

        var groups = ShoppingByMeal.Groups([beef], [Curry("sat", "2026-12-19", 2), Curry("mon", "2026-12-21", 1), stew]);

        Assert.Equal(["Sat 19 and Mon 21 · Dinner · Beef curry · Buying for 3", "Tue 22 · Dinner · Beef stew · Buying for 4"], groups.Select(g => g.Heading));
        var row = Assert.Single(groups[0].Rows);
        Assert.Equal(("1.2 kg", "also in Tue dinner"), (row.Amount, row.AlsoIn));
    }

    [Fact]
    public void The_freezer_extra_is_the_dishes_and_a_step_lands_on_one_of_its_days()
    {
        var (sat, mon, bulk) = (Curry("sat", "2026-12-19", 2), Curry("mon", "2026-12-21", 2), Curry("bulk", "2026-12-22", 0));
        ShoppingDish Dish(params ShoppingMeal[] meals) => Assert.Single(ShoppingDish.From(meals));

        Assert.Equal((0, "sat", null), (Dish(sat, mon).ExtraToFreeze, Dish(sat, mon).FreezeTarget(1)!.Id, Dish(sat, mon).FreezeTarget(-1)?.Id));

        mon.Entry.ExtraToFreeze = 2;
        Assert.Equal((2, "mon", "mon"), (Dish(sat, mon).ExtraToFreeze, Dish(sat, mon).FreezeTarget(1)!.Id, Dish(sat, mon).FreezeTarget(-1)!.Id));

        // A cooked meal's extra is already frozen.
        mon.Entry.Cooked = true;
        Assert.Equal((0, "sat", null), (Dish(sat, mon).ExtraToFreeze, Dish(sat, mon).FreezeTarget(1)!.Id, Dish(sat, mon).FreezeTarget(-1)?.Id));

        // A meal cooked just for the freezer keeps a portion.
        bulk.Entry.FreezerCook = true;
        bulk.Entry.ExtraToFreeze = 1;
        Assert.Equal((1, 1, null), (Dish(sat, bulk).ExtraToFreeze, Dish(sat, bulk).MinToFreeze, Dish(sat, bulk).FreezeTarget(-1)?.Id));
    }

    [Fact]
    public void Leftovers_join_the_dish_they_are_made_from()
    {
        var leftovers = Entry("left", "2026-12-20", "Beef curry", MealKind.Leftovers, slot: MealSlot.Lunch);
        leftovers.LeftoversOfEntryId = "sat";
        var other = Entry("other", "2026-12-21", "Roast", MealKind.Leftovers);
        other.LeftoversOfEntryId = "last-week";

        var dishes = ShoppingDish.From([Curry("sat", "2026-12-19", 4), new() { Entry = leftovers }, new() { Entry = other }]);

        Assert.Equal(["Sat 19 dinner and Sun 20 lunch (leftovers)", "Mon 21 · Dinner"], dishes.Select(d => d.When));
        Assert.Equal(["Sat 19", "Sun 20 lunch · leftovers"], dishes[0].Badges);
        Assert.Equal(["Mon 21"], dishes[1].Badges);
        Assert.Equal(("sat", 4), (dishes[0].Entry.Id, dishes[0].ServingsToBuy));
    }

    [Theory]
    [InlineData("meal", null, ShoppingView.Meal)]
    [InlineData("all", "meal", ShoppingView.All)]
    [InlineData(null, "meal", ShoppingView.Meal)]
    [InlineData("nonsense", null, ShoppingView.All)]
    [InlineData(null, null, ShoppingView.All)]
    public void The_view_comes_from_the_query_then_the_cookie_then_all_items(string? query, string? cookie, ShoppingView view) =>
        Assert.Equal(view, ShoppingByMeal.ViewFrom(query, cookie));
}
