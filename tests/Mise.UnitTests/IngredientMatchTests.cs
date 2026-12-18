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
}
