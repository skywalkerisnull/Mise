using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>Reading the start sheet's choices from its address (people: Mum 1, Dad 1, Ella ¾, Sam ½; Brisbane).</summary>
public class StartCookingQueryTests
{
    private static StartCookingChoices Resolve(StartCookingQuery q, bool roast = false, DateTimeOffset? now = null) =>
        StartCookingModel.Resolve(q, roast ? RibEye() : Bolognese(), roast ? RibEyeProfile() : null, People(), now ?? At(14, 0), Zone);

    [Fact]
    public void Everyone_eats_by_default_and_servings_follow_portions()
    {
        var c = Resolve(new StartCookingQuery());

        Assert.Equal(4, c.Eating.Count);
        Assert.Equal(4, c.AutoServings); // 3¼ portions round up
        Assert.Equal(4, c.Servings);
        Assert.False(c.ServingsOverridden);
        Assert.Equal(4, c.Request!.Servings);
    }

    [Fact]
    public void From_the_recipe_it_cooks_what_the_recipe_makes_and_for_whos_eating_when_asked()
    {
        var recipe = Bolognese();
        recipe.Servings = 30;
        StartCookingChoices Of(StartCookingQuery q) => StartCookingModel.Resolve(q, recipe, null, People(), At(14, 0), Zone);

        var written = Of(new StartCookingQuery());
        Assert.True(written.AsWritten);
        Assert.Equal(30, written.Servings);
        Assert.Equal(30, written.Request!.Servings);
        Assert.Equal(4, written.EatersServings);

        var eaters = Of(new StartCookingQuery { Makes = "eaters" });
        Assert.False(eaters.AsWritten);
        Assert.Equal(4, eaters.Servings);

        Assert.Equal(12, Of(new StartCookingQuery { Makes = "recipe", Servings = "12" }).Servings);
    }

    [Fact]
    public void Ticked_picks_count_only_when_the_sheet_showed_them_and_only_the_recipes_own()
    {
        var recipe = Bolognese();
        foreach (var (name, picked) in new[] { ("pumpkin", true), ("carrots", false) })
        {
            recipe.Ingredients.Add(new Mise.Contracts.Recipes.V1.Ingredient { Name = name, PickGroup = "Vegetables", PickedByDefault = picked });
        }

        StartCookingChoices Of(StartCookingQuery q) => StartCookingModel.Resolve(q, recipe, null, People(), At(14, 0), Zone);

        Assert.Null(Of(new StartCookingQuery()).Picks);
        Assert.Null(Of(new StartCookingQuery { Pick = ["carrots"] }).Picks); // not posted: the meal's or the defaults
        var ticked = Of(new StartCookingQuery { PicksPosted = "1", Pick = ["Carrots", "beetroot"] });
        Assert.Equal(["Carrots"], ticked.Picks!.Names);
        Assert.True(ticked.PicksPosted);
        Assert.Empty(Of(new StartCookingQuery { PicksPosted = "1" }).Picks!.Names);
        Assert.Null(StartCookingModel.Resolve(new StartCookingQuery { PicksPosted = "1", Pick = ["x"] }, Bolognese(), null, People(), At(14, 0), Zone).Picks);
    }

    private static (Mise.Contracts.Plans.V1.MealEntry Meal, Mise.Contracts.Plans.V1.MealEntry Dish, Mise.Contracts.Recipes.V1.Recipe Veg) MealWithVegetables()
    {
        var veg = new Mise.Contracts.Recipes.V1.Recipe { Id = "veg", Title = "Roast vegetables", Servings = 4 };
        veg.Ingredients.Add(new Mise.Contracts.Recipes.V1.Ingredient { Name = "olive oil" });
        foreach (var (name, picked) in new[] { ("pumpkin", true), ("parsnip", true), ("carrots", false) })
        {
            veg.Ingredients.Add(new Mise.Contracts.Recipes.V1.Ingredient { Name = name, PickGroup = "Vegetables", PickedByDefault = picked });
        }

        var meal = new Mise.Contracts.Plans.V1.MealEntry { Id = "meal", RecipeId = "bolognese" };
        var dish = new Mise.Contracts.Plans.V1.MealEntry { Id = "dish", RecipeId = "veg", WithEntryId = "meal" };
        return (meal, dish, veg);
    }

    [Fact]
    public void A_dishs_picks_come_from_the_dish_until_the_sheet_posts_them()
    {
        var (meal, dish, veg) = MealWithVegetables();

        var planned = Assert.Single(StartCookingModel.ResolveDishPicks(new StartCookingQuery(), meal, [(dish, veg)]));
        Assert.Null(planned.Picks); // the recipe's defaults
        Assert.False(planned.Posted);
        Assert.False(planned.Changed);
        Assert.True(planned.Picked(veg.Ingredients[1]));

        dish.Picks = new Mise.Contracts.Recipes.V1.IngredientPicks { Names = { "carrots" } };
        Assert.Equal(["carrots"], Assert.Single(StartCookingModel.ResolveDishPicks(new StartCookingQuery(), meal, [(dish, veg)])).Picks!.Names);

        // Posted: only this dish's values, only names in its groups, as the recipe spells them.
        var q = new StartCookingQuery { DishPicksPosted = ["dish"], DishPick = ["dish:Pumpkin", "dish:olive oil", "dish:beetroot", "other:carrots", "nonsense"] };
        var ticked = Assert.Single(StartCookingModel.ResolveDishPicks(q, meal, [(dish, veg)]));
        Assert.True(ticked.Posted);
        Assert.Equal(["pumpkin"], ticked.Picks!.Names);
        Assert.True(ticked.Changed);

        // Ticked just as planned is no change.
        Assert.False(Assert.Single(StartCookingModel.ResolveDishPicks(new StartCookingQuery { DishPicksPosted = ["dish"], DishPick = ["dish:CARROTS"] }, meal, [(dish, veg)])).Changed);
        // Nothing ticked is a pick of nothing.
        Assert.Empty(Assert.Single(StartCookingModel.ResolveDishPicks(new StartCookingQuery { DishPicksPosted = ["dish"] }, meal, [(dish, veg)])).Picks!.Names);
    }

    [Fact]
    public void Only_the_meals_own_dishes_with_pick_groups_are_offered()
    {
        var (meal, dish, veg) = MealWithVegetables();
        var elsewhere = new Mise.Contracts.Plans.V1.MealEntry { Id = "elsewhere", RecipeId = "veg", WithEntryId = "another meal" };
        var plain = new Mise.Contracts.Recipes.V1.Recipe { Id = "salad", Title = "Salad", Ingredients = { new Mise.Contracts.Recipes.V1.Ingredient { Name = "lettuce" } } };
        var salad = new Mise.Contracts.Plans.V1.MealEntry { Id = "salad-dish", RecipeId = "salad", WithEntryId = "meal" };

        var offered = StartCookingModel.ResolveDishPicks(new StartCookingQuery(), meal, [(elsewhere, veg), (salad, plain), (dish, veg)]);
        Assert.Equal(["dish"], offered.Select(d => d.Entry.Id));
    }

    [Fact]
    public void Posted_dish_picks_ride_in_the_address_and_the_start_unless_cooking_this_alone()
    {
        var (meal, dish, veg) = MealWithVegetables();
        var recipe = Bolognese();
        meal.RecipeId = recipe.Id;
        meal.Status = Mise.Contracts.Plans.V1.MealEntryStatus.Planned;
        StartCookingModel Model(StartCookingQuery q)
        {
            var choices = StartCookingModel.Resolve(q, recipe, null, People(), At(14, 0), Zone, meal);
            return new StartCookingModel(recipe, null, People(), choices, null, choices.Errors, At(14, 0), Zone)
            {
                DishPicks = StartCookingModel.ResolveDishPicks(q, meal, [(dish, veg)]),
            };
        }

        var whole = Model(new StartCookingQuery { Entry = "meal", DishPicksPosted = ["dish"], DishPick = ["dish:carrots", "dish:pumpkin"] });
        Assert.Contains(new KeyValuePair<string, string>("dpicks_posted", "dish"), whole.Fields());
        Assert.Equal(["dish:pumpkin", "dish:carrots"], whole.Fields().Where(f => f.Key == "dpick").Select(f => f.Value));
        var request = Assert.Single(whole.StartRequest()!.DishPicks);
        Assert.Equal("dish", request.MealEntryId);
        Assert.Equal(["pumpkin", "carrots"], request.Picks.Names);

        // Not posted: the dish keeps its own (nothing sent).
        Assert.Empty(Model(new StartCookingQuery { Entry = "meal" }).StartRequest()!.DishPicks);
        // This recipe alone: the dishes aren't cooked, so nothing of theirs is sent.
        var alone = Model(new StartCookingQuery { Entry = "meal", DishesPosted = "1", DishPicksPosted = ["dish"], DishPick = ["dish:carrots"] });
        Assert.Empty(alone.StartRequest()!.DishPicks);
        Assert.Empty(alone.DishPicksRequest());
    }

    [Fact]
    public void A_typed_serving_wins()
    {
        var c = Resolve(new StartCookingQuery { Servings = "5" });

        Assert.Equal(5, c.Servings);
        Assert.Equal(4, c.AutoServings);
        Assert.True(c.ServingsOverridden);
        Assert.Equal(5, c.Request!.Servings);
    }

    [Fact]
    public void A_blank_or_wild_serving_is_the_automatic_one()
    {
        Assert.Equal(4, Resolve(new StartCookingQuery { Servings = "" }).Servings);
        Assert.Equal(4, Resolve(new StartCookingQuery { Servings = "500" }).Servings);
    }

    [Fact]
    public void Nobody_ticked_is_nobody_not_everyone()
    {
        var c = Resolve(new StartCookingQuery { EatersPosted = "1", Eater = [] });

        Assert.Empty(c.Eating);
        Assert.Equal(4, c.Servings); // the recipe's own
    }

    [Fact]
    public void Ticked_people_are_the_ones_eating()
    {
        var c = Resolve(new StartCookingQuery { Makes = "eaters", EatersPosted = "1", Eater = ["mum", "nobody-here"] });

        Assert.Equal(["mum"], c.Eating);
        Assert.Equal(1, c.Servings);
    }

    [Theory]
    [InlineData("2,6")]
    [InlineData("2.6 kg")]
    [InlineData(" 2.6KG ")]
    public void Weight_accepts_a_comma_and_a_unit(string kg)
    {
        var c = Resolve(new StartCookingQuery { Kg = kg }, roast: true);

        Assert.Empty(c.Errors);
        Assert.Equal(2600, c.Request!.WeightGrams);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("40")]
    [InlineData("abc")]
    public void An_out_of_range_weight_is_a_field_error(string kg)
    {
        var c = Resolve(new StartCookingQuery { Kg = kg }, roast: true);

        Assert.Equal("Weigh it between 0.1 and 15 kg.", c.Errors["kg"]);
        Assert.Null(c.Request);
        Assert.Equal(kg, c.KgText);
    }

    [Fact]
    public void No_weight_yet_is_no_plan_and_no_error()
    {
        var c = Resolve(new StartCookingQuery(), roast: true);

        Assert.True(c.NeedsWeight);
        Assert.Null(c.Request);
        Assert.Empty(c.Errors);
    }

    [Fact]
    public void A_recipe_without_a_weighed_step_ignores_the_weight()
    {
        var c = Resolve(new StartCookingQuery { Kg = "40" });

        Assert.False(c.NeedsWeight);
        Assert.Empty(c.Errors);
        Assert.Equal(0, c.Request!.WeightGrams);
    }

    [Fact]
    public void Doneness_defaults_to_medium_rare_and_follows_the_choice()
    {
        Assert.Equal(Doneness.MediumRare, Resolve(new StartCookingQuery { Kg = "2" }, roast: true).Doneness);
        Assert.Equal(Doneness.Rare, Resolve(new StartCookingQuery { Kg = "2", Doneness = "Rare" }, roast: true).Request!.Doneness);
        Assert.Equal(Doneness.MediumRare, Resolve(new StartCookingQuery { Kg = "2", Doneness = "MediumWell" }, roast: true).Doneness); // not in this guide
    }

    [Fact]
    public void A_serve_time_already_gone_is_tomorrow()
    {
        var c = Resolve(new StartCookingQuery { When = "at", Serve = "18:30" }, now: At(21, 0));

        Assert.Equal(At(18, 30, day: 21), c.Request!.ServeTime);
        Assert.True(c.Request.ServeTomorrow);
        Assert.Null(c.Request.StartTime);
    }

    [Fact]
    public void A_serve_time_still_to_come_is_today()
    {
        var c = Resolve(new StartCookingQuery { When = "at", Serve = "18:30" });

        Assert.Equal(At(18, 30), c.Request!.ServeTime);
        Assert.False(c.Request.ServeTomorrow);
    }

    [Fact]
    public void The_default_is_6_30_until_it_has_passed()
    {
        var afternoon = Resolve(new StartCookingQuery());
        Assert.Equal("at", afternoon.When);
        Assert.Equal("18:30", afternoon.Serve);
        Assert.Equal(At(18, 30), afternoon.Request!.ServeTime);

        var evening = Resolve(new StartCookingQuery(), now: At(19, 0));
        Assert.Equal("now", evening.When);
        Assert.Null(evening.Request!.ServeTime);
    }

    [Fact]
    public void Start_now_pins_the_start_only_when_starting()
    {
        var starting = Resolve(new StartCookingQuery { When = "now", Start = 1 });
        Assert.Equal("2026-12-20T04:00:00Z", starting.PinStarted);

        var previewing = Resolve(new StartCookingQuery { When = "now" });
        Assert.Null(previewing.PinStarted);
        Assert.Equal(At(14, 0), previewing.Request!.StartTime);

        var pinned = Resolve(new StartCookingQuery { When = "now", Start = 1, Started = "2026-12-20T03:30:00Z" });
        Assert.Null(pinned.PinStarted);
        Assert.Equal(At(13, 30), pinned.Request!.StartTime);
    }

    // Dad is signed in.
    private static IReadOnlyList<Mise.Contracts.Household.V1.Person> WithMe()
    {
        var people = People();
        people.Single(p => p.Id == "dad").IsMe = true;
        return people;
    }

    private static StartCookingChoices ResolveAsDad(StartCookingQuery q, Mise.Contracts.Plans.V1.MealEntry? entry = null) =>
        StartCookingModel.Resolve(q, Bolognese(), null, WithMe(), At(14, 0), Zone, entry);

    private static Mise.Contracts.Plans.V1.MealEntry Entry()
    {
        var e = new Mise.Contracts.Plans.V1.MealEntry
        {
            Id = "e1", RecipeId = "r1", Date = "2026-12-20", Slot = Mise.Contracts.Plans.V1.MealSlot.Dinner, Servings = 5, ServingsFixed = true,
            ExtraToFreeze = 4, Kind = Mise.Contracts.Plans.V1.MealKind.Recipe, Status = Mise.Contracts.Plans.V1.MealEntryStatus.Planned,
        };
        e.EatingIds.AddRange(["mum", "dad", "ella"]);
        return e;
    }

    [Fact]
    public void Cooking_defaults_to_me()
    {
        var c = ResolveAsDad(new StartCookingQuery());

        Assert.Equal(["dad"], c.Cooking);
        Assert.False(c.CooksPosted);
        Assert.Equal(0, c.Extra);
        Assert.Null(c.EntryId);

        Assert.Equal(["mum", "ella"], ResolveAsDad(new StartCookingQuery { CooksPosted = "1", Cook = ["mum", "ella", "nobody-here"] }).Cooking);
    }

    [Fact]
    public void Nobody_cooking_posted_means_just_me()
    {
        // The API adds the caller to every session they start, so nobody ticked is just you.
        var c = ResolveAsDad(new StartCookingQuery { CooksPosted = "1", Cook = [] });

        Assert.Equal(["dad"], c.Cooking);
    }

    [Fact]
    public void A_meal_entry_prefills_eaters_servings_and_extra()
    {
        var c = ResolveAsDad(new StartCookingQuery { Entry = "e1" }, Entry());

        Assert.Equal("e1", c.EntryId);
        Assert.Equal(["mum", "dad", "ella"], c.Eating);
        Assert.Equal(5, c.Servings);
        Assert.False(c.ServingsOverridden);
        Assert.Equal(4, c.Extra);
        Assert.Equal(5, c.Request!.Servings);
        Assert.Equal(4, c.Request.Extra);

        // The sheet posts its eaters back: the same people keep the meal's servings; others work them out.
        var same = ResolveAsDad(new StartCookingQuery { Entry = "e1", EatersPosted = "1", Eater = ["mum", "dad", "ella"], Extra = "4" }, Entry());
        Assert.Equal(5, same.Servings);
        var fewer = ResolveAsDad(new StartCookingQuery { Entry = "e1", EatersPosted = "1", Eater = ["mum"], Extra = "2" }, Entry());
        Assert.Equal(1, fewer.Servings);
        Assert.Equal(2, fewer.Extra);
        Assert.Equal(3, ResolveAsDad(new StartCookingQuery { Entry = "e1", Servings = "3" }, Entry()).Servings);
    }

    [Theory]
    [InlineData("0", 0)]
    [InlineData("100", 100)]
    [InlineData("", 0)]
    public void Extra_is_0_to_100(string extra, int expected)
    {
        var c = ResolveAsDad(new StartCookingQuery { Extra = extra });
        Assert.Equal(expected, c.Extra);
        Assert.Empty(c.Errors);

        foreach (var wild in new[] { "-1", "101", "lots" })
        {
            var bad = ResolveAsDad(new StartCookingQuery { Extra = wild });
            Assert.Equal("Freeze between 0 and 100 extra portions.", bad.Errors["extra"]);
            Assert.Null(bad.Request);
        }
    }

    [Fact]
    public void The_address_keeps_the_cooks_the_extra_and_the_meal()
    {
        var q = new StartCookingQuery { CooksPosted = "1", Cook = ["dad", "ella"], Extra = "4", Entry = "e1", Week = "2026-12-19", When = "at", Serve = "18:30" };
        var model = new StartCookingModel(Bolognese(), null, WithMe(), ResolveAsDad(q, Entry()), null, new Dictionary<string, string>(), At(14, 0), Zone);

        Assert.Equal("/recipes/r1/prep?cooks_posted=1&cook=dad&cook=ella&extra=4&entry=e1&week=2026-12-19&when=at&serve=18%3A30",
            model.Url(start: false));
    }

    [Fact]
    public void The_address_keeps_every_choice()
    {
        var q = new StartCookingQuery { EatersPosted = "1", Eater = ["mum", "dad"], Servings = "3", Kg = "2,6", Doneness = "Rare", When = "at", Serve = "18:00" };
        var model = new StartCookingModel(RibEye(), RibEyeProfile(), People(), Resolve(q, roast: true), null, new Dictionary<string, string>(), At(14, 0), Zone);

        Assert.Equal("/recipes/r2/prep?eaters_posted=1&eater=mum&eater=dad&servings=3&kg=2%2C6&doneness=Rare&when=at&serve=18%3A00&start=1",
            model.Url(start: true));
        Assert.Equal("/recipes/r2/_prep-sheet?eaters_posted=1&eater=mum&eater=dad&kg=2%2C6&doneness=Rare&when=now",
            model.Url(start: false, path: "_prep-sheet", when: "now", resetServings: true));
    }
}
