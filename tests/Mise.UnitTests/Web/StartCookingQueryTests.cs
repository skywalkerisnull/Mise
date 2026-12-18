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
        var c = Resolve(new StartCookingQuery { EatersPosted = "1", Eater = ["mum", "nobody-here"] });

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

    [Fact]
    public void The_address_keeps_every_choice()
    {
        var q = new StartCookingQuery { EatersPosted = "1", Eater = ["mum", "dad"], Servings = "3", Kg = "2,6", Doneness = "Rare", When = "at", Serve = "18:00" };
        var model = new StartCookingModel(RibEye(), RibEyeProfile(), People(), Resolve(q, roast: true), null, new Dictionary<string, string>(), At(14, 0), Zone);

        Assert.Equal("/recipes/r2/prep?eaters_posted=1&eater=mum&eater=dad&servings=3&kg=2%2C6&doneness=Rare&when=at&serve=18%3A00&start=1",
            model.Url(start: true));
        Assert.Equal("/recipes/r2/_prep-preview?eaters_posted=1&eater=mum&eater=dad&kg=2%2C6&doneness=Rare&when=now",
            model.Url(start: false, path: "_prep-preview", when: "now", resetServings: true));
    }
}
