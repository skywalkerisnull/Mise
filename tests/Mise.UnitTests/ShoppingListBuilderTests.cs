using Mise.Contracts.Recipes.V1;
using Mise.Server.Plans;
using Mise.Server.Recipes;

namespace Mise.UnitTests;

public class ShoppingListBuilderTests
{
    private static ShoppingListBuilder.PlannedRecipe Recipe(string title, int servings, int planned, params string[] lines) =>
        new(title, servings, planned, IngredientParser.ParseLines(lines));

    [Fact]
    public void Like_ingredients_combine_and_scale_to_planned_servings()
    {
        var items = ShoppingListBuilder.Build(
        [
            Recipe("Pie", 4, 8, "200g butter", "2 onions"),
            Recipe("Cake", 4, 4, "100 g Butter", "1 onion, diced"),
        ]);

        var butter = Assert.Single(items, i => i.Key == "butter");
        Assert.Equal(500, Assert.Single(butter.Amounts).Quantity, 3); // 200 × 2 + 100
        Assert.Equal("g", butter.Amounts[0].Unit);
        Assert.Equal(["Cake", "Pie"], butter.RecipeTitles);

        var onion = Assert.Single(items, i => i.Key == "onion");
        Assert.Equal(5, Assert.Single(onion.Amounts).Quantity, 3); // 2 × 2 + 1
    }

    [Fact]
    public void Each_item_names_the_meals_that_use_it_in_meal_order()
    {
        var items = ShoppingListBuilder.Build(
        [
            new("Pie", 4, 4, IngredientParser.ParseLines(["200g butter", "2 onions"]), "e-pie"),
            new("Cake", 4, 4, IngredientParser.ParseLines(["100 g butter"]), "e-cake"),
            new("Pie", 4, 2, IngredientParser.ParseLines(["200g butter"]), "e-pie-2"),
        ]);

        Assert.Equal(["e-pie", "e-cake", "e-pie-2"], Assert.Single(items, i => i.Key == "butter").EntryIds);
        Assert.Equal(["e-pie"], Assert.Single(items, i => i.Key == "onion").EntryIds);
    }

    [Fact]
    public void Metric_units_merge_and_large_totals_move_up_a_unit()
    {
        var items = ShoppingListBuilder.Build(
        [
            Recipe("Stew", 4, 4, "750 ml stock", "1 kg beef"),
            Recipe("Soup", 4, 4, "0.5 l stock", "500 g beef"),
        ]);

        var stock = Assert.Single(items, i => i.Key == "stock");
        Assert.Equal(1.25, stock.Amounts.Single().Quantity, 3);
        Assert.Equal("l", stock.Amounts.Single().Unit);
        var beef = Assert.Single(items, i => i.Key == "beef");
        Assert.Equal(1.5, beef.Amounts.Single().Quantity, 3);
        Assert.Equal("kg", beef.Amounts.Single().Unit);
    }

    [Fact]
    public void Units_that_cannot_merge_are_listed_side_by_side()
    {
        var items = ShoppingListBuilder.Build([Recipe("A", 4, 4, "100 g sugar"), Recipe("B", 4, 4, "2 tbsp sugar")]);

        var sugar = Assert.Single(items);
        Assert.Equal(["g", "tbsp"], sugar.Amounts.Select(a => a.Unit));
    }

    [Fact]
    public void Ingredients_without_a_quantity_are_flagged_not_dropped()
    {
        var items = ShoppingListBuilder.Build([Recipe("A", 4, 4, "salt, to taste"), Recipe("B", 4, 4, "1 tsp salt")]);

        var salt = Assert.Single(items);
        Assert.True(salt.HasUnquantified);
        Assert.Equal(1, salt.Amounts.Single().Quantity, 3);
    }

    [Theory]
    [InlineData("Tomatoes", "tomato")]
    [InlineData("cherries", "cherry")]
    [InlineData("eggs", "egg")]
    [InlineData("Plain  Flour", "plain flour")]
    [InlineData("couscous", "couscous")]
    [InlineData("molasses", "molasses")]
    [InlineData("peaches", "peach")]
    public void Keys_normalise_case_spacing_and_plurals(string name, string key) =>
        Assert.Equal(key, ShoppingListBuilder.Key(name));

    [Fact]
    public void Each_meals_share_is_its_recipe_at_that_meals_servings_and_the_shares_add_up()
    {
        var items = ShoppingListBuilder.Build(
        [
            new("Pie", 4, 8, IngredientParser.ParseLines(["200g butter", "salt"]), "e-pie"),
            new("Cake", 4, 4, IngredientParser.ParseLines(["100 g butter", "1 tsp salt"]), "e-cake"),
            new("Pie", 4, 2, IngredientParser.ParseLines(["1.2 kg butter"]), "e-pie-2"),
        ]);

        var butter = Assert.Single(items, i => i.Key == "butter");
        Assert.Equal(["e-pie", "e-cake", "e-pie-2"], butter.Shares.Select(s => s.EntryId));
        Assert.Equal([400d, 100d, 600d], butter.Shares.Select(s => Assert.Single(s.Amounts).Quantity));
        Assert.All(butter.Shares, s => Assert.Equal("g", s.Amounts[0].Unit));
        Assert.Equal(1.1, Assert.Single(butter.Amounts).Quantity, 3); // 1100 g, shown in kg

        var salt = Assert.Single(items, i => i.Key == "salt");
        Assert.True(salt.Shares[0].HasUnquantified);
        Assert.Empty(salt.Shares[0].Amounts);
        Assert.Equal(1, Assert.Single(salt.Shares[1].Amounts).Quantity, 3);
    }

    [Fact]
    public void The_same_meal_using_an_ingredient_twice_has_one_share()
    {
        var items = ShoppingListBuilder.Build([new("Pie", 4, 4, IngredientParser.ParseLines(["100g butter", "50 g butter"]), "e-pie")]);

        var share = Assert.Single(Assert.Single(items).Shares);
        Assert.Equal(150, Assert.Single(share.Amounts).Quantity, 3);
    }
}
