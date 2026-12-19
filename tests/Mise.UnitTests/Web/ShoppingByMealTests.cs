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

        Assert.Equal(["curry", "stew", "toast"], groups.Select(g => g.Meal.Entry.Id));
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

    [Theory]
    [InlineData("meal", null, ShoppingView.Meal)]
    [InlineData("all", "meal", ShoppingView.All)]
    [InlineData(null, "meal", ShoppingView.Meal)]
    [InlineData("nonsense", null, ShoppingView.All)]
    [InlineData(null, null, ShoppingView.All)]
    public void The_view_comes_from_the_query_then_the_cookie_then_all_items(string? query, string? cookie, ShoppingView view) =>
        Assert.Equal(view, ShoppingByMeal.ViewFrom(query, cookie));
}
