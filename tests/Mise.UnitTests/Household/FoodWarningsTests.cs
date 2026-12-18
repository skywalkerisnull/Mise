using Mise.Contracts.Plans.V1;
using Mise.Server.Household;

namespace Mise.UnitTests.Household;

public class FoodWarningsTests
{
    private static readonly Guid Recipe = Guid.Parse("00000000-0000-0000-0000-0000000000e1");
    private static readonly Guid Ella = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Sam = Guid.Parse("00000000-0000-0000-0000-000000000004");

    private static PersonFoods Allergic(Guid id, string name, params string[] foods) => new(id, name, foods, []);

    private static PersonFoods Dislikes(Guid id, string name, params string[] foods) => new(id, name, [], foods);

    [Fact]
    public void Plurals_and_case_are_ignored()
    {
        var warnings = FoodWarnings.Find(Recipe, ["peanut butter", "crushed peanuts", "chicken"], [Allergic(Ella, "Ella", "Peanuts")]);

        var warning = Assert.Single(warnings);
        Assert.Equal(FoodWarningKind.Allergy, warning.Kind);
        Assert.Equal(Recipe.ToString(), warning.RecipeId);
        Assert.Equal(Ella.ToString(), warning.PersonId);
        Assert.Equal("Ella", warning.PersonName);
        Assert.Equal("Peanuts", warning.Food);
        Assert.Equal(["peanut butter", "crushed peanuts"], warning.Ingredients);
    }

    [Fact]
    public void A_one_word_allergy_also_matches_the_end_of_a_word()
    {
        Assert.True(FoodWarnings.AllergyMatches("nuts", "walnuts"));
        Assert.True(FoodWarnings.AllergyMatches("nuts", "roasted peanuts"));
        Assert.True(FoodWarnings.AllergyMatches("milk", "buttermilk"));
        Assert.False(FoodWarnings.AllergyMatches("nut", "nutmeg"));
        Assert.False(FoodWarnings.AllergyMatches("nuts", "ground nutmeg"));
    }

    [Fact]
    public void A_longer_allergy_needs_its_words_in_order()
    {
        Assert.True(FoodWarnings.AllergyMatches("pine nuts", "toasted pine nuts"));
        Assert.False(FoodWarnings.AllergyMatches("pine nuts", "nuts"));
        Assert.False(FoodWarnings.AllergyMatches("pine nuts", "nuts and pine"));
    }

    [Fact]
    public void Dislikes_match_whole_words_only()
    {
        Assert.True(FoodWarnings.DislikeMatches("mushrooms", "button mushrooms"));
        Assert.True(FoodWarnings.DislikeMatches("Mushroom", "Button Mushrooms"));
        Assert.False(FoodWarnings.DislikeMatches("egg", "eggplant"));
        Assert.False(FoodWarnings.DislikeMatches("nuts", "walnuts"));
    }

    [Fact]
    public void Allergies_come_before_dislikes()
    {
        var warnings = FoodWarnings.Find(
            Recipe,
            ["button mushrooms", "peanut sauce", "sesame seeds"],
            [Dislikes(Sam, "Sam", "mushrooms"), new PersonFoods(Ella, "Ella", ["sesame", "peanuts"], ["mushrooms"])]);

        Assert.Equal(
            [
                ("Ella", FoodWarningKind.Allergy, "peanuts"),
                ("Ella", FoodWarningKind.Allergy, "sesame"),
                ("Ella", FoodWarningKind.Dislike, "mushrooms"),
                ("Sam", FoodWarningKind.Dislike, "mushrooms"),
            ],
            warnings.Select(w => (w.PersonName, w.Kind, w.Food)));
    }

    [Fact]
    public void A_food_on_both_lists_warns_once_as_an_allergy()
    {
        var warning = Assert.Single(FoodWarnings.Find(Recipe, ["peanut butter"], [new PersonFoods(Ella, "Ella", ["peanuts"], ["Peanut"])]));

        Assert.Equal(FoodWarningKind.Allergy, warning.Kind);
    }

    [Fact]
    public void No_foods_or_no_ingredients_no_warnings()
    {
        Assert.Empty(FoodWarnings.Find(Recipe, ["peanut butter"], [new PersonFoods(Ella, "Ella", [], [])]));
        Assert.Empty(FoodWarnings.Find(Recipe, [], [Allergic(Ella, "Ella", "peanuts")]));
        Assert.Empty(FoodWarnings.Find(Recipe, ["peanut butter"], []));
        Assert.Empty(FoodWarnings.Find(Recipe, ["peanut butter"], [Allergic(Ella, "Ella", "  ")]));
    }
}
