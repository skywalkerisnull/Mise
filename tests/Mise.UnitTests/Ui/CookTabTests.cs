using Mise.Contracts.Plans.V1;
using Mise.Server.Web.Components.Pages;

namespace Mise.UnitTests.Ui;

public class CookTabTests
{
    private static MealEntry Meal(string id, string recipeId, MealKind kind = MealKind.Recipe, string with = "") =>
        new() { Id = id, RecipeId = recipeId, RecipeTitle = id, Kind = kind, Status = MealEntryStatus.Planned, Slot = MealSlot.Dinner, WithEntryId = with };

    [Fact]
    public void A_meals_dishes_are_cooked_with_it_and_get_no_start_of_their_own()
    {
        IReadOnlyList<MealEntry> dinners = [Meal("roast", "r-roast"), Meal("mash", "r-mash", with: "roast"), Meal("gravy", "r-gravy", with: "roast")];

        Assert.Equal(["roast"], Cook.Starts(dinners).Select(e => e.Id));
    }

    [Fact]
    public void A_dish_of_a_meal_that_cannot_be_cooked_starts_on_its_own()
    {
        // "Sausages in bread" (no recipe) with a recipe salad: only the salad has anything to cook.
        IReadOnlyList<MealEntry> dinners = [Meal("snags", "", MealKind.Note), Meal("salad", "r-salad", with: "snags"), Meal("curry", "r-curry")];

        Assert.Equal(["salad", "curry"], Cook.Starts(dinners).Select(e => e.Id));
    }
}
