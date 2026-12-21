using Mise.Contracts.Recipes.V1;
using Mise.Server.Data;
using Mise.Server.Recipes;

namespace Mise.UnitTests;

/// <summary>A step's appliance and temperature, stored and read back.</summary>
public class RecipeMappingTests
{
    private static Recipe Recipe(params RecipeStep[] steps)
    {
        var r = new Recipe { Title = "Wedges", Servings = 4 };
        r.Method.AddRange(steps);
        return r;
    }

    [Fact]
    public void A_steps_appliance_and_temperature_round_trip()
    {
        var e = new RecipeEntity { Title = "" };
        e.Apply(Recipe(
            new RecipeStep { Text = "Bake", Appliance = Appliance.Oven, Celsius = 200 },
            new RecipeStep { Text = "Crisp", Appliance = Appliance.AirFryer },
            new RecipeStep { Text = "Serve" }));

        Assert.Equal([(1, 200), (2, 0), (0, 0)], e.Steps.Select(s => ((int)s.Appliance, s.Celsius)));
        Assert.Equal([(Appliance.Oven, 200), (Appliance.AirFryer, 0), (Appliance.Unspecified, 0)],
            e.ToContract().Method.Select(s => (s.Appliance, s.Celsius)));
    }

    [Fact]
    public void A_steps_only_client_keeps_what_an_unchanged_step_cooks_in()
    {
        var e = new RecipeEntity { Title = "" };
        e.Apply(Recipe(new RecipeStep { Text = "Bake", Appliance = Appliance.Oven, Celsius = 200 }, new RecipeStep { Text = "Serve" }));
        var previous = e.Steps.ToList();

        var stepsOnly = new Recipe { Title = "Wedges", Servings = 4 };
        stepsOnly.Steps.AddRange(["Bake", "Serve hot"]);
        e.Apply(stepsOnly, previous);

        Assert.Equal([(1, 200), (0, 0)], e.Steps.Select(s => ((int)s.Appliance, s.Celsius)));
    }
}
