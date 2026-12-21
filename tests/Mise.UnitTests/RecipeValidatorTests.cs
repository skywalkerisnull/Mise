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

    private static RecipeStep Step(string text, StepTimingKind kind = StepTimingKind.None, int minutes = 0, double perKg = 0, int plus = 0,
        RoastStage stage = RoastStage.Unspecified) =>
        new() { Text = text, Timing = new StepTiming { Kind = kind, Minutes = minutes, MinutesPerKg = perKg, PlusMinutes = plus, RoastStage = stage } };

    private static Dictionary<string, string> ValidateMethod(params RecipeStep[] steps) => ValidateMethod("", steps);

    private static Dictionary<string, string> ValidateMethod(string roastProfileId, params RecipeStep[] steps)
    {
        var r = Valid();
        r.RoastProfileId = roastProfileId;
        r.Method.AddRange(steps);
        return RecipeValidator.Validate(r);
    }

    [Fact]
    public void Fixed_timers_need_1_to_1440_minutes()
    {
        Assert.Equal("Step 1: give the timer 1 to 1440 minutes.", ValidateMethod(Step("Simmer", StepTimingKind.Fixed, minutes: 0))["method"]);
        Assert.Equal("Step 1: give the timer 1 to 1440 minutes.", ValidateMethod(Step("Simmer", StepTimingKind.Fixed, minutes: 1441))["method"]);
        Assert.Empty(ValidateMethod(Step("Simmer", StepTimingKind.Fixed, minutes: 45)));
    }

    [Fact]
    public void Per_kg_timers_need_minutes_per_kg()
    {
        Assert.Equal("Step 1: give the minutes per kg, up to 600.", ValidateMethod(Step("Roast", StepTimingKind.PerKg, perKg: 0))["method"]);
        Assert.Equal("Step 1: give the minutes per kg, up to 600.", ValidateMethod(Step("Roast", StepTimingKind.PerKg, perKg: 601))["method"]);
        Assert.Equal("Step 1: give the minutes per kg, up to 600.", ValidateMethod(Step("Roast", StepTimingKind.PerKg, perKg: 0.004))["method"]);
        Assert.Empty(ValidateMethod(Step("Roast", StepTimingKind.PerKg, perKg: 22, plus: 20)));
        Assert.Equal("Step 1: keep the extra minutes to 1440 or less.", ValidateMethod(Step("Roast", StepTimingKind.PerKg, perKg: 22, plus: 1441))["method"]);
    }

    [Fact]
    public void A_roast_guide_step_needs_a_roast_guide()
    {
        var steps = new[] { Step("Season the beef"), Step("Roast", StepTimingKind.RoastGuide, stage: RoastStage.Oven) };
        Assert.Equal("Step 2 uses the roast guide: choose a roast guide for the recipe, or change the step's timer.", ValidateMethod("", steps)["method"]);
        Assert.Empty(ValidateMethod(Guid.NewGuid().ToString(), steps));
    }

    [Fact]
    public void Step_numbers_skip_blank_steps() =>
        Assert.Equal("Step 1: give the timer 1 to 1440 minutes.", ValidateMethod(Step(""), Step("Simmer", StepTimingKind.Fixed, minutes: 0))["method"]);

    [Fact]
    public void Too_long_a_method_is_refused_whichever_field_carries_it()
    {
        const string message = "Keep the method under 200 steps of 4000 characters.";
        Assert.Equal(message, ValidateMethod(Step(new string('a', 4001)))["method"]);
        var r = Valid();
        r.Steps.Add(new string('a', 4001));
        Assert.Equal(message, RecipeValidator.Validate(r)["method"]);
    }

    private static RecipeStep Heated(string text, Appliance appliance, int celsius) => new() { Text = text, Appliance = appliance, Celsius = celsius };

    [Theory]
    [InlineData(Appliance.Oven, 0)]
    [InlineData(Appliance.Oven, 30)]
    [InlineData(Appliance.Oven, 200)]
    [InlineData(Appliance.AirFryer, 300)]
    [InlineData(Appliance.Unspecified, 0)]
    public void A_step_may_say_what_it_cooks_in_and_at_what_temperature(Appliance appliance, int celsius) =>
        Assert.Empty(ValidateMethod(Heated("Bake", appliance, celsius)));

    [Theory]
    [InlineData(29)]
    [InlineData(301)]
    [InlineData(-5)]
    public void Temperatures_are_30_to_300(int celsius) =>
        Assert.Equal("Step 2: give a temperature of 30 to 300 °C, or leave it blank.",
            ValidateMethod(Step("Prep"), Heated("Bake", Appliance.Oven, celsius))["method"]);

    [Fact]
    public void A_temperature_needs_an_appliance() =>
        Assert.Equal("Step 1: choose what it cooks in for the temperature.", ValidateMethod(Heated("Bake", Appliance.Unspecified, 200))["method"]);

    [Fact]
    public void The_appliance_must_be_one_we_know() =>
        Assert.Equal("Step 1: choose none, oven or air fryer for what it cooks in.", ValidateMethod(Heated("Bake", (Appliance)7, 0))["method"]);
}

public class RecipeValidatorPickGroupTests
{
    [Fact]
    public void A_pick_group_name_up_to_50_characters_is_fine()
    {
        var r = new Recipe { Title = "Roast", Servings = 4 };
        r.Ingredients.Add(new Ingredient { Name = "pumpkin", PickGroup = new string('v', 50), PickedByDefault = true });

        Assert.Empty(RecipeValidator.Validate(r));
    }

    [Fact]
    public void A_longer_pick_group_name_is_refused_on_ingredients()
    {
        var r = new Recipe { Title = "Roast", Servings = 4 };
        r.Ingredients.Add(new Ingredient { Name = "pumpkin", PickGroup = new string('v', 51) });

        Assert.Contains("50 characters", RecipeValidator.Validate(r)["ingredients"]);
    }

    [Fact]
    public void Picked_by_default_without_a_group_is_not_an_error()
    {
        // The mapping drops it on save: outside a group a line is always used.
        var r = new Recipe { Title = "Roast", Servings = 4 };
        r.Ingredients.Add(new Ingredient { Name = "salt", PickedByDefault = true });

        Assert.Empty(RecipeValidator.Validate(r));
    }
}
