using Mise.Contracts.Products.V1;
using Mise.Server.Data;
using Mise.Server.Plans;
using Mise.Server.Products;

namespace Mise.UnitTests.Products;

public class ProductCoverageTests
{
    private static readonly Guid Cake = Guid.NewGuid();
    private static readonly Guid Pie = Guid.NewGuid();

    private static ProductLinkEntity Link(string ingredient, string code, Guid? recipe = null) => new()
    {
        Id = Guid.NewGuid(), RecipeId = recipe, Ingredient = ingredient, IngredientKey = ShoppingListBuilder.Key(ingredient), Store = (short)Store.Coles,
        Stockcode = code, Name = code, Url = "https://shop.example/" + code, PackUnit = "", Usual = true,
    };

    private static GetProductCoverageResponse Of((Guid Recipe, string Name)[] lines, ProductLinkEntity[] links, HashSet<(string, string)>? notSame = null) =>
        ProductCoverage.Of(lines.Select(l => new RecipeLine(l.Recipe, l.Recipe == Cake ? "Cake" : "Apple pie", l.Name, $"1 cup {l.Name}")), links, notSame);

    [Fact]
    public void Each_ingredient_says_which_recipes_use_it_and_how()
    {
        var found = Of([(Cake, "sugar"), (Pie, "Sugar"), (Cake, "butter")], [Link("butter", "b")]);
        Assert.Equal(["Apple pie: 1 cup Sugar", "Cake: 1 cup sugar"], Assert.Single(found.Unlinked).Uses.Select(u => $"{u.RecipeTitle}: {u.Text}"));
        Assert.Equal("Cake", Assert.Single(Assert.Single(found.Linked).Uses).RecipeTitle);
    }

    [Fact]
    public void What_has_no_product_is_listed_once_however_its_written_the_most_used_first()
    {
        var found = Of([(Cake, "Lemon"), (Cake, "garlic cloves"), (Pie, "Garlic"), (Pie, "garlic"), (Pie, "boiling water"), (Pie, "butter")], [Link("butter", "b")]);
        Assert.Equal(["Garlic", "Lemon"], found.Unlinked.Select(u => u.Ingredient));
        Assert.Equal((2, "Garlic|garlic cloves"), (found.Unlinked[0].RecipeCount, string.Join('|', found.Unlinked[0].Names)));
    }

    [Fact]
    public void Each_link_says_what_it_covers_and_a_recipes_own_covers_only_that_recipe()
    {
        var (butter, sugar) = (Link("butter", "b"), Link("sugar", "brown", Cake));
        var found = Of([(Cake, "melted butter"), (Pie, "butter"), (Cake, "sugar"), (Pie, "sugar")], [butter, sugar]);
        Assert.Equal(2, found.Linked.Single(l => l.LinkId == butter.Id.ToString()).RecipeCount);
        Assert.Equal(1, found.Linked.Single(l => l.LinkId == sugar.Id.ToString()).RecipeCount);
        Assert.Equal(("sugar", 1), (Assert.Single(found.Unlinked).Ingredient, found.Unlinked[0].RecipeCount));
        Assert.Empty(found.Unlinked[0].SimilarLinkIds); // another recipe's own choice isn't suggested
    }

    [Fact]
    public void The_closest_names_are_suggested_each_product_once()
    {
        var (white, same, raw) = (Link("white sugar", "w"), Link("fine white sugar", "w"), Link("organic raw sugar", "r"));
        var found = Of([(Cake, "sugar")], [raw, same, white]);
        Assert.Equal([white.Id.ToString(), raw.Id.ToString()], Assert.Single(found.Unlinked).SimilarLinkIds);
    }

    [Fact]
    public void A_product_turned_down_isnt_offered_under_another_name()
    {
        var links = new[] { Link("salt", "s"), Link("table salt", "s"), Link("cooking salt", "c") };
        var notSame = new HashSet<(string, string)> { ("sea salt", "salt") };
        Assert.Empty(Assert.Single(Of([(Cake, "Sea Salt")], links, notSame).Unlinked).SimilarLinkIds);
    }

    [Theory]
    [InlineData("sugar", "white sugar", true)]
    [InlineData("flour", "plain flour", true)]
    [InlineData("full cream milk", "cups milk", true)]
    [InlineData("egg yolks", "egg", true)]
    [InlineData("dark chocolate 70%", "dark chocolate", true)]
    [InlineData("unsalted butter", "butter", true)]
    [InlineData("peanut butter", "butter", false)]
    [InlineData("coconut milk", "milk", false)]
    [InlineData("garlic powder", "garlic", false)]
    [InlineData("chicken stock", "chicken", false)]
    [InlineData("brown sugar", "white sugar", false)]
    public void Only_a_looser_or_closer_name_is_similar(string a, string b, bool similar)
    {
        Assert.Equal(similar, ProductCoverage.Similar(a, b));
        Assert.Equal(similar, ProductCoverage.Similar(b, a));
    }
}
