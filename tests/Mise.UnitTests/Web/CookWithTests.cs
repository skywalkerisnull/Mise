using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>The start sheet's "Cook with…": other recipes cooked with this one when no planned meal is being cooked.</summary>
public class CookWithTests
{
    private static Recipe Veg()
    {
        var veg = new Recipe { Id = "veg", Title = "Roast vegetables", Servings = 4 };
        veg.Ingredients.Add(new Ingredient { Name = "olive oil" });
        foreach (var (name, picked) in new[] { ("pumpkin", true), ("parsnip", true), ("carrots", false) })
        {
            veg.Ingredients.Add(new Ingredient { Name = name, PickGroup = "Vegetables", PickedByDefault = picked });
        }

        return veg;
    }

    private static Recipe Gravy() => new() { Id = "gravy", Title = "Gravy", Servings = 4, Ingredients = { new Ingredient { Name = "flour" } } };

    private static SavedMeal Dinner(string mainId) => new()
    {
        Id = "dinner", Name = "Roast rib eye dinner",
        Dishes =
        {
            new SavedDish { RecipeId = mainId, Title = "Rib eye" },
            new SavedDish { RecipeId = "veg", Title = "Roast vegetables" },
            new SavedDish { RecipeId = "", Title = "Steamed greens" },
            new SavedDish { RecipeId = "gravy", Title = "Gravy" },
        },
    };

    [Fact]
    public void A_saved_meal_adds_its_other_recipes_after_those_on_the_sheet_and_a_picked_side_comes_last()
    {
        var main = RibEye();
        var saved = new[] { Dinner(main.Id) };

        Assert.Equal(["veg", "gravy"], StartCookingModel.WithIds(new StartCookingQuery { Saved = "dinner" }, main.Id, saved));
        Assert.Equal(["salad", "veg", "gravy", "mash"],
            StartCookingModel.WithIds(new StartCookingQuery { With = ["salad", "veg"], Saved = "dinner", Add = "mash" }, main.Id, saved));
        // An unknown saved meal and a blank pick add nothing.
        Assert.Equal(["salad"], StartCookingModel.WithIds(new StartCookingQuery { With = ["salad"], Saved = "nope", Add = "" }, main.Id, saved));
    }

    [Fact]
    public void The_recipe_itself_repeats_and_the_one_removed_are_left_out_and_there_are_at_most_ten()
    {
        var main = RibEye();
        Assert.Equal(["veg"], StartCookingModel.WithIds(new StartCookingQuery { With = [main.Id, "veg", "veg", "gravy", " "], Drop = "gravy" }, main.Id, []));
        Assert.Equal(10, StartCookingModel.WithIds(new StartCookingQuery { With = [.. Enumerable.Range(0, 15).Select(i => $"r{i}")] }, main.Id, []).Count);
    }

    [Fact]
    public void Only_saved_meals_with_this_recipe_and_another_are_offered_chosen_once_all_theirs_are_in()
    {
        var main = RibEye();
        var alone = new SavedMeal { Id = "alone", Name = "Just the roast", Dishes = { new SavedDish { RecipeId = main.Id }, new SavedDish { Title = "Bread" } } };
        var other = new SavedMeal { Id = "other", Name = "Pasta night", Dishes = { new SavedDish { RecipeId = "bolognese" }, new SavedDish { RecipeId = "veg" } } };
        var saved = new[] { Dinner(main.Id), alone, other };

        var offered = Assert.Single(StartCookingModel.SavedWithChoices(main.Id, saved, ["veg"]));
        Assert.Equal("dinner", offered.Id);
        Assert.Equal(["veg", "gravy"], offered.RecipeIds);
        Assert.Equal(["Roast vegetables", "Gravy"], offered.Titles);
        Assert.False(offered.Chosen);
        Assert.True(Assert.Single(StartCookingModel.SavedWithChoices(main.Id, saved, ["gravy", "veg"])).Chosen);
    }

    [Fact]
    public void A_dishs_picks_are_its_recipes_defaults_until_the_sheet_posts_them()
    {
        var veg = Veg();
        var plain = Assert.Single(StartCookingModel.ResolveWith(new StartCookingQuery(), [(veg, null)]));
        Assert.False(plain.PicksPosted);
        Assert.Null(plain.Picks);
        Assert.True(plain.Picked(veg.Ingredients[1]));
        Assert.Null(plain.Request().Picks);

        var q = new StartCookingQuery { WithPicksPosted = ["veg"], WithPick = ["veg:Pumpkin", "veg:olive oil", "other:carrots", "nonsense"] };
        var ticked = Assert.Single(StartCookingModel.ResolveWith(q, [(veg, null)]));
        Assert.Equal(["pumpkin"], ticked.Picks!.Names);
        Assert.False(ticked.Picked(veg.Ingredients[2])); // parsnip unticked
        Assert.Equal(["pumpkin"], ticked.Request().Picks.Names);
    }

    [Fact]
    public void A_roast_dish_takes_its_own_weight_and_doneness()
    {
        var roast = RibEye();
        roast.Id = "lamb";
        var profile = RibEyeProfile();
        var q = new StartCookingQuery { WithKgFor = ["gravy", "lamb"], WithKg = ["", "1.8"], WithDoneness = ["lamb:Medium"] };
        var dishes = StartCookingModel.ResolveWith(q, [(Gravy(), null), (roast, profile)]);

        Assert.False(dishes[0].NeedsWeight);
        var lamb = dishes[1];
        Assert.Equal(1800, lamb.Grams);
        Assert.Equal(Doneness.Medium, lamb.Doneness);
        Assert.Equal(1800, lamb.Request().WeightGrams);
        Assert.Equal(Doneness.Medium, lamb.Request().Doneness);

        var none = Assert.Single(StartCookingModel.ResolveWith(new StartCookingQuery(), [(roast, profile)]));
        Assert.True(none.AwaitingWeight);
        Assert.Null(none.WeightError);
        Assert.Equal(StartCookingModel.DefaultDoneness(profile), none.Doneness);

        var wrong = Assert.Single(StartCookingModel.ResolveWith(new StartCookingQuery { WithKgFor = ["lamb"], WithKg = ["heavy"] }, [(roast, profile)]));
        Assert.Equal(StartCookingModel.WeightError, wrong.WeightError);
    }

    [Fact]
    public void The_dishes_ride_in_the_address_and_the_start_and_a_roast_waiting_for_its_weight_holds_the_start()
    {
        var main = Bolognese();
        var choices = StartCookingModel.Resolve(new StartCookingQuery(), main, null, People(), At(14, 0), Zone);
        var lamb = RibEye();
        lamb.Id = "lamb";
        StartCookingModel Model(StartCookingQuery q) => new(main, null, People(), choices, null, choices.Errors, At(14, 0), Zone)
        {
            With = StartCookingModel.ResolveWith(q, [(Veg(), null), (lamb, RibEyeProfile())]),
        };

        var model = Model(new StartCookingQuery { WithPicksPosted = ["veg"], WithPick = ["veg:carrots"], WithKgFor = ["lamb"], WithKg = ["2"], WithDoneness = ["lamb:Rare"] });
        var fields = model.Fields();
        Assert.Equal(["veg", "lamb"], fields.Where(f => f.Key == "with").Select(f => f.Value));
        Assert.Equal(["veg:carrots"], fields.Where(f => f.Key == "wpick").Select(f => f.Value));
        Assert.Equal(["lamb"], fields.Where(f => f.Key == "wkg_for").Select(f => f.Value));
        Assert.Equal(["2"], fields.Where(f => f.Key == "wkg").Select(f => f.Value));
        Assert.Contains(new KeyValuePair<string, string>("wdone", "lamb:Rare"), fields);
        Assert.Contains("with=veg&", model.Url(start: false));

        var request = model.StartRequest()!;
        Assert.Equal(["veg", "lamb"], request.ExtraDishes.Select(d => d.RecipeId));
        Assert.Equal(["carrots"], request.ExtraDishes[0].Picks.Names);
        Assert.Equal(2000, request.ExtraDishes[1].WeightGrams);
        Assert.Equal(Doneness.Rare, request.ExtraDishes[1].Doneness);
        Assert.Equal("", request.MealEntryId);

        var waiting = Model(new StartCookingQuery());
        Assert.False(waiting.WithReady);
        Assert.True(waiting.AwaitingWeight);
        Assert.Null(waiting.StartRequest());
    }

    [Fact]
    public void A_planned_meal_offers_no_cook_with()
    {
        var recipe = Bolognese();
        var meal = new MealEntry { Id = "meal", RecipeId = recipe.Id, Status = MealEntryStatus.Planned };
        var choices = StartCookingModel.Resolve(new StartCookingQuery { Entry = "meal" }, recipe, null, People(), At(14, 0), Zone, meal);
        Assert.False(new StartCookingModel(recipe, null, People(), choices, null, choices.Errors, At(14, 0), Zone).OffersWith);
        var fromRecipe = StartCookingModel.Resolve(new StartCookingQuery(), recipe, null, People(), At(14, 0), Zone);
        Assert.True(new StartCookingModel(recipe, null, People(), fromRecipe, null, fromRecipe.Errors, At(14, 0), Zone).OffersWith);
    }

    [Fact]
    public void The_posted_start_form_reads_the_cook_with_fields()
    {
        var form = new Microsoft.AspNetCore.Http.FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["with"] = new(["veg", "lamb"]), ["wpicks_posted"] = "veg", ["wpick"] = "veg:pumpkin", ["wkg_for"] = "lamb", ["wkg"] = "1.5", ["wdone"] = "lamb:Rare",
        });
        var q = StartCookingQuery.FromForm(form);
        Assert.Equal(["veg", "lamb"], q.With!);
        Assert.Equal(["veg:pumpkin"], q.WithPick!);
        Assert.Equal(["veg"], q.WithPicksPosted!);
        Assert.Equal(["lamb"], q.WithKgFor!);
        Assert.Equal(["1.5"], q.WithKg!);
        Assert.Equal(["lamb:Rare"], q.WithDoneness!);
    }
}
