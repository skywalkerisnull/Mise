using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;
using Mise.Server.Web;
using Mise.Server.Web.Components.Plan;
using static Mise.UnitTests.Ui.UiRenderer;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>A freezer batch's finishing recipe ("Cook spaghetti"): bought for, cooked and shown with the planned meal.</summary>
public class FreezerFinishTests
{
    private static readonly DateOnly Week = new(2026, 12, 19);

    /// <summary>The frozen ragu, planned for 5 though the batch had only 3 portions left, finished by the bolognese recipe (r1).</summary>
    private static MealEntry Ragu(string finish = "r1")
    {
        var e = new MealEntry
        {
            Id = "f1", Date = "2026-12-20", Slot = MealSlot.Dinner, Kind = MealKind.Freezer, Status = MealEntryStatus.Planned,
            RecipeId = "ragu-recipe", RecipeTitle = "Bolognese ragu", FrozenPart = "Just the ragu", FreezerBatchId = "b1",
            Servings = 3, ServingsNeeded = 5, FinishRecipeId = finish, FinishRecipeTitle = finish.Length > 0 ? "Spaghetti bolognese" : "",
        };
        e.EatingIds.AddRange(["mum", "dad", "ella", "sam"]);
        return e;
    }

    [Fact]
    public void A_freezer_meal_is_cooked_by_its_finishing_recipe_and_nothing_else_is()
    {
        Assert.Equal("r1", StartCookingModel.CookRecipeId(Ragu()));
        Assert.True(StartCookingModel.CanCook(Ragu()));
        Assert.Equal("/recipes/r1/prep?entry=f1&week=2026-12-19", StartCookingModel.PrepUrl(Ragu()));

        Assert.Equal("", StartCookingModel.CookRecipeId(Ragu(finish: "")));
        Assert.False(StartCookingModel.CanCook(Ragu(finish: "")));
        var had = Ragu();
        had.Cooked = true;
        Assert.False(StartCookingModel.CanCook(had));
        Assert.Equal("", StartCookingModel.CookRecipeId(new MealEntry { Kind = MealKind.Takeaway, RecipeId = "x" }));
        Assert.Equal("x", StartCookingModel.CookRecipeId(new MealEntry { Kind = MealKind.Recipe, RecipeId = "x" }));
    }

    [Fact]
    public void The_start_sheet_takes_the_freezer_meal_and_cooks_for_everyone_it_should_feed()
    {
        var c = StartCookingModel.Resolve(new StartCookingQuery { Entry = "f1" }, Bolognese(), null, People(), At(14, 0), Zone, Ragu());

        Assert.Equal("f1", c.EntryId);
        Assert.Equal(5, c.Servings); // not the 3 portions the batch had
        Assert.Equal(0, c.Extra);
    }

    [Fact]
    public void The_start_sheet_drops_a_freezer_meal_finished_by_another_recipe()
    {
        var c = StartCookingModel.Resolve(new StartCookingQuery { Entry = "f1" }, Bolognese(), null, People(), At(14, 0), Zone, Ragu(finish: "r9"));

        Assert.Null(c.EntryId);
    }

    [Fact]
    public void The_freezer_line_names_the_batch_and_its_part()
    {
        Assert.Equal("Bolognese ragu (Just the ragu)", StartCookingModel.FreezerName(Ragu()));
        Assert.Equal("With the Bolognese ragu (Just the ragu) from the freezer", StartCookingModel.WithFreezerLine(StartCookingModel.FreezerName(Ragu())));
    }

    [Fact]
    public void A_freezer_meal_buys_only_when_something_finishes_it()
    {
        var finished = new ShoppingMeal { Entry = Ragu(), ServingsToBuy = 5 };
        var plain = new ShoppingMeal { Entry = Ragu(finish: ""), ServingsToBuy = 0 };

        Assert.True(ShoppingMealText.Buys(finished));
        Assert.Equal("Still needs: Spaghetti bolognese", ShoppingMealText.Adds(finished));
        Assert.False(ShoppingMealText.Buys(plain));
        Assert.Equal("Nothing to buy: it's in the freezer", ShoppingMealText.Adds(plain));
    }

    [Fact]
    public void A_planned_freezer_meal_with_a_finishing_recipe_is_bought_for_its_servings_and_one_without_isnt()
    {
        var finished = new ShoppingCandidate(Guid.NewGuid(), MealKind.Freezer, MealEntryStatus.Planned, Week, null, 5, 0, Finished: true);
        var plain = new ShoppingCandidate(Guid.NewGuid(), MealKind.Freezer, MealEntryStatus.Planned, Week, null, 4, 0);
        var candidate = finished with { Id = Guid.NewGuid(), Status = MealEntryStatus.Candidate };
        var nextWeek = finished with { Id = Guid.NewGuid(), ShoppingWeek = Week.AddDays(7) };

        var result = ShoppingSources.ServingsToBuy(Week, [finished, plain, candidate, nextWeek]);

        Assert.Equal(new Dictionary<Guid, int> { [finished.Id] = 5 }, result);
    }

    [Fact]
    public async Task Still_needs_links_the_recipe_and_shows_nothing_without_one()
    {
        var shown = await RenderAsync<StillNeeds>(new Dictionary<string, object?> { ["RecipeId"] = "r1", ["Title"] = "Cook spaghetti" });
        Assert.Equal("Still needs: Cook spaghetti", shown.QuerySelector(".still-needs")!.TextContent);
        Assert.Equal("/recipes/r1", shown.QuerySelector(".still-needs a")!.GetAttribute("href"));

        Assert.Null((await RenderAsync<StillNeeds>(new Dictionary<string, object?> { ["RecipeId"] = "" })).QuerySelector(".still-needs"));
    }
}
