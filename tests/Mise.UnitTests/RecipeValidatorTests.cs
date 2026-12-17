using Mise.Contracts.Recipes.V1;
using Mise.Server.Recipes;

namespace Mise.UnitTests;

public class RecipeValidatorTests
{
    private static Recipe Valid() => new() { Title = "Pancakes", Servings = 4 };

    [Fact]
    public void A_minimal_recipe_is_valid() => Assert.Empty(RecipeValidator.Validate(Valid()));

    [Fact]
    public void Title_is_required()
    {
        var r = Valid();
        r.Title = "  ";
        Assert.Contains("title", RecipeValidator.Validate(r).Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Servings_must_be_sensible(int servings)
    {
        var r = Valid();
        r.Servings = servings;
        Assert.Contains("servings", RecipeValidator.Validate(r).Keys);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///etc/passwd")]
    [InlineData("not a url")]
    public void Source_must_be_http(string url)
    {
        var r = Valid();
        r.SourceUrl = url;
        Assert.Contains("source_url", RecipeValidator.Validate(r).Keys);
    }

    [Fact]
    public void Ingredients_need_names_and_positive_quantities()
    {
        var r = Valid();
        r.Ingredients.Add(new Ingredient { Name = "flour", Quantity = -1 });
        Assert.Contains("ingredients", RecipeValidator.Validate(r).Keys);
    }
}
