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
}
