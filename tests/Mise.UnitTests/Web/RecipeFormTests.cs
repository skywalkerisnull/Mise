using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>The recipe editor's step rows: commands move, add and delete rows, and each row keeps its own timer.</summary>
public class RecipeFormTests
{
    private static RecipeForm Rows(params StepRow[] rows) => new() { Title = "Bolognese", Steps = [.. rows] };
    private static StepRow Row(string text, StepTimingKind rule = StepTimingKind.None, int? minutes = null) =>
        new() { Text = text, Rule = rule, Minutes = minutes };

    private static (string, StepTimingKind, int?)[] Shape(RecipeForm form) =>
        [.. form.Steps.Select(s => (s.Text, s.Rule, s.Minutes))];

    [Fact]
    public void Moving_a_step_moves_its_timer()
    {
        var form = Rows(Row("A"), Row("B", StepTimingKind.Fixed, 8));

        form.Command = "up:1";
        Assert.True(form.ApplyCommand());
        Assert.Equal([("B", StepTimingKind.Fixed, 8), ("A", StepTimingKind.None, null)], Shape(form));
        Assert.Null(form.Command);

        form.Command = "down:0";
        Assert.True(form.ApplyCommand());
        Assert.Equal([("A", StepTimingKind.None, null), ("B", StepTimingKind.Fixed, 8)], Shape(form));
    }

    [Fact]
    public void Deleting_a_step_takes_its_timer_with_it()
    {
        var form = Rows(Row("A", StepTimingKind.Fixed, 5), Row("B", StepTimingKind.Fixed, 8));
        form.Command = "delete:0";
        Assert.True(form.ApplyCommand());
        Assert.Equal([("B", StepTimingKind.Fixed, 8)], Shape(form));
    }

    [Fact]
    public void Deleting_the_last_step_leaves_a_blank_row()
    {
        var form = Rows(Row("A", StepTimingKind.Fixed, 8));
        form.Command = "delete:0";
        Assert.True(form.ApplyCommand());
        Assert.Equal([("", StepTimingKind.None, null)], Shape(form));
    }

    [Fact]
    public void Blank_rows_are_not_saved()
    {
        var form = Rows(Row("A"), Row(""), Row("  ", StepTimingKind.Fixed, 8));
        var recipe = form.ToRecipe("", []);
        Assert.Single(recipe.Method);
        Assert.Equal("A", recipe.Method[0].Text);
        Assert.Empty(recipe.Steps);
    }

    [Fact]
    public void Rules_are_written_with_only_their_own_fields()
    {
        var form = Rows(
            new StepRow { Text = " Soften ", Rule = StepTimingKind.Fixed, Minutes = 8, MinutesPerKg = 22, PlusMinutes = 20, Stage = RoastStage.Rest },
            new StepRow { Text = "Roast", Rule = StepTimingKind.PerKg, Minutes = 8, MinutesPerKg = 22, PlusMinutes = null },
            new StepRow { Text = "Rest", Rule = StepTimingKind.RoastGuide, Minutes = 8, Stage = RoastStage.Rest },
            new StepRow { Text = "Serve", Rule = StepTimingKind.None, Minutes = 8 },
            new StepRow { Text = "Simmer", Rule = StepTimingKind.Fixed, Minutes = null });

        var method = form.ToRecipe("", []).Method;

        Assert.Equal("Soften", method[0].Text);
        Assert.Equal(new StepTiming { Kind = StepTimingKind.Fixed, Minutes = 8 }, method[0].Timing);
        Assert.Equal(new StepTiming { Kind = StepTimingKind.PerKg, MinutesPerKg = 22 }, method[1].Timing);
        Assert.Equal(new StepTiming { Kind = StepTimingKind.RoastGuide, RoastStage = RoastStage.Rest }, method[2].Timing);
        Assert.Equal(new StepTiming { Kind = StepTimingKind.None }, method[3].Timing);
        // A fixed timer left blank is sent as 0 minutes, so the API refuses it with the step's number.
        Assert.Equal(new StepTiming { Kind = StepTimingKind.Fixed }, method[4].Timing);
    }

    [Fact]
    public void Add_appends_a_blank_row()
    {
        var form = Rows(Row("A", StepTimingKind.Fixed, 8));
        form.Command = "add";
        Assert.True(form.ApplyCommand());
        Assert.Equal([("A", StepTimingKind.Fixed, 8), ("", StepTimingKind.None, null)], Shape(form));
    }

    [Fact]
    public void Unknown_or_out_of_range_commands_change_nothing()
    {
        foreach (var command in new[] { "up:0", "down:1", "delete:9", "up:-1", "delete:x" })
        {
            var form = Rows(Row("A"), Row("B", StepTimingKind.Fixed, 8));
            form.Command = command;
            Assert.True(form.ApplyCommand(), command);
            Assert.Equal([("A", StepTimingKind.None, null), ("B", StepTimingKind.Fixed, 8)], Shape(form));
        }

        var dropped = Rows(Row("A"));
        dropped.Command = "drop";
        Assert.False(dropped.ApplyCommand());
        Assert.Equal([("A", StepTimingKind.None, null)], Shape(dropped));

        var save = Rows(Row("A"));
        Assert.False(save.ApplyCommand());
    }

    [Fact]
    public void From_a_recipe_without_method_reads_its_steps()
    {
        var draft = new Recipe { Title = "Imported", Servings = 4 };
        draft.Steps.AddRange(["a", "b"]);

        var form = RecipeForm.From(draft);

        Assert.Equal([("a", StepTimingKind.None, null), ("b", StepTimingKind.None, null), ("", StepTimingKind.None, null)], Shape(form));
    }

    [Fact]
    public void From_a_recipe_with_method_reads_its_rules()
    {
        var recipe = new Recipe { Title = "Roast", Servings = 4 };
        recipe.Method.Add(new RecipeStep { Text = "Soften", Timing = StepTimingTextTests.Fixed(8) });
        recipe.Method.Add(new RecipeStep { Text = "Roast", Timing = StepTimingTextTests.PerKg(22, 20) });
        recipe.Method.Add(new RecipeStep { Text = "Rest", Timing = StepTimingTextTests.Guide(RoastStage.Rest) });
        recipe.Steps.AddRange(["Soften", "Roast", "Rest"]);

        var form = RecipeForm.From(recipe);

        Assert.Equal(4, form.Steps.Count);
        Assert.Equal((StepTimingKind.Fixed, 8), (form.Steps[0].Rule, form.Steps[0].Minutes));
        Assert.Equal((StepTimingKind.PerKg, 22.0, 20), (form.Steps[1].Rule, form.Steps[1].MinutesPerKg, form.Steps[1].PlusMinutes));
        Assert.Equal((StepTimingKind.RoastGuide, RoastStage.Rest), (form.Steps[2].Rule, form.Steps[2].Stage));
        Assert.Equal(RoastStage.Oven, form.Steps[0].Stage);
        Assert.Equal("", form.Steps[3].Text);
    }

    [Fact]
    public void A_new_form_has_one_blank_row()
    {
        Assert.Equal([("", StepTimingKind.None, null)], Shape(RecipeForm.New()));
    }

    [Fact]
    public void The_batch_cooking_flag_travels_through_the_form()
    {
        var form = RecipeForm.From(new Recipe { Title = "Lasagne", Servings = 6, Batchable = true });
        Assert.True(form.Batchable);

        form.Batchable = false;
        Assert.False(form.ToRecipe("id", []).Batchable);
        form.Batchable = true;
        Assert.True(form.ToRecipe("id", []).Batchable);
    }

    [Fact]
    public void A_step_keeps_what_it_cooks_in_both_ways()
    {
        var recipe = new Recipe { Title = "Wedges", Servings = 4 };
        recipe.Method.Add(new RecipeStep { Text = "Bake", Timing = new StepTiming { Kind = StepTimingKind.Fixed, Minutes = 30 }, Appliance = Appliance.Oven, Celsius = 200 });
        recipe.Method.Add(new RecipeStep { Text = "Crisp", Appliance = Appliance.AirFryer });
        recipe.Method.Add(new RecipeStep { Text = "Serve" });

        var form = RecipeForm.From(recipe);

        Assert.Equal((Appliance.Oven, 200), (form.Steps[0].Appliance, form.Steps[0].Celsius));
        Assert.Equal((Appliance.AirFryer, (int?)null), (form.Steps[1].Appliance, form.Steps[1].Celsius));
        Assert.Equal((Appliance.Unspecified, (int?)null), (form.Steps[2].Appliance, form.Steps[2].Celsius));

        var back = form.ToRecipe("id", []);
        Assert.Equal([(Appliance.Oven, 200), (Appliance.AirFryer, 0), (Appliance.Unspecified, 0)], back.Method.Select(s => (s.Appliance, s.Celsius)));
    }

    [Fact]
    public void A_temperature_left_with_no_appliance_is_dropped()
    {
        var form = Rows(new StepRow { Text = "Simmer", Appliance = Appliance.Unspecified, Celsius = 180 });
        var step = Assert.Single(form.ToRecipe("", []).Method);
        Assert.Equal((Appliance.Unspecified, 0), (step.Appliance, step.Celsius));
    }

    [Fact]
    public void Moving_a_step_moves_its_appliance()
    {
        var form = Rows(Row("A"), new StepRow { Text = "B", Appliance = Appliance.Oven, Celsius = 220 });
        form.Command = "up:1";
        Assert.True(form.ApplyCommand());
        Assert.Equal([("B", Appliance.Oven, (int?)220), ("A", Appliance.Unspecified, null)], form.Steps.Select(s => (s.Text, s.Appliance, s.Celsius)));
    }
}
