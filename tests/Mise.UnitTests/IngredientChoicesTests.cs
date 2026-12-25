using Mise.Server.Recipes;

namespace Mise.UnitTests;

/// <summary>"Chicken thighs or breast": lines that are one thing or another, offered as a "Pick one from" group.</summary>
public class IngredientChoicesTests
{
    [Theory]
    [InlineData("750 g chicken thighs or breast, diced", "750 g chicken thighs, diced|750 g chicken breast, diced")]
    [InlineData("4 chicken thighs or breasts", "4 chicken thighs|4 chicken breasts")]
    [InlineData("680 ml coconut cream/milk (2 x 340ml cans)", "680 ml coconut cream (2 x 340ml cans)|680 ml coconut milk (2 x 340ml cans)")]
    [InlineData("1/2 cup grated tasty or parmesan cheese", "1/2 cup grated tasty cheese|1/2 cup grated parmesan cheese")]
    [InlineData("1 tsp vanilla extract or essence", "1 tsp vanilla extract|1 tsp vanilla essence")]
    [InlineData("3 tablespoons palm sugar or brown sugar", "3 tablespoons palm sugar|3 tablespoons brown sugar")]
    [InlineData("2 teaspoons cocoa or carob", "2 teaspoons cocoa|2 teaspoons carob")]
    [InlineData("2 lemons OR 3 oranges (juiced)", "2 lemons (juiced)|3 oranges (juiced)")]
    [InlineData("400 ml coconut milk (or cream)", "400 ml coconut milk|400 ml coconut cream")]
    [InlineData("500 g small potatoes, cubed (or sweet potato)", "500 g small potatoes, cubed|500 g sweet potato, cubed")]
    [InlineData("40 g sugar (brown or white)", "40 g brown sugar|40 g white sugar")]
    [InlineData("1/2 cup almonds or grilled/crystallized ginger", "1/2 cup almonds|1/2 cup grilled ginger|1/2 cup crystallized ginger")]
    [InlineData("2 cups powdered milk or whey protein", "2 cups powdered milk|2 cups whey protein")]
    [InlineData("1 onion, or 3 shallots", "1 onion|3 shallots")]
    [InlineData("4 passionfruit or strawberries or cherries", "4 passionfruit|4 strawberries|4 cherries")]
    public void One_thing_or_another_is_offered_as_a_choice(string line, string options) =>
        Assert.Equal(options.Split('|'), IngredientChoices.Of(line)!.Options);

    [Theory]
    [InlineData("2 cups plain flour, sifted")]
    [InlineData("40 grams Parmesan Cheese (Shredded or grated)")]
    [InlineData("4 rashers bacon (chopped/diced)")]
    [InlineData("0.5 tsp saffron powder (or 6 threads)")]
    [InlineData("180 ml water (approximately 3/4 cup)")]
    [InlineData("1 tsp salt, or to taste")]
    [InlineData("4 dates, mashed or blended with coconut milk (optional)")]
    [InlineData("OR Arrowroot")]
    [InlineData("OR Arrowroot or Ginger Nuts*")]
    [InlineData("1/2 cup oranges and/or lemons")]
    [InlineData("or")]
    [InlineData("")]
    public void Preparation_amounts_and_plain_lines_are_not(string line) => Assert.Null(IngredientChoices.Of(line));

    [Fact]
    public void Taking_it_up_writes_a_pick_one_group_that_reads_back_with_the_first_as_the_usual()
    {
        var text = IngredientChoices.Apply("1 onion\r\n750 g chicken thighs or breast, diced\r\nsalt", "750 g chicken thighs or breast, diced");

        Assert.Equal("1 onion\n\nPick one from Chicken thighs or chicken breast:\n750 g chicken thighs, diced\n? 750 g chicken breast, diced\n\nsalt", text);
        var lines = IngredientParser.ParseLines(text.Split('\n'));
        Assert.Equal(["onion", "chicken thighs", "chicken breast", "salt"], lines.Select(l => l.Name));
        Assert.Equal([false, true, true, false], lines.Select(l => l.PickOne));
        Assert.Equal([false, true, false, false], lines.Select(l => l.PickedByDefault));
        Assert.Equal(text, IngredientParser.ToText(lines));
        Assert.Empty(IngredientChoices.In(text));
    }

    [Fact]
    public void Lines_already_in_a_group_are_left_alone_and_group_names_stay_apart_and_short()
    {
        const string grouped = "Pick from Fruit:\n2 lemons or limes";
        Assert.Empty(IngredientChoices.In(grouped));
        Assert.Equal(grouped, IngredientChoices.Apply(grouped, "2 lemons or limes"));

        var twice = IngredientChoices.Apply(IngredientChoices.Apply("1 lemon or lime\n2 lemon or lime", "1 lemon or lime"), "2 lemon or lime");
        Assert.Equal(["Lemon or lime", "Lemon or lime 2"], twice.Split('\n').Select(IngredientParser.HeadingOf).OfType<string>());

        var word = new string('x', 60);
        var longest = IngredientChoices.Apply($"{word} or {word}y\n{word} or {word}z", $"{word} or {word}y");
        longest = IngredientChoices.Apply(longest, $"{word} or {word}z");
        Assert.All(longest.Split('\n').Select(IngredientParser.HeadingOf).OfType<string>(), h => Assert.InRange(h.Length, 1, IngredientPicking.MaxGroupLength));
    }

    [Fact]
    public void Only_one_of_a_pick_one_group_is_the_usual_however_its_typed()
    {
        Assert.Equal([true, false], IngredientParser.ParseLines(["Pick one from Meat:", "beef", "pork"]).Select(l => l.PickedByDefault));
        Assert.Equal([true, false], IngredientParser.ParseLines(["Pick one from Meat:", "? beef", "? pork"]).Select(l => l.PickedByDefault));
        Assert.Equal([false, true], IngredientParser.ParseLines(["Pick one from Meat:", "? beef", "pork"]).Select(l => l.PickedByDefault));
    }
}
