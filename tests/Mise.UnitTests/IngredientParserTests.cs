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
    [InlineData("1/4 cup white sugar", 0.25, "cup", "white sugar", "")]
    [InlineData("¼ cup white sugar", 0.25, "cup", "white sugar", "")]
    [InlineData("1 1/4 cups white sugar", 1.25, "cup", "white sugar", "")]
    [InlineData("1 ¼ cups white sugar", 1.25, "cup", "white sugar", "")]
    // Recipe sites write fractions with the fraction slash (U+2044) or division slash (U+2215): "/4 cup white sugar" x 1 on the list.
    [InlineData("1\u20444 cup white sugar", 0.25, "cup", "white sugar", "")]
    [InlineData("1 1\u20444 cups white sugar", 1.25, "cup", "white sugar", "")]
    [InlineData("3\u22154 tsp salt", 0.75, "tsp", "salt", "")]
    // A fraction written in superscript and subscript digits: "¹⁄₄".
    [InlineData("\u00b9\u2044\u2084 cup white sugar", 0.25, "cup", "white sugar", "")]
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

    [Theory]
    [InlineData("1/2 - 2/3 cup milk (yoghurt or sour cream)", 0.5, "cup", "milk", "1/2–2/3; yoghurt or sour cream")]
    [InlineData("1 - 1 1/2 cups flour", 1, "cup", "flour", "1–1 1/2")]
    [InlineData("½-¾ cup sugar", 0.5, "cup", "sugar", "½–¾")]
    [InlineData("1/4 to 1/2 tsp chilli", 0.25, "tsp", "chilli", "1/4–1/2")]
    public void A_range_of_fractions_reads_both_ends(string line, double qty, string unit, string name, string note)
    {
        var i = IngredientParser.Parse(line);

        Assert.Equal(qty, i.Quantity, 3);
        Assert.Equal(unit, i.Unit);
        Assert.Equal(name, i.Name);
        Assert.Equal(note, i.Note);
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

public class IngredientPickGroupParsingTests
{
    private static IReadOnlyList<Mise.Contracts.Recipes.V1.Ingredient> Parse(string text) =>
        IngredientParser.ParseLines(Mise.Server.Web.RecipeForm.Lines(text));

    private const string RoastVeg = "1 kg lamb leg\nPick from Vegetables:\n500g pumpkin, cubed\n2 sweet potatoes\n? 2 carrots, chopped\n?beetroot\n\nsalt, to taste";

    [Fact]
    public void A_heading_starts_a_group_and_is_not_an_ingredient()
    {
        var lines = Parse(RoastVeg);

        Assert.Equal(["lamb leg", "pumpkin", "sweet potatoes", "carrots", "beetroot", "salt"], lines.Select(l => l.Name));
        Assert.Equal(["", "Vegetables", "Vegetables", "Vegetables", "Vegetables", ""], lines.Select(l => l.PickGroup));
    }

    [Fact]
    public void A_question_mark_offers_a_line_without_picking_it_by_default()
    {
        var lines = Parse(RoastVeg);

        Assert.Equal([false, true, true, false, false, false], lines.Select(l => l.PickedByDefault));
        var carrots = lines[3];
        Assert.Equal((2d, "", "carrots", "chopped", "2 carrots, chopped"), (carrots.Quantity, carrots.Unit, carrots.Name, carrots.Note, carrots.OriginalText));
        Assert.Equal(500, lines[1].Quantity);
        Assert.Equal("g", lines[1].Unit);
    }

    [Fact]
    public void A_blank_line_or_another_heading_ends_a_group()
    {
        var lines = Parse("PICK FROM greens:\nspinach\n\nrice\npick from  Sauces :\n? satay\nnam jim");

        Assert.Equal(["greens", "", "Sauces", "Sauces"], lines.Select(l => l.PickGroup));
        Assert.Equal([true, false, false, true], lines.Select(l => l.PickedByDefault));
    }

    [Fact]
    public void A_group_named_twice_takes_its_first_spelling()
    {
        var lines = Parse("Pick from Veg:\npeas\n\nrice\n\npick from VEG:\ncorn");

        Assert.Equal(["Veg", "", "Veg"], lines.Select(l => l.PickGroup));
    }

    [Theory]
    [InlineData("? 2 carrots")]
    [InlineData("Pick from the garden: 2 tomatoes")]
    [InlineData("Pick from:")]
    public void Outside_a_heading_lines_read_as_before(string line)
    {
        var parsed = Assert.Single(IngredientParser.ParseLines([line]));

        Assert.Equal(IngredientParser.Parse(line).ToString(), parsed.ToString());
        Assert.Equal("", parsed.PickGroup);
        Assert.False(parsed.PickedByDefault);
    }

    [Fact]
    public void Ordinary_lines_parse_exactly_as_they_did()
    {
        string[] lines = ["2 cups plain flour, sifted", "", "200g butter", "  ", "salt, to taste"];

        Assert.Equal(lines.Where(l => l.Trim().Length > 0).Select(l => IngredientParser.Parse(l).ToString()),
            IngredientParser.ParseLines(lines).Select(i => i.ToString()));
    }

    [Fact]
    public void The_edit_form_writes_groups_back_so_saving_unchanged_changes_nothing()
    {
        var recipe = new Mise.Contracts.Recipes.V1.Recipe { Title = "Roast" };
        recipe.Ingredients.AddRange(Parse(RoastVeg));

        var text = Mise.Server.Web.RecipeForm.From(recipe).IngredientsText;

        Assert.Equal("1 kg lamb leg\n\nPick from Vegetables:\n500g pumpkin, cubed\n2 sweet potatoes\n? 2 carrots, chopped\n? beetroot\n\nsalt, to taste", text);
        Assert.Equal(recipe.Ingredients.Select(i => i.ToString()), Parse(text).Select(i => i.ToString()));
    }

    [Fact]
    public void A_group_split_up_in_the_recipe_comes_back_together_where_it_first_appears()
    {
        Mise.Contracts.Recipes.V1.Ingredient I(string name, string group = "", bool picked = true) =>
            new() { Name = name, OriginalText = name, PickGroup = group, PickedByDefault = group.Length > 0 && picked };

        var text = IngredientParser.ToText([I("rice"), I("peas", "Veg"), I("chicken"), I("corn", "Veg", picked: false), I("Satay", "Sauce")]);

        Assert.Equal("rice\n\nPick from Veg:\npeas\n? corn\n\nchicken\n\nPick from Sauce:\nSatay", text);
        Assert.Equal(["rice", "peas", "corn", "chicken", "Satay"], Parse(text).Select(i => i.Name));
        Assert.Equal(["", "Veg", "Veg", "", "Sauce"], Parse(text).Select(i => i.PickGroup));
    }

    [Fact]
    public void A_recipe_without_groups_writes_back_one_line_each()
    {
        var recipe = new Mise.Contracts.Recipes.V1.Recipe();
        recipe.Ingredients.AddRange(Parse("2 eggs\n\n\n1 cup milk"));

        Assert.Equal("2 eggs\n1 cup milk", Mise.Server.Web.RecipeForm.From(recipe).IngredientsText);
    }
}
