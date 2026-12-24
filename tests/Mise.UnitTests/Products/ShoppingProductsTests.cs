using Mise.Contracts.Plans.V1;
using Mise.Contracts.Products.V1;
using Mise.Server.Data;
using Mise.Server.Plans;
using Mise.Server.Products;
using Mise.Server.Recipes;
using Mise.Server.Web;

namespace Mise.UnitTests.Products;

public class ShoppingProductsTests
{
    private static readonly Guid Lasagne = Guid.NewGuid();
    private static readonly Guid Curry = Guid.NewGuid();

    private static ProductLinkEntity Link(string ingredient, string code, decimal? pack, string unit = "g", Guid? recipe = null, Store store = Store.Woolworths,
        bool usual = true) => new()
    {
        Id = Guid.NewGuid(), RecipeId = recipe, Ingredient = ingredient, IngredientKey = ShoppingListBuilder.Key(ingredient), Store = (short)store,
        Stockcode = code, Name = $"Product {code}", Url = $"https://shop.example/{code}", PackQuantity = pack, PackUnit = unit, Usual = usual,
    };

    private static ShoppingListBuilder.PlannedRecipe Recipe(Guid id, params string[] lines) =>
        new(id == Lasagne ? "Lasagne" : "Curry", 4, 4, IngredientParser.ParseLines(lines), id.ToString(), id);

    private static IReadOnlyList<ShoppingItem> Build(ProductLinkEntity[] links, params ShoppingListBuilder.PlannedRecipe[] recipes) =>
        ShoppingListBuilder.Build(recipes, new ProductChooser(links));

    [Fact]
    public void Packs_are_rounded_up_after_adding_the_meals()
    {
        var item = Assert.Single(Build([Link("beef mince", "1", 500)], Recipe(Lasagne, "600 g beef mince"), Recipe(Curry, "350 g beef mince")));

        Assert.Equal(("beef mince", 2, "Product 1"), (item.Key, item.Product.Packs, item.Product.Name)); // 950 g: 2, not 2 + 1
    }

    [Fact]
    public void A_recipes_own_product_is_a_line_of_its_own()
    {
        var items = Build([Link("tomatoes", "can", 400), Link("tomatoes", "passata", 700, recipe: Lasagne)],
            Recipe(Lasagne, "700 g tomatoes"), Recipe(Curry, "800 g tomatoes"));

        Assert.Equal(2, items.Count);
        var usual = Assert.Single(items, i => i.Key == "tomatoe" || i.Key == "tomato"); // keeps the plain key, so its tick stays
        Assert.Equal(("can", 2), (usual.Product.Stockcode, usual.Product.Packs));
        var own = Assert.Single(items, i => i != usual);
        Assert.Equal(("passata", 1), (own.Product.Stockcode, own.Product.Packs));
        Assert.Equal([Lasagne.ToString()], own.EntryIds);
        Assert.Contains('#', own.Key);
    }

    [Fact]
    public void Ingredients_bought_as_the_same_product_are_one_line()
    {
        var item = Assert.Single(Build([Link("diced tomatoes", "can", 400), Link("chopped tomatoes", "can", 400)],
            Recipe(Lasagne, "400 g diced tomatoes"), Recipe(Curry, "500 g chopped tomatoes")));

        Assert.Equal(3, item.Product.Packs);
        Assert.Equal(2, item.Shares.Count);
    }

    [Theory]
    [InlineData("butter", "melted butter")]
    [InlineData("butter", "Softened butter")]
    [InlineData("butter", "melted butter for greasing")]
    [InlineData("plain flour", "225g plain flour")]
    [InlineData("coconut milk", "x 340ml coconut milk")]
    [InlineData("coconut milk", "1 tin (400ml coconut milk)")]
    [InlineData("Sprinkle of nut-meg", "nutmeg")]
    [InlineData("sour cream", "cartons sour cream")]
    [InlineData("soda bi-carb", "soda - bi carb")]
    [InlineData("soda bi-carb", "bicarbonate of soda")]
    [InlineData("self-raising flour", "s.r. flour")]
    [InlineData("cornflour", "corn flour")]
    [InlineData("garlic", "garlic cloves")]
    [InlineData("white sugar", "granulated sugar 1 cups")]
    [InlineData("Canned Tomatoes", "can chopped tomatoes")]
    [InlineData("Canned Tomatoes", "canned diced tomatoes")]
    [InlineData("sweetened condensed milk", "x 400g condensed milk")]
    [InlineData("unsweetened cocoa powder", "cocoa powder 6.5 tablespoons")]
    [InlineData("eggs", "beaten eggs")]
    public void One_product_does_for_every_way_an_ingredient_is_written(string linked, string written)
    {
        var chooser = new ProductChooser([Link(linked, "1", null)]);
        Assert.Equal("1", chooser.For(Curry, written)?.Link.Stockcode);
    }

    [Theory]
    [InlineData("sugar", "brown sugar")]
    [InlineData("brown sugar", "sugar - brown/caster")]
    [InlineData("white sugar", "caster sugar")]
    [InlineData("butter", "unsalted butter")]
    [InlineData("butter", "peanut butter")]
    [InlineData("plain flour", "self-raising flour")]
    [InlineData("dark chocolate", "dark chocolate 70%")]
    [InlineData("garlic", "garlic powder")]
    [InlineData("salt", "salt & pepper")]
    [InlineData("tomatoes", "sun-dried tomatoes")]
    [InlineData("coconut cream", "coconut cream/milk")]
    [InlineData("milk", "full cream milk")]
    [InlineData("chinese spice", "chinese 5 spice")]
    [InlineData("cloves", "garlic cloves")]
    public void What_is_really_something_else_keeps_its_own_product(string linked, string written) =>
        Assert.Null(new ProductChooser([Link(linked, "1", null)]).For(Curry, written));

    [Fact]
    public void The_nearest_link_wins()
    {
        var chooser = new ProductChooser([Link("softened butter", "soft", null), Link("butter", "usual", null), Link("butter", "own", null, recipe: Lasagne)]);
        Assert.Equal("own", chooser.For(Lasagne, "melted butter")!.Link.Stockcode);
        Assert.Equal("usual", chooser.For(Curry, "melted butter")!.Link.Stockcode);
        Assert.Equal("soft", chooser.For(Curry, "softened butter")!.Link.Stockcode);
    }

    [Fact]
    public void Without_links_items_are_as_they_were() =>
        Assert.Null(Assert.Single(Build([], Recipe(Curry, "1 onion"))).Product);

    [Fact]
    public void The_usual_store_is_bought()
    {
        var chooser = new ProductChooser([Link("rice", "w", 1, "kg", usual: false), Link("rice", "a", 1, "kg", store: Store.Aldi)]);
        Assert.Equal("a", chooser.For(null, "Rice")!.Link.Stockcode);
    }

    [Fact]
    public void Long_addresses_still_make_a_key_that_fits()
    {
        var link = Link("salt", "", 1, "kg", recipe: Curry, store: Store.Other);
        link.Url = "https://shop.example/" + new string('a', 1500);
        Assert.InRange(Assert.Single(Build([link], Recipe(Curry, "10 g salt"))).Key.Length, 1, 200);
    }

    [Theory]
    [InlineData(500, "g", "1", "kg", 1)]
    [InlineData(1000, "g", "500", "g", 2)]
    [InlineData(1001, "g", "500", "g", 3)]
    [InlineData(3, "", "12", "", 1)]
    [InlineData(2, "can", "400", "g", 2)]
    [InlineData(2, "can", null, "", 2)]
    [InlineData(2, "tbsp", "500", "ml", 1)]
    [InlineData(2, "tbsp", "500", "g", 0)]
    [InlineData(3, "", "500", "g", 0)]
    [InlineData(300, "g", null, "", 0)]
    public void Packs_needed(double need, string unit, string? pack, string packUnit, int packs) =>
        Assert.Equal(packs, ProductPacks.Needed([new Amount { Quantity = need, Unit = unit }],
            pack is null ? null : decimal.Parse(pack, System.Globalization.CultureInfo.InvariantCulture), packUnit));

    [Fact]
    public void The_line_names_the_shop_product_and_packs()
    {
        Assert.Equal("Woolworths · Beef 500g × 2", ProductText.ToBuy(new() { Store = Store.Woolworths, Name = "Beef 500g", Packs = 2 }));
        Assert.Equal("Scotch fillet", ProductText.ToBuy(new() { Store = Store.Other, Name = "Scotch fillet" }));
    }

    [Fact]
    public void Saving_goes_back_only_to_our_own_pages()
    {
        Assert.Equal("/shopping/2026-12-19", ProductText.Back(null, "2026-12-21"));
        Assert.Equal($"/recipes/{Curry}/products", ProductText.Back(Curry.ToString(), null));
        Assert.Equal("/products", ProductText.Back("//evil.example", "https://evil.example"));
    }
}
