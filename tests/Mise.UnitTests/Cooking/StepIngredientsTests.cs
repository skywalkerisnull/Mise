using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;
using Mise.UnitTests.Web;

namespace Mise.UnitTests.Cooking;

public class StepIngredientsTests
{
    private static Ingredient Line(string name) => new() { Name = name, OriginalText = name };

    private static IReadOnlyList<int>[] Assign(Recipe recipe) =>
        StepIngredients.Assign(recipe.Ingredients, recipe.Method.Select(s => s.Text).ToList());

    private static string[] Names(Recipe recipe, IReadOnlyList<int> indexes) => indexes.Select(i => recipe.Ingredients[i].Name).ToArray();

    [Fact]
    public void The_bolognese_groups_as_the_desktop_render()
    {
        var recipe = CookSamples.Bolognese();

        var steps = Assign(recipe);

        Assert.Equal(9, steps.Length);
        Assert.Equal(["brown onion", "carrots", "celery sticks"], Names(recipe, steps[0]));
        Assert.Equal(["garlic cloves"], Names(recipe, steps[1]));
        Assert.Equal(["olive oil"], Names(recipe, steps[2]));
        Assert.Equal(["beef mince"], Names(recipe, steps[3]));
        Assert.Equal(["passata", "tomato paste", "beef stock"], Names(recipe, steps[4]));
        Assert.Empty(steps[5]);
        Assert.Equal(["spaghetti"], Names(recipe, steps[6]));
        Assert.Equal(["parmesan"], Names(recipe, steps[7]));
        Assert.Empty(steps[8]);
    }

    [Fact]
    public void Each_ingredient_goes_to_its_first_step_only()
    {
        var steps = StepIngredients.Assign([Line("spaghetti")], ["Boil the water.", "Cook the spaghetti.", "Serve the sauce over the spaghetti."]);

        Assert.Equal([[], [0], []], steps.Select(s => s.ToArray()).ToArray());
    }

    [Fact]
    public void Short_words_and_partial_words_do_not_match()
    {
        var steps = StepIngredients.Assign([Line("brown onion"), Line("ox tail")],
            ["Add the mince and cook until browned.", "Put it in the ox.", "Slice the onions."]);

        Assert.Empty(steps[0]);
        Assert.Empty(steps[1]);
        Assert.Equal([0], steps[2]);
    }

    [Fact]
    public void An_ingredient_no_step_mentions_belongs_to_none()
    {
        var steps = StepIngredients.Assign([Line("salt"), Line("butter")], ["Melt the butter.", "Serve."]);

        Assert.Equal([1], steps[0]);
        Assert.Empty(steps[1]);
        Assert.DoesNotContain(steps, s => s.Contains(0));
    }

    [Fact]
    public void Joining_words_in_a_name_do_not_match()
    {
        var steps = StepIngredients.Assign([Line("salt and pepper")], ["Mix the flour and water.", "Season with salt."]);

        Assert.Empty(steps[0]);
        Assert.Equal([0], steps[1]);
    }

    [Fact]
    public void Cook_plans_carry_each_steps_ingredients()
    {
        var plan = CookSamples.BolognesePlan();

        Assert.Equal([1, 2, 3], plan.Steps[0].IngredientIndexes);
        Assert.Equal([6, 7, 8], plan.Steps[4].IngredientIndexes);
        Assert.Empty(plan.Steps[8].IngredientIndexes);
        Assert.Equal("", plan.Steps[0].ClaimedByPersonId);
    }
}
