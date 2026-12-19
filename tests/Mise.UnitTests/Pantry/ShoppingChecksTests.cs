using Mise.Contracts.Plans.V1;
using Mise.Server.Pantry;

namespace Mise.UnitTests.Pantry;

public class ShoppingChecksTests
{
    private static readonly ShoppingChecks Checks = new(
        onHand: [("olive oil", "Pantry"), ("parmesan", "Fridge"), ("basil", "Garden")],
        outOfSeason: ["zucchini"],
        staples: PantryStaples.Default);

    [Theory]
    [InlineData("olive oil", ShoppingItemCheck.OnHand, "Pantry")]
    [InlineData("grated parmesan", ShoppingItemCheck.OnHand, "Fridge")]
    [InlineData("basil leaves", ShoppingItemCheck.OnHand, "Garden")]
    [InlineData("zucchinis", ShoppingItemCheck.GardenOutOfSeason, "")]
    [InlineData("beef mince", ShoppingItemCheck.Unspecified, "")]
    public void On_hand_and_out_of_season_garden_come_from_the_pantry_list(string item, ShoppingItemCheck check, string where) =>
        Assert.Equal((check, where), Checks.Classify(item));

    [Theory]
    [InlineData("salt")]
    [InlineData("sea salt flakes")]
    [InlineData("cracked black pepper")]
    [InlineData("vegetable oil")]
    [InlineData("plain flour")]
    [InlineData("brown sugar")]
    [InlineData("unsalted butter")]
    [InlineData("garlic cloves, crushed")]
    [InlineData("soy sauce")]
    [InlineData("chicken stock")]
    [InlineData("ground cumin")]
    [InlineData("dried oregano")]
    [InlineData("basmati rice")]
    [InlineData("spaghetti")]
    [InlineData("pasta")]
    public void Usual_pantry_staples_are_asked_about(string item) =>
        Assert.Equal((ShoppingItemCheck.Staple, ""), Checks.Classify(item));

    [Theory]
    [InlineData("red pepper")]
    [InlineData("peanut butter")]
    [InlineData("butter beans")]
    [InlineData("rice noodles")]
    [InlineData("pasta sauce")]
    [InlineData("chicken thighs")]
    public void Look_alikes_that_are_bought_are_not_staples(string item) =>
        Assert.Equal((ShoppingItemCheck.Unspecified, ""), Checks.Classify(item));

    [Fact]
    public void Being_on_hand_wins_over_being_a_staple()
    {
        Assert.Equal((ShoppingItemCheck.OnHand, "Pantry"), Checks.Classify("extra virgin olive oil"));
    }

    [Fact]
    public void The_staples_are_data_with_every_kind_the_household_asked_for()
    {
        foreach (var name in new[] { "salt", "pepper", "olive oil", "oil", "flour", "sugar", "butter", "garlic", "soy sauce", "stock", "rice", "pasta" })
        {
            Assert.True(PantryStaples.Default.Covers(name), name);
        }
    }
}
