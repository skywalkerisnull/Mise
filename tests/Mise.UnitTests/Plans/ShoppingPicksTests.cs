using Mise.Contracts.Recipes.V1;
using Mise.Server.Plans;
using Mise.Server.Web;

namespace Mise.UnitTests.Plans;

/// <summary>"Pick from these": the shopping list buys only the lines a meal uses.</summary>
public class ShoppingPicksTests
{
    private static Ingredient Line(string name, double grams, string group = "", bool byDefault = false) =>
        new() { Name = name, Quantity = grams, Unit = "g", PickGroup = group, PickedByDefault = byDefault };

    private static readonly Ingredient[] Roast =
    [
        Line("lamb leg", 1500),
        Line("pumpkin", 500, "Vegetables", true),
        Line("sweet potato", 400, "Vegetables", true),
        Line("parsnip", 300, "Vegetables", true),
        Line("carrot", 300, "Vegetables"),
        Line("beetroot", 200, "Vegetables"),
    ];

    private static IngredientPicks Picks(params string[] names)
    {
        var picks = new IngredientPicks();
        picks.Names.AddRange(names);
        return picks;
    }

    private static List<string> Keys(IngredientPicks? picks) =>
        [.. ShoppingListBuilder.Build([new("Roast lamb", 4, 4, Roast, "e-1", null, picks)]).Select(i => i.Key)];

    [Fact]
    public void With_no_picks_the_recipes_defaults_are_bought()
    {
        Assert.Equal(["lamb leg", "parsnip", "pumpkin", "sweet potato"], Keys(null));
    }

    [Fact]
    public void Only_the_picked_lines_of_a_group_are_bought_and_the_rest_always_are()
    {
        Assert.Equal(["beetroot", "lamb leg", "pumpkin"], Keys(Picks(" Pumpkin ", "BEETROOT")));
    }

    [Fact]
    public void Nothing_picked_buys_only_the_lines_outside_the_groups()
    {
        Assert.Equal(["lamb leg"], Keys(Picks()));
    }

    [Fact]
    public void Exactly_one_of_a_pick_one_group_is_bought_whatever_was_picked()
    {
        Ingredient[] curry = [Line("rice", 300), Line("chicken thighs", 750, "Chicken", true), Line("chicken breast", 750, "Chicken")];
        foreach (var line in curry.Skip(1)) line.PickOne = true;
        List<string> Bought(IngredientPicks? picks) => [.. ShoppingListBuilder.Build([new("Curry", 4, 4, curry, "e-1", null, picks)]).Select(i => i.Key)];

        Assert.Equal(["chicken thigh", "rice"], Bought(null));
        Assert.Equal(["chicken breast", "rice"], Bought(Picks("Chicken breast")));
        // Both ticked (no JavaScript to untick the usual): the change wins.
        Assert.Equal(["chicken breast", "rice"], Bought(Picks("chicken thighs", "chicken breast")));
        // Picks made before the recipe had the group still buy its usual.
        Assert.Equal(["chicken thigh", "rice"], Bought(Picks("pumpkin")));
        Assert.Equal(["chicken thigh", "rice"], Bought(Picks()));
    }

    [Fact]
    public void A_name_no_longer_in_the_recipe_is_ignored()
    {
        Assert.Equal(["carrot", "lamb leg"], Keys(Picks("carrot", "turnip")));
    }

    [Fact]
    public void A_recipe_without_groups_is_bought_whole_whatever_is_picked()
    {
        Ingredient[] plain = [Line("beef", 1000), Line("onion", 200, byDefault: false)];
        var items = ShoppingListBuilder.Build([new("Stew", 4, 4, plain, "e-2", null, Picks("nothing"))]);
        Assert.Equal(["beef", "onion"], items.Select(i => i.Key));
    }

    [Fact]
    public void Two_meals_of_one_recipe_buy_each_their_own_picks_and_add_up_the_shared_lines()
    {
        var items = ShoppingListBuilder.Build(
        [
            new("Roast lamb", 4, 4, Roast, "e-1", null, Picks("pumpkin")),
            new("Roast lamb", 4, 8, Roast, "e-2", null, Picks("pumpkin", "carrot")),
        ]);

        var pumpkin = Assert.Single(Assert.Single(items, i => i.Key == "pumpkin").Amounts);
        Assert.Equal((1.5, "kg"), (pumpkin.Quantity, pumpkin.Unit)); // 500 g + 500 g × 2
        Assert.Equal(["e-2"], Assert.Single(items, i => i.Key == "carrot").EntryIds);
        Assert.DoesNotContain(items, i => i.Key == "parsnip");
    }

    [Fact]
    public void The_picks_read_as_a_line_per_group()
    {
        Assert.Equal("Vegetables: Pumpkin, sweet potato, parsnip", PickText.Summary(Roast, null));
        Assert.Equal("Vegetables: Carrot, beetroot", PickText.Summary(Roast, Picks("beetroot", "carrot")));
        Assert.Equal("Vegetables: none", PickText.Summary(Roast, Picks()));
        Assert.Equal("", PickText.Summary([Line("beef", 1)], null));
    }
}
