using Mise.Server.Recipes;

namespace Mise.UnitTests;

public class IngredientParserTests
{
    [Theory]
    [InlineData("2 cups plain flour, sifted", 2, "cup", "plain flour", "sifted")]
    [InlineData("200g butter", 200, "g", "butter", "")]
    [InlineData("1/2 tsp salt", 0.5, "tsp", "salt", "")]
    [InlineData("2 1/2 tbsp olive oil", 2.5, "tbsp", "olive oil", "")]
    [InlineData("1½ cups milk", 1.5, "cup", "milk", "")]
    [InlineData("½ onion, finely diced", 0.5, "", "onion", "finely diced")]
    [InlineData("3 eggs", 3, "", "eggs", "")]
    [InlineData("1.5 kg chicken thighs", 1.5, "kg", "chicken thighs", "")]
    [InlineData("500 ml chicken stock", 500, "ml", "chicken stock", "")]
    [InlineData("2 cloves garlic, crushed", 2, "clove", "garlic", "crushed")]
    [InlineData("1 tin of tomatoes", 1, "can", "tomatoes", "")]
    [InlineData("4 Tablespoons sugar", 4, "tbsp", "sugar", "")]
    public void Parses_quantity_unit_name_and_note(string line, double qty, string unit, string name, string note)
    {
        var i = IngredientParser.Parse(line);

        Assert.True(i.HasQuantity);
        Assert.Equal(qty, i.Quantity, 3);
        Assert.Equal(unit, i.Unit);
        Assert.Equal(name, i.Name);
        Assert.Equal(note, i.Note);
        Assert.Equal(line, i.OriginalText);
    }

    [Theory]
    [InlineData("salt, to taste", "salt", "to taste")]
    [InlineData("Fresh basil (to serve)", "Fresh basil", "to serve")]
    [InlineData("olive oil", "olive oil", "")]
    public void Lines_without_an_amount_keep_name_and_note(string line, string name, string note)
    {
        var i = IngredientParser.Parse(line);

        Assert.False(i.HasQuantity);
        Assert.Equal("", i.Unit);
        Assert.Equal(name, i.Name);
        Assert.Equal(note, i.Note);
    }

    [Fact]
    public void A_range_takes_the_lower_bound_and_notes_the_range()
    {
        var i = IngredientParser.Parse("1-2 tbsp chilli flakes");

        Assert.Equal(1, i.Quantity, 3);
        Assert.Equal("tbsp", i.Unit);
        Assert.Equal("chilli flakes", i.Name);
        Assert.Equal("1–2", i.Note);
    }

    [Fact]
    public void Words_starting_with_to_are_not_mistaken_for_a_range()
    {
        var i = IngredientParser.Parse("2 tomatoes, chopped");

        Assert.Equal(2, i.Quantity, 3);
        Assert.Equal("tomatoes", i.Name);
        Assert.Equal("chopped", i.Note);
    }

    [Fact]
    public void Blank_lines_are_skipped()
    {
        var parsed = IngredientParser.ParseLines(["1 egg", "", "   ", "milk"]);

        Assert.Equal(["egg", "milk"], parsed.Select(p => p.Name));
    }

    [Fact]
    public void Bullets_are_stripped_but_the_original_is_kept()
    {
        var i = IngredientParser.Parse("- 1 cup rice");

        Assert.Equal("rice", i.Name);
        Assert.Equal("- 1 cup rice", i.OriginalText);
    }
}
