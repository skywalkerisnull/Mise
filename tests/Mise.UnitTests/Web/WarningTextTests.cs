using Mise.Contracts.Plans.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>Allergy and dislike copy (sample household: Ella allergic to peanuts, Sam dislikes mushrooms).</summary>
public class WarningTextTests
{
    internal static FoodWarning Allergy(string person, string food, params string[] ingredients) =>
        W(person, food, FoodWarningKind.Allergy, ingredients);

    internal static FoodWarning Dislike(string person, string food, params string[] ingredients) =>
        W(person, food, FoodWarningKind.Dislike, ingredients);

    private static FoodWarning W(string person, string food, FoodWarningKind kind, string[] ingredients)
    {
        var w = new FoodWarning { RecipeId = "satay", PersonId = person.ToLowerInvariant(), PersonName = person, Kind = kind, Food = food };
        w.Ingredients.AddRange(ingredients.Length > 0 ? ingredients : [food]);
        return w;
    }

    [Fact]
    public void One_allergic_person_is_named() =>
        Assert.Equal(["Contains peanuts — Ella is allergic"], WarningText.Headlines([Allergy("Ella", "peanuts")]));

    [Fact]
    public void Allergies_are_grouped_by_food()
    {
        Assert.Equal(["Contains peanuts — Ella and Sam are allergic"],
            WarningText.Headlines([Allergy("Ella", "peanuts"), Allergy("Sam", "Peanuts")]));
        Assert.Equal(["Contains peanuts — Ella, Sam and Mum are allergic", "Contains sesame — Dad is allergic"],
            WarningText.Headlines([Allergy("Ella", "peanuts"), Allergy("Sam", "peanuts"), Allergy("Dad", "sesame"), Allergy("Mum", "peanuts")]));
    }

    [Fact]
    public void Dislikes_make_no_headline() =>
        Assert.Empty(WarningText.Headlines([Dislike("Sam", "mushrooms")]));

    [Fact]
    public void Detail_lists_the_matched_ingredients()
    {
        Assert.Equal("Peanut butter is in this recipe.", WarningText.Detail(Allergy("Ella", "peanuts", "peanut butter")));
        Assert.Equal("Peanut butter and crushed peanuts are in this recipe.",
            WarningText.Detail(Allergy("Ella", "peanuts", "peanut butter", "crushed peanuts")));
        Assert.Equal("Peanut butter, crushed peanuts and satay sauce are in this recipe.",
            WarningText.Detail(Allergy("Ella", "peanuts", "peanut butter", "crushed peanuts", "satay sauce")));
    }

    [Fact]
    public void Dislikes_are_grouped_by_person()
    {
        Assert.Equal(["Sam doesn't like mushrooms"], WarningText.DislikeNotes([Dislike("Sam", "mushrooms"), Allergy("Ella", "peanuts")]));
        Assert.Equal(["Sam doesn't like mushrooms or olives", "Dad doesn't like capers"],
            WarningText.DislikeNotes([Dislike("Sam", "mushrooms"), Dislike("Dad", "capers"), Dislike("Sam", "olives")]));
        Assert.Equal(["Sam doesn't like mushrooms, olives or capers"],
            WarningText.DislikeNotes([Dislike("Sam", "mushrooms"), Dislike("Sam", "olives"), Dislike("Sam", "capers")]));
    }

    [Fact]
    public void Chips_capitalise_the_food()
    {
        Assert.Equal("Peanuts", WarningText.Chip(Allergy("Ella", "peanuts")));
        Assert.Equal(["Peanuts · Ella"], WarningText.RowChips([Allergy("Ella", "peanuts"), Dislike("Sam", "mushrooms")]));
        Assert.Equal(["Peanuts · Ella and Sam", "Sesame · Dad"],
            WarningText.RowChips([Allergy("Ella", "peanuts"), Allergy("Sam", "peanuts"), Allergy("Dad", "sesame")]));
    }

    [Fact]
    public void An_ingredient_gets_the_chips_of_the_warnings_that_matched_it()
    {
        var warnings = new[] { Allergy("Ella", "peanuts", "peanut butter"), Allergy("Sam", "peanuts", "peanut butter"), Dislike("Sam", "mushrooms", "button mushrooms") };
        Assert.Equal([("Peanuts", true)], WarningText.IngredientChips("Peanut butter", warnings));
        Assert.Equal([("Mushrooms", false)], WarningText.IngredientChips("button mushrooms", warnings));
        Assert.Empty(WarningText.IngredientChips("chicken", warnings));
    }

    [Fact]
    public void The_toggle_label_says_who_is_eating_and_their_allergies()
    {
        var w = new[] { Allergy("Ella", "peanuts"), Allergy("Ella", "sesame"), Dislike("Sam", "mushrooms") };
        Assert.Equal("Ella is eating, allergic to peanuts and sesame", WarningText.EaterLabel("Ella", "ella", true, w));
        Assert.Equal("Ella isn't eating, allergic to peanuts and sesame", WarningText.EaterLabel("Ella", "ella", false, w));
        Assert.Equal("Mum is eating", WarningText.EaterLabel("Mum", "mum", true, w));
        Assert.Equal("Sam is eating", WarningText.EaterLabel("Sam", "sam", true, w));
    }

    [Fact]
    public void The_recipe_page_eaters_query_defaults_to_everyone()
    {
        var people = PeopleTextTests.Household();
        Assert.Equal(["mum", "dad", "ella", "sam"], RecipeEatersQuery.Parse(null, people));
        Assert.Equal(["dad", "ella"], RecipeEatersQuery.Parse("ella, dad,gone", people));
        Assert.Empty(RecipeEatersQuery.Parse(RecipeEatersQuery.Nobody, people));
        Assert.Empty(RecipeEatersQuery.Parse("", people));
        Assert.Equal(4, RecipeEatersQuery.Serves(people, ["mum", "dad", "ella", "sam"], 6));
        Assert.Equal(1, RecipeEatersQuery.Serves(people, ["ella"], 6));
        Assert.Equal(6, RecipeEatersQuery.Serves(people, [], 6));
    }
}
