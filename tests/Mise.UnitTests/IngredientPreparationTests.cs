using Mise.Server.Recipes;

namespace Mise.UnitTests;

/// <summary>"Chopped almonds" is almonds, chopped; what's bought in that form keeps its name.</summary>
public class IngredientPreparationTests
{
    [Theory]
    [InlineData("1/3 cup chopped almonds", "almonds", "chopped")]
    [InlineData("2 tbsp chopped PISTACHIOS", "PISTACHIOS", "chopped")]
    [InlineData("250 g chopped pitted dates (2 1/2 cups)", "pitted dates", "chopped; 2 1/2 cups")]
    [InlineData("80 g pitted chopped green olives", "pitted green olives", "chopped")]
    [InlineData("210 g Dark Chocolate 70% Finely Chopped (Cadbury)", "Dark Chocolate 70%", "finely chopped; Cadbury")]
    [InlineData("1 thinly sliced lemon", "lemon", "thinly sliced")]
    [InlineData("500 grams Mushrooms sliced", "Mushrooms", "sliced")]
    [InlineData("1-2 egg whites stiffly beaten", "egg whites", "1–2; stiffly beaten")]
    [InlineData("2 teaspoons minced garlic", "garlic", "minced")]
    [InlineData("3 cm peeled fresh ginger", "cm fresh ginger", "peeled")]
    [InlineData("Melted butter for greasing", "butter", "melted, for greasing")]
    [InlineData("1/4 cup Coconut for topping", "Coconut", "for topping")]
    [InlineData("to taste salt", "salt", "to taste")]
    [InlineData("2 teaspoons grated lemon rind", "lemon rind", "grated")]
    [InlineData("1 onion, finely diced", "onion", "finely diced")]
    public void What_the_cook_does_to_it_goes_in_the_note(string line, string name, string note)
    {
        var read = IngredientParser.Parse(line);
        Assert.Equal((name, note), (read.Name, read.Note));
        Assert.Equal(line, read.OriginalText);
    }

    [Theory]
    [InlineData("1 tsp ground cumin", "ground cumin")]
    [InlineData("1 cup shredded coconut", "shredded coconut")]
    [InlineData("1/4 cup sliced almonds", "sliced almonds")]
    [InlineData("1 cup roasted peanuts", "roasted peanuts")]
    [InlineData("400 g can chopped tomatoes", "can chopped tomatoes")]
    [InlineData("1 can chopped tomatoes", "chopped tomatoes")]
    [InlineData("800 g canned diced tomatoes", "canned diced tomatoes")]
    [InlineData("500 g diced beef", "diced beef")]
    [InlineData("500 g minced beef", "minced beef")]
    [InlineData("400 g crushed tomatoes", "crushed tomatoes")]
    [InlineData("500 g peeled prawns", "peeled prawns")]
    [InlineData("1 cup chopped or sliced almonds", "chopped or sliced almonds")]
    [InlineData("1 cup almonds chopped or sliced", "almonds chopped or sliced")]
    [InlineData("chopped", "chopped")]
    public void A_form_its_bought_in_stays_in_the_name(string line, string name) => Assert.Equal(name, IngredientParser.Parse(line).Name);
}
