using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;
using Mise.Server.Plans;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>A planned roast's weight and doneness (<c>MealEntry.weight_grams</c>, <c>doneness</c>): read, shown, the start
/// sheet's default and what starting saves back, the Cook tab's input, and a roast dish cooked with its meal.</summary>
public class MealRoastTests
{
    // Sunday 20 December 2026's rib eye dinner, Brisbane, keeping the weight and doneness given.
    private static MealEntry Roast(int grams = 0, Doneness doneness = Doneness.Unspecified, string serveTime = "18:30")
    {
        var e = new MealEntry
        {
            Id = "e2", RecipeId = RibEye().Id, RecipeTitle = RibEye().Title, Date = "2026-12-20", Slot = MealSlot.Dinner, Servings = 6,
            Kind = MealKind.Recipe, Status = MealEntryStatus.Planned, ServeTime = serveTime, WeightGrams = grams, Doneness = doneness,
        };
        e.EatingIds.AddRange(["mum", "dad", "ella", "sam"]);
        return e;
    }

    private static StartCookingChoices Resolve(StartCookingQuery q, MealEntry entry, DateTimeOffset? now = null) =>
        StartCookingModel.Resolve(q, RibEye(), RibEyeProfile(), People(), now ?? At(14, 0), Zone, entry);

    private static StartCookingModel Sheet(StartCookingQuery q, MealEntry entry)
    {
        var choices = Resolve(q, entry);
        return new StartCookingModel(RibEye(), RibEyeProfile(), People(), choices, null, choices.Errors, At(14, 0), Zone) { Entry = entry };
    }

    [Theory]
    [InlineData("2.9", 2900)]
    [InlineData("2,9", 2900)]
    [InlineData(" 2.65 kg ", 2650)]
    [InlineData("1.2KG", 1200)]
    [InlineData("0.1", 100)]
    [InlineData("15", 15000)]
    public void A_typed_weight_reads_as_grams(string typed, int grams) => Assert.Equal(grams, MealRoasts.ParseKg(typed));

    [Theory]
    [InlineData("")]
    [InlineData("heavy")]
    [InlineData("0.05")]
    [InlineData("15.1")]
    [InlineData("-2")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void Anything_else_is_not_a_weight(string typed) => Assert.Null(MealRoasts.ParseKg(typed));

    [Fact]
    public void The_weight_is_written_as_the_box_takes_it()
    {
        Assert.Equal("2.9", MealRoasts.KgText(2900));
        Assert.Equal("2.65", MealRoasts.KgText(2650));
        Assert.Equal("3", MealRoasts.KgText(3000));
        Assert.True(MealRoasts.IsWeight(100));
        Assert.True(MealRoasts.IsWeight(15000));
        Assert.False(MealRoasts.IsWeight(99));
        Assert.False(MealRoasts.IsWeight(15001));
    }

    [Fact]
    public void A_kept_weight_cooks_with_its_doneness_or_the_guides_default()
    {
        Assert.Equal((2900, Doneness.Rare), MealRoasts.Stored(2900, (short)Doneness.Rare, RibEyeProfile()));
        // Unspecified, or one the guide has since lost, is the guide's default.
        Assert.Equal((2900, Doneness.MediumRare), MealRoasts.Stored(2900, null, RibEyeProfile()));
        Assert.Equal((2900, Doneness.MediumRare), MealRoasts.Stored(2900, (short)Doneness.MediumWell, RibEyeProfile()));
        // A per-kg step only has no doneness.
        Assert.Equal((1200, Doneness.Unspecified), MealRoasts.Stored(1200, (short)Doneness.Rare, null));
        Assert.Null(MealRoasts.Stored(null, null, RibEyeProfile()));
        Assert.Null(MealRoasts.Stored(50, null, RibEyeProfile()));
    }

    [Fact]
    public void The_weight_is_said_on_the_meal()
    {
        Assert.Equal("2.9 kg · medium", MealText.Roast(Roast(2900, Doneness.Medium)));
        Assert.Equal("1.2 kg", MealText.Roast(Roast(1200)));
        Assert.Null(MealText.Roast(Roast()));
    }

    [Fact]
    public void The_start_sheet_opens_with_the_kept_weight_and_doneness()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e2" }, Roast(2900, Doneness.Medium));

        Assert.Equal("2.9", c.KgText);
        Assert.Equal(Doneness.Medium, c.Doneness);
        Assert.Equal(2900, c.Request!.WeightGrams);
        Assert.Equal(Doneness.Medium, c.Request.Doneness);
    }

    [Fact]
    public void What_the_address_says_wins()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e2", Kg = "3,1", Doneness = "Rare" }, Roast(2900, Doneness.Medium));

        Assert.Equal("3,1", c.KgText);
        Assert.Equal(Doneness.Rare, c.Doneness);
        Assert.Equal(3100, c.Request!.WeightGrams);
    }

    [Fact]
    public void A_box_emptied_on_the_sheet_stays_empty()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e2", Kg = "" }, Roast(2900, Doneness.Medium));

        Assert.Equal("", c.KgText);
        Assert.Null(c.Request);
    }

    [Fact]
    public void Without_a_kept_weight_the_sheet_asks_as_before()
    {
        var c = Resolve(new StartCookingQuery { Entry = "e2" }, Roast());

        Assert.Equal("", c.KgText);
        Assert.Equal(Doneness.MediumRare, c.Doneness);
        Assert.Null(c.Request);
    }

    [Fact]
    public void Starting_with_a_changed_weight_saves_it_back_to_the_meal()
    {
        Assert.Equal((3100, Doneness.Rare), Sheet(new StartCookingQuery { Entry = "e2", Kg = "3.1", Doneness = "Rare" }, Roast(2900, Doneness.Medium)).RoastToSave());
        // Weighed for the first time: the plan keeps it, with the doneness cooked to.
        Assert.Equal((2600, Doneness.MediumRare), Sheet(new StartCookingQuery { Entry = "e2", Kg = "2.6" }, Roast()).RoastToSave());
    }

    [Fact]
    public void Starting_with_what_the_meal_keeps_saves_nothing()
    {
        Assert.Null(Sheet(new StartCookingQuery { Entry = "e2" }, Roast(2900, Doneness.Medium)).RoastToSave());
        // From the recipe alone there's no meal to save to.
        var alone = Resolve(new StartCookingQuery { Kg = "2.6" }, Roast());
        Assert.Null(new StartCookingModel(RibEye(), RibEyeProfile(), People(), alone, null, alone.Errors, At(14, 0), Zone).RoastToSave());
    }

    [Fact]
    public void The_cook_tab_plans_a_roast_from_its_kept_weight()
    {
        Assert.Equal((2900, Doneness.Medium), CookText.RoastInput(RibEye(), RibEyeProfile(), Roast(2900, Doneness.Medium)));
        Assert.Null(CookText.RoastInput(RibEye(), RibEyeProfile(), Roast()));
        // A recipe that needs no weight plans as it always did.
        Assert.Equal((0, Doneness.Unspecified), CookText.RoastInput(Bolognese(), null, Roast()));
    }

    [Fact]
    public void A_roast_dish_is_timed_by_its_own_guide_in_the_meal()
    {
        var serve = At(18, 30);
        var main = new CookPlanInput(Bolognese(), null, 4, 0, Doneness.Unspecified, serve, null, At(14, 0));
        var roast = main with { Recipe = RibEye(), Profile = RibEyeProfile(), Servings = 6, WeightGrams = 2600, Doneness = Doneness.MediumRare };
        var alone = CookPlanner.Plan(roast);

        var meal = CookPlanner.Together(main, [roast]);

        // The meal starts when the roast comes out of the fridge, and the roast's stages are on its steps.
        Assert.Equal(alone.StartTime, meal.StartTime);
        var bench = meal.Steps.Single(s => s.Text == "Out of the fridge");
        Assert.Equal("Rolled rib eye roast", bench.Dish);
        Assert.Equal(alone.Steps.Single(s => s.Text == "Out of the fridge").StartTime, bench.StartTime);
        // The meal's own roast is the main's (none); the dish's oven is said as heat changes: on to 220 °C, down to 180, off.
        Assert.Null(meal.Roast);
        var oven = meal.Heat.Where(h => h.Appliance == Appliance.Oven).Select(h => (h.Celsius, h.FromCelsius, h.Dish)).ToList();
        Assert.Equal([(220, 0, "Rolled rib eye roast"), (180, 220, "Rolled rib eye roast"), (0, 180, "Rolled rib eye roast")], oven);
        var initial = alone.Roast.Steps.Single(s => s.Kind == RoastStepKind.Initial).StartTime.ToDateTimeOffset();
        Assert.Equal(initial.AddMinutes(-RoastCalculator.PreheatMinutes), meal.Heat[0].Time.ToDateTimeOffset());
    }

    [Fact]
    public void A_roast_main_keeps_its_own_timeline_and_says_nothing_more()
    {
        var main = new CookPlanInput(RibEye(), RibEyeProfile(), 6, 2600, Doneness.MediumRare, At(18, 30), null, At(14, 0));
        var meal = CookPlanner.Together(main, [main with { Recipe = Bolognese(), Profile = null, Servings = 4, WeightGrams = 0, Doneness = Doneness.Unspecified }]);

        Assert.NotNull(meal.Roast);
        Assert.Empty(meal.Heat);
    }
}
