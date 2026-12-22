using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class FoodTextTests
{
    // "What can we make?" lists what a recipe also needs as written in each recipe: show them all alike.
    [Theory]
    [InlineData("Parmesan Cheese", "Parmesan cheese")]
    [InlineData("pine nuts", "Pine nuts")]
    [InlineData("Pine nuts", "Pine nuts")]
    [InlineData("garlic", "Garlic")]
    [InlineData("BBQ sauce", "BBQ sauce")]
    [InlineData("Extra Virgin Olive Oil", "Extra virgin olive oil")]
    [InlineData("  basil ", "Basil")]
    [InlineData("", "")]
    public void A_food_reads_in_sentence_case(string name, string expected) => Assert.Equal(expected, FoodText.Name(name));
}
