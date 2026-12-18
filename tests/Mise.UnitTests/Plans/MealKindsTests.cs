using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public class MealKindsTests
{
    private static readonly string Id = Guid.NewGuid().ToString();

    private static MealEntry With(string which) => which switch
    {
        "recipe" => new MealEntry { RecipeId = Id },
        "freezer" => new MealEntry { FreezerBatchId = Id },
        "leftovers" => new MealEntry { LeftoversOfEntryId = Id },
        "takeaway" => new MealEntry { TakeawayPlaceId = Id },
        _ => throw new ArgumentOutOfRangeException(nameof(which)),
    };

    [Theory]
    [InlineData("recipe", MealKind.Recipe)]
    [InlineData("freezer", MealKind.Freezer)]
    [InlineData("leftovers", MealKind.Leftovers)]
    [InlineData("takeaway", MealKind.Takeaway)]
    public void Unspecified_kind_is_inferred_from_the_one_id_set(string which, MealKind expected)
    {
        var (kind, errors) = MealKinds.Resolve(With(which));

        Assert.Empty(errors);
        Assert.Equal(expected, kind);
    }

    [Theory]
    [InlineData("recipe", MealKind.Recipe)]
    [InlineData("takeaway", MealKind.Takeaway)]
    public void A_kind_that_matches_its_id_is_kept(string which, MealKind kind)
    {
        var input = With(which);
        input.Kind = kind;

        var (resolved, errors) = MealKinds.Resolve(input);

        Assert.Empty(errors);
        Assert.Equal(kind, resolved);
    }

    [Fact]
    public void No_id_or_two_ids_is_invalid()
    {
        Assert.Contains("kind", MealKinds.Resolve(new MealEntry()).Errors.Keys);
        Assert.Contains("kind", MealKinds.Resolve(new MealEntry { RecipeId = Id, TakeawayPlaceId = Id }).Errors.Keys);
    }

    [Fact]
    public void A_kind_that_does_not_match_its_id_is_invalid()
    {
        var errors = MealKinds.Resolve(new MealEntry { Kind = MealKind.Takeaway, RecipeId = Id }).Errors;

        Assert.Equal("Choose one meal: a recipe, a freezer meal, leftovers or a takeaway place.", errors["kind"]);
    }

    [Fact]
    public void Only_recipes_take_extra_to_freeze()
    {
        Assert.Contains("extra_to_freeze", MealKinds.Resolve(new MealEntry { TakeawayPlaceId = Id, ExtraToFreeze = 2 }).Errors.Keys);
        Assert.Empty(MealKinds.Resolve(new MealEntry { RecipeId = Id, ExtraToFreeze = 2 }).Errors);
    }

    [Fact]
    public void Notes_are_capped_at_200()
    {
        Assert.Contains("note", MealKinds.Resolve(new MealEntry { RecipeId = Id, Note = new string('a', 201) }).Errors.Keys);
        Assert.Empty(MealKinds.Resolve(new MealEntry { RecipeId = Id, Note = new string('a', 200) }).Errors);
    }
}
