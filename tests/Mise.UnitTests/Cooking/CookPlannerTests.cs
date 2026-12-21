using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;

namespace Mise.UnitTests.Cooking;

public class CookPlannerTests
{
    private static readonly TimeSpan Brisbane = TimeSpan.FromHours(10);

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 20, hour, minute, 0, Brisbane);

    private static RecipeStep Step(string text, StepTimingKind kind = StepTimingKind.None, int minutes = 0, double perKg = 0, int plus = 0,
        RoastStage stage = RoastStage.Unspecified) =>
        new() { Text = text, Timing = new StepTiming { Kind = kind, Minutes = minutes, MinutesPerKg = perKg, PlusMinutes = plus, RoastStage = stage } };

    private static Ingredient Line(double? quantity, string unit, string name, string note = "")
    {
        var i = new Ingredient { Unit = unit, Name = name, Note = note, OriginalText = $"{quantity} {unit} {name}".Trim() };
        if (quantity is { } q) i.Quantity = q;
        return i;
    }

    // SCREENS-SPEC's bolognese: serves 4, prep 20 + cook 60, fixed 8/8/45/10 on steps 3/4/6/7.
    private static Recipe Bolognese(int prep = 20, int cook = 60)
    {
        var r = new Recipe { Id = "bolognese", Title = "Spaghetti bolognese", Servings = 4, PrepMinutes = prep, CookMinutes = cook };
        r.Ingredients.Add(Line(500, "g", "beef mince"));
        r.Ingredients.Add(Line(400, "g", "spaghetti"));
        r.Ingredients.Add(Line(null, "", "parmesan", "to serve"));
        r.Method.Add(Step("Dice the onion, carrot and celery."));
        r.Method.Add(Step("Heat the oil in a heavy pot."));
        r.Method.Add(Step("Soften the vegetables.", StepTimingKind.Fixed, 8));
        r.Method.Add(Step("Brown the mince.", StepTimingKind.Fixed, 8));
        r.Method.Add(Step("Add the tomatoes and stock."));
        r.Method.Add(Step("Simmer, lid ajar.", StepTimingKind.Fixed, 45));
        r.Method.Add(Step("Cook the spaghetti.", StepTimingKind.Fixed, 10));
        r.Method.Add(Step("Drain and toss with the sauce."));
        r.Method.Add(Step("Serve with parmesan."));
        return r;
    }

    private static RoastProfile RibEyeProfile() => new()
    {
        Id = "rib-eye", Name = "Beef: rolled rib eye", OvenC = 180, BenchMinutes = 60, InitialMinutes = 20, InitialNote = "220°C to brown",
        RestMinutes = 20,
        Timings = { new RoastTiming { Doneness = Doneness.MediumRare, MinutesPerKg = 22, TargetCoreC = 54 } },
    };

    // As m-recipe-roast: bench, two untimed, oven, potatoes 50 min beside the beef, rest, carve.
    private static Recipe RibEye()
    {
        var r = new Recipe { Id = "roast", Title = "Rib eye roast", Servings = 6, RoastProfileId = "rib-eye" };
        r.Method.Add(Step("Out of the fridge", StepTimingKind.RoastGuide, stage: RoastStage.Bench));
        r.Method.Add(Step("Season it all over."));
        r.Method.Add(Step("Heat the oven to 220 °C."));
        r.Method.Add(Step("Into the oven", StepTimingKind.RoastGuide, stage: RoastStage.Oven));
        r.Method.Add(Step("Roast the potatoes beside the beef.", StepTimingKind.Fixed, 50));
        r.Method.Add(Step("Out to rest", StepTimingKind.RoastGuide, stage: RoastStage.Rest));
        r.Method.Add(Step("Carve and serve"));
        return r;
    }

    private static CookPlanInput Input(Recipe recipe, RoastProfile? profile = null, int servings = 0, int grams = 0,
        Doneness doneness = Doneness.Unspecified, DateTimeOffset? serve = null, DateTimeOffset? start = null) =>
        new(recipe, profile, servings, grams, doneness, serve, start, At(12, 0));

    private static DateTimeOffset StartOf(CookPlan plan, int number) =>
        plan.Steps.Single(s => s.Number == number).StartTime.ToDateTimeOffset();

    [Fact]
    public void Bolognese_works_back_from_6_30_and_starts_at_prep_plus_cook()
    {
        var plan = CookPlanner.Plan(Input(Bolognese(), serve: At(18, 30)));

        Assert.Equal(At(18, 30), StartOf(plan, 9));
        Assert.Equal(At(18, 20), StartOf(plan, 7));
        Assert.Equal(At(17, 35), StartOf(plan, 6));
        Assert.Equal(At(17, 35), StartOf(plan, 5));
        Assert.Equal(At(17, 27), StartOf(plan, 4));
        Assert.Equal(At(17, 19), StartOf(plan, 3));
        Assert.Equal(At(17, 10), StartOf(plan, 2));
        Assert.Equal(At(17, 10), StartOf(plan, 1));
        Assert.Equal(At(17, 10), plan.StartTime.ToDateTimeOffset());
        Assert.Equal(At(18, 30), plan.ServeTime.ToDateTimeOffset());
        Assert.Equal(80, plan.TotalMinutes);
        Assert.Equal(new[] { 0, 0, 8, 8, 0, 45, 10, 0, 0 }, plan.Steps.Select(s => s.Minutes));
        Assert.Null(plan.Roast);
        Assert.Equal(0, plan.WeightGrams);
    }

    [Fact]
    public void Without_prep_and_cook_times_the_plan_starts_at_the_first_step()
    {
        var plan = CookPlanner.Plan(Input(Bolognese(prep: 0, cook: 0), serve: At(18, 30)));

        Assert.Equal(At(17, 19), plan.StartTime.ToDateTimeOffset());
        Assert.Equal(At(17, 19), StartOf(plan, 1));
        Assert.Equal(71, plan.TotalMinutes);
    }

    [Fact]
    public void Ingredients_scale_by_servings()
    {
        var plan = CookPlanner.Plan(Input(Bolognese(), servings: 5, serve: At(18, 30)));

        Assert.Equal(5, plan.Servings);
        Assert.Equal(1.25, plan.Scale);
        Assert.Equal(625, plan.Ingredients[0].Quantity);
        Assert.Equal(500, plan.Ingredients[1].Quantity);
        Assert.False(plan.Ingredients[2].HasQuantity);
        Assert.Equal("parmesan", plan.Ingredients[2].Name);
    }

    [Fact]
    public void Servings_default_to_the_recipes()
    {
        var plan = CookPlanner.Plan(Input(Bolognese(), serve: At(18, 30)));

        Assert.Equal(4, plan.Servings);
        Assert.Equal(1, plan.Scale);
        Assert.Equal(500, plan.Ingredients[0].Quantity);
    }

    [Fact]
    public void Rib_eye_sample_matches_the_render()
    {
        var plan = CookPlanner.Plan(Input(RibEye(), RibEyeProfile(), grams: 2600, doneness: Doneness.MediumRare, serve: At(18, 30)));

        Assert.Equal(77, plan.Roast.OvenMinutes);
        Assert.Equal(At(15, 53), StartOf(plan, 1));
        Assert.Equal(60, plan.Steps[0].Minutes);
        Assert.Equal(At(16, 53), StartOf(plan, 4));
        Assert.Equal(77, plan.Steps[3].Minutes);
        Assert.Equal(At(18, 10), StartOf(plan, 6));
        Assert.Equal(20, plan.Steps[5].Minutes);
        Assert.Equal(At(17, 20), StartOf(plan, 5));
        Assert.Equal(50, plan.Steps[4].Minutes);
        Assert.Equal(At(18, 30), StartOf(plan, 7));
        Assert.Equal(At(15, 53), plan.StartTime.ToDateTimeOffset());
        Assert.Equal(157, plan.TotalMinutes);
        Assert.Equal(2600, plan.WeightGrams);
        Assert.Equal(Doneness.MediumRare, plan.Doneness);
    }

    [Fact]
    public void Per_kg_steps_use_the_weight()
    {
        var recipe = new Recipe { Id = "r", Title = "Lamb", Servings = 4 };
        recipe.Method.Add(Step("Roast", StepTimingKind.PerKg, perKg: 22, plus: 20));
        recipe.Method.Add(Step("Roast again", StepTimingKind.PerKg, perKg: 22));

        var plan = CookPlanner.Plan(Input(recipe, grams: 2600, serve: At(18, 30)));

        Assert.Equal(77, plan.Steps[0].Minutes);
        Assert.Equal("22 min per kg × 2.6 kg + 20 min", plan.Steps[0].TimingNote);
        Assert.Equal(57, plan.Steps[1].Minutes);
        Assert.Equal("22 min per kg × 2.6 kg", plan.Steps[1].TimingNote);
    }

    [Fact]
    public void Start_now_works_forward()
    {
        var plan = CookPlanner.Plan(Input(Bolognese(), start: At(15, 0)));

        Assert.Equal(At(15, 0), plan.StartTime.ToDateTimeOffset());
        Assert.Equal(At(16, 20), plan.ServeTime.ToDateTimeOffset());
        Assert.Equal(At(16, 10), StartOf(plan, 7));
    }

    [Fact]
    public void With_neither_time_it_starts_now()
    {
        var plan = CookPlanner.Plan(Input(Bolognese()));

        Assert.Equal(At(12, 0), plan.StartTime.ToDateTimeOffset());
        Assert.Equal(At(13, 20), plan.ServeTime.ToDateTimeOffset());
    }

    [Fact]
    public void A_guide_without_roast_guide_steps_still_gets_a_roast_plan()
    {
        var recipe = new Recipe { Id = "r", Title = "Rib eye", Servings = 6, RoastProfileId = "rib-eye", Steps = { "Season", "Roast" } };
        recipe.Method.Add(Step("Season"));
        recipe.Method.Add(Step("Roast"));

        var plan = CookPlanner.Plan(Input(recipe, RibEyeProfile(), grams: 2600, serve: At(18, 30)));

        Assert.NotNull(plan.Roast);
        Assert.Equal(77, plan.Roast.OvenMinutes);
        Assert.Equal(At(15, 53), plan.StartTime.ToDateTimeOffset());
        Assert.All(plan.Steps, s =>
        {
            Assert.Equal(0, s.Minutes);
            Assert.Equal(At(15, 53), s.StartTime.ToDateTimeOffset());
        });
    }

    [Fact]
    public void Roast_guide_steps_without_a_guide_are_untimed()
    {
        var recipe = RibEye();
        recipe.RoastProfileId = "";

        var input = Input(recipe, profile: null, grams: 2600, serve: At(18, 30));
        Assert.Empty(CookPlanner.Validate(input));
        var plan = CookPlanner.Plan(input);

        Assert.Null(plan.Roast);
        Assert.Equal(new[] { 0, 0, 0, 0, 50, 0, 0 }, plan.Steps.Select(s => s.Minutes));
        Assert.Equal(At(17, 40), StartOf(plan, 5));
        Assert.Equal(At(17, 40), plan.StartTime.ToDateTimeOffset());
    }

    [Fact]
    public void Weight_is_required_only_when_needed()
    {
        Assert.False(CookPlanner.NeedsWeight(Bolognese()));
        Assert.True(CookPlanner.NeedsWeight(RibEye()));
        Assert.Empty(CookPlanner.Validate(Input(Bolognese(), serve: At(18, 30))));
        Assert.Equal("Weigh it between 0.1 and 15 kg.",
            CookPlanner.Validate(Input(RibEye(), RibEyeProfile(), serve: At(18, 30)))["weight_grams"]);
        Assert.Contains("weight_grams", CookPlanner.Validate(Input(RibEye(), RibEyeProfile(), grams: 16000, serve: At(18, 30))).Keys);
        Assert.Empty(CookPlanner.Validate(Input(RibEye(), RibEyeProfile(), grams: 2600, serve: At(18, 30))));
    }

    [Fact]
    public void Serve_and_start_time_together_are_refused() =>
        Assert.Equal("Give a serve time or a start time, not both.",
            CookPlanner.Validate(Input(Bolognese(), serve: At(18, 30), start: At(17, 0)))["serve_time"]);

    [Fact]
    public void Servings_out_of_range_are_refused()
    {
        Assert.Equal("Servings must be between 1 and 100.", CookPlanner.Validate(Input(Bolognese(), servings: 101))["servings"]);
        Assert.Contains("servings", CookPlanner.Validate(Input(Bolognese(), servings: -1)).Keys);
    }

    [Fact]
    public void A_doneness_the_guide_lacks_is_refused() =>
        Assert.Equal("This guide covers medium rare.",
            CookPlanner.Validate(Input(RibEye(), RibEyeProfile(), grams: 2600, doneness: Doneness.WellDone))["doneness"]);

    [Theory]
    [InlineData(Doneness.MediumRare, "Medium rare")]
    [InlineData(Doneness.MediumWell, "Medium well")]
    public void Doneness_names_follow_the_renders(Doneness doneness, string name) =>
        Assert.Equal(name, RoastCalculator.DonenessName(doneness));

    [Fact]
    public void A_meals_dishes_are_one_set_of_steps_ready_together()
    {
        var sauce = new Recipe { Id = "sauce", Title = "Pepper sauce", Servings = 2 };
        sauce.Ingredients.Add(Line(100, "ml", "cream"));
        sauce.Method.Add(Step("Crush the pepper."));
        sauce.Method.Add(Step("Simmer the cream.", StepTimingKind.Fixed, 30));
        var main = new CookPlanInput(Bolognese(prep: 0, cook: 0), null, 8, 0, Doneness.Unspecified, At(18, 30), null, At(12, 0));
        var dish = main with { Recipe = sauce, Servings = 4 };

        var plan = CookPlanner.Together(main, [dish]);

        Assert.Equal(Enumerable.Range(1, 11), plan.Steps.Select(s => s.Number));
        // Each recipe's own order is kept, and every step is at the time it has by itself.
        foreach (var (title, alone) in new[] { ("Spaghetti bolognese", CookPlanner.Plan(main)), ("Pepper sauce", CookPlanner.Plan(dish)) })
        {
            Assert.Equal(alone.Steps.Select(s => (s.Text, s.StartTime)), plan.Steps.Where(s => s.Dish == title).Select(s => (s.Text, s.StartTime)));
        }

        var simmer = plan.Steps.Single(s => s.Text == "Simmer the cream.");
        Assert.Equal(At(18, 0), simmer.StartTime.ToDateTimeOffset());
        Assert.Equal(("cream", 200d), (plan.Ingredients[simmer.IngredientIndexes.Single()].Name, plan.Ingredients[3].Quantity));
        Assert.Equal([("Spaghetti bolognese", 8, 2d, 3), ("Pepper sauce", 4, 2d, 1)], plan.Dishes.Select(d => (d.Title, d.Servings, d.Scale, d.IngredientCount)));
        Assert.Equal(CookPlanner.Plan(main), CookPlanner.Together(main, []));
    }

    [Fact]
    public void Starting_now_the_longest_dish_sets_when_we_eat()
    {
        var quick = new Recipe { Id = "q", Title = "Toast", Servings = 1 };
        quick.Method.Add(Step("Toast.", StepTimingKind.Fixed, 5));
        var slow = new Recipe { Id = "s", Title = "Beans", Servings = 1 };
        slow.Method.Add(Step("Simmer.", StepTimingKind.Fixed, 90));
        var main = new CookPlanInput(quick, null, 1, 0, Doneness.Unspecified, null, At(17, 0), At(12, 0));

        var plan = CookPlanner.Together(main, [main with { Recipe = slow }]);

        Assert.Equal((At(17, 0), At(18, 30), 90), (plan.StartTime.ToDateTimeOffset(), plan.ServeTime.ToDateTimeOffset(), plan.TotalMinutes));
        Assert.Equal(["Simmer.", "Toast."], plan.Steps.Select(s => s.Text));
    }

    // The family's whiteboard: rib eye browned at 220 then 160 until 5:30, vegetables in with it at 5:00 and the oven up to 200 when
    // it comes out, zucchini in the air fryer at 5:45, eat at 6.
    private static (CookPlanInput Main, CookPlanInput[] Dishes) Whiteboard(params Recipe[] more)
    {
        var profile = new RoastProfile
        {
            Id = "ours", Name = "Rib eye, 160 fan-forced", OvenC = 160, BenchMinutes = 20, InitialMinutes = 15, InitialNote = "220°C fan-forced to brown", RestMinutes = 30,
            Timings = { new RoastTiming { Doneness = Doneness.Medium, MinutesPerKg = 60, TargetCoreC = 65 } },
        };
        var beef = new Recipe { Id = "beef", Title = "Rib eye", Servings = 6, RoastProfileId = "ours" };
        beef.Method.Add(Step("In it goes", StepTimingKind.RoastGuide, stage: RoastStage.Oven));
        beef.Method.Add(Step("Rest", StepTimingKind.RoastGuide, stage: RoastStage.Rest));
        var veg = new Recipe { Id = "veg", Title = "Roast vegetables", Servings = 6 };
        veg.Method.Add(Heat(Step("In with the beef.", StepTimingKind.Fixed, 30), Appliance.Oven, 0));
        veg.Method.Add(Heat(Step("Crisp them up.", StepTimingKind.Fixed, 30), Appliance.Oven, 200));
        var zucchini = new Recipe { Id = "zucchini", Title = "Zucchini", Servings = 6 };
        zucchini.Method.Add(Heat(Step("Air fry.", StepTimingKind.Fixed, 15), Appliance.AirFryer, 180));
        var main = Input(beef, profile, grams: 2900, doneness: Doneness.Medium, serve: At(18, 0));
        return (main, [.. new[] { veg, zucchini }.Concat(more).Select(r => main with { Recipe = r, Profile = null, WeightGrams = 0, Doneness = Doneness.Unspecified })]);
    }

    private static RecipeStep Heat(RecipeStep step, Appliance appliance, int celsius)
    {
        step.Appliance = appliance;
        step.Celsius = celsius;
        return step;
    }

    private static string Said(HeatChange h) => $"{h.Time.ToDateTimeOffset().ToOffset(Brisbane):HH:mm} {h.Appliance} {h.FromCelsius}->{h.Celsius} {h.Dish}";

    [Fact]
    public void The_oven_goes_up_when_the_roast_comes_out_and_everything_goes_off_at_dinner()
    {
        var (main, dishes) = Whiteboard();
        var plan = CookPlanner.Together(main, dishes);

        // The roast's own steps already say on at 220 and down to 160; what's left is the vegetables' 200 and the air fryer.
        Assert.Equal(["17:30 Oven 160->200 Roast vegetables", "17:42 AirFryer 0->180 Zucchini", "18:00 Oven 200->0 Roast vegetables", "18:00 AirFryer 180->0 Zucchini"],
            plan.Heat.Select(Said));
        Assert.Empty(plan.Clashes);
        Assert.Equal(Appliance.Oven, plan.Steps.Single(s => s.Text == "Crisp them up.").Appliance);
    }

    [Fact]
    public void A_dish_wanting_the_oven_hotter_while_the_roast_is_in_is_a_clash_and_changes_nothing()
    {
        var pie = new Recipe { Id = "pie", Title = "Pie", Servings = 6 };
        pie.Method.Add(Heat(Step("Bake.", StepTimingKind.Fixed, 45), Appliance.Oven, 190));
        var (main, dishes) = Whiteboard(pie);
        var plan = CookPlanner.Together(main, dishes);

        Assert.Equal(["Pie 190 / Rib eye 160", "Roast vegetables 200 / Pie 190"], plan.Clashes.Select(c => $"{c.Dish} {c.Celsius} / {c.WithDish} {c.WithCelsius}"));
        Assert.DoesNotContain(plan.Heat, h => h.Appliance == Appliance.Oven && h.Celsius > 0);
    }

    [Fact]
    public void A_recipe_alone_turns_its_oven_on_early_enough_to_heat()
    {
        var bake = new Recipe { Id = "bake", Title = "Bake", Servings = 4 };
        bake.Method.Add(Heat(Step("Bake.", StepTimingKind.Fixed, 40), Appliance.Oven, 180));
        var plan = CookPlanner.Plan(Input(bake, serve: At(18, 0)));

        Assert.Equal(["17:00 Oven 0->180 Bake", "18:00 Oven 180->0 Bake"], plan.Heat.Select(Said));
    }

    [Fact]
    public void Only_the_picked_lines_of_a_pick_group_are_cooked_and_steps_name_only_those()
    {
        var veg = new Recipe { Id = "veg", Title = "Roast vegetables", Servings = 6 };
        foreach (var (name, picked, group) in new[] { ("olive oil", false, ""), ("pumpkin", true, "Vegetables"), ("parsnip", true, "Vegetables"), ("carrot", false, "Vegetables") })
        {
            var line = Line(1, "", name);
            line.PickGroup = group;
            line.PickedByDefault = picked;
            veg.Ingredients.Add(line);
        }

        veg.Method.Add(Step("Toss the pumpkin, parsnip and carrot in olive oil."));
        var defaults = CookPlanner.Plan(Input(veg, serve: At(18, 0)));
        Assert.Equal(["olive oil", "pumpkin", "parsnip"], defaults.Ingredients.Select(i => i.Name));

        var picks = new IngredientPicks();
        picks.Names.AddRange(["Carrot", "pumpkin", "beetroot"]);
        var chosen = CookPlanner.Plan(Input(veg, serve: At(18, 0)) with { Picks = picks });
        Assert.Equal(["olive oil", "pumpkin", "carrot"], chosen.Ingredients.Select(i => i.Name));
        Assert.Equal([0, 1, 2], chosen.Steps[0].IngredientIndexes);
    }
}
