using Mise.Server.Pantry;

namespace Mise.UnitTests;

public class IngredientMatchTests
{
    [Theory]
    [InlineData("zucchinis", "zucchini", true)]
    [InlineData("zucchini", "large zucchini, grated", true)]
    [InlineData("Zucchini", "Zucchinis", true)]
    [InlineData("cherry tomatoes", "punnet cherry tomato", true)]
    [InlineData("tomato", "cherry tomatoes", true)]
    [InlineData("cherry tomatoes", "tomatoes", false)]
    [InlineData("salt", "salted butter", false)]
    [InlineData("egg", "eggplant", false)]
    [InlineData("chicken", "chicken thigh fillets", true)]
    [InlineData("", "anything", false)]
    public void Matches_whole_words_ignoring_case_and_plurals(string have, string ingredient, bool expected) =>
        Assert.Equal(expected, IngredientMatch.Matches(have, ingredient));

    // What we have may name the form it's kept in ("garlic cloves"): a recipe asking for the food itself still uses it.
    [Theory]
    [InlineData("garlic cloves", "garlic", true)]
    [InlineData("Garlic cloves", "Garlic", true)]
    [InlineData("garlic", "garlic cloves", true)]
    [InlineData("garlic bulb", "crushed garlic", true)]
    [InlineData("basil leaves", "fresh basil", true)]
    [InlineData("bacon rashers", "bacon", true)]
    [InlineData("celery stalks", "celery", true)]
    // Only a form word is let go: anything else in what we have still has to be in the recipe.
    [InlineData("garlic bread", "garlic", false)]
    [InlineData("garlic butter", "garlic", false)]
    [InlineData("cloves", "garlic", false)]
    [InlineData("cloves", "ground cloves", true)]
    [InlineData("chicken fillets", "chicken thighs", false)]
    public void What_we_have_may_name_its_form(string have, string ingredient, bool expected) =>
        Assert.Equal(expected, IngredientMatch.Matches(have, ingredient));
}
