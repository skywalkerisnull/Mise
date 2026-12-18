using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.CookSamples;

namespace Mise.UnitTests.Web;

/// <summary>The start sheet's preview copy (m-start-cooking, m-start-roast, d-start-cooking).</summary>
public class CookPlanTextTests
{
    [Fact]
    public void The_clock_is_lower_case_in_the_household_zone()
    {
        Assert.Equal("6:30 pm", CookPlanText.Clock(At(18, 30), Zone));
        Assert.Equal("9:05 am", CookPlanText.Clock(new DateTimeOffset(2026, 12, 19, 23, 5, 0, TimeSpan.Zero), Zone));
    }

    [Fact]
    public void The_summary_reads_start_and_eat()
    {
        Assert.Equal("Start 5:10 pm · eat 6:30 pm", CookPlanText.Summary(BolognesePlan(), Zone, Sunday));
        Assert.Equal("Start 5:10 pm · eat 6:30 pm tomorrow", CookPlanText.Summary(BolognesePlan(serve: At(18, 30, day: 21)), Zone, Sunday));
    }

    [Fact]
    public void Scale_is_trimmed()
    {
        Assert.Equal("Ingredients scaled ×1.25", CookPlanText.Scale(new CookPlan { Scale = 1.25 }));
        Assert.Equal("Ingredients scaled ×2.25", CookPlanText.Scale(new CookPlan { Scale = 2.25 }));
        Assert.Equal("Ingredients scaled ×0.5", CookPlanText.Scale(new CookPlan { Scale = 0.5 }));
        Assert.Equal("Ingredients as written", CookPlanText.Scale(new CookPlan { Scale = 1 }));
    }

    [Fact]
    public void A_start_before_now_warns()
    {
        var plan = RibEyePlan(); // starts 3:53 pm, serves 6:30 pm: 2 h 37 min

        Assert.Equal("Too late to eat at 6:30 pm: it needs 2 h 37 min.", CookPlanText.LateWarning(plan, At(17, 45), Zone));
        Assert.Null(CookPlanText.LateWarning(plan, At(15, 53), Zone));
        Assert.Null(CookPlanText.LateWarning(plan, At(15, 0), Zone));
    }

    [Fact]
    public void The_doneness_hint_names_the_probe_temperature()
    {
        Assert.Equal("Probe 54 °C in the centre for medium rare", CookPlanText.DonenessHint(RibEyeProfile(), Doneness.MediumRare));
        Assert.Equal("Probe 50 °C in the centre for rare", CookPlanText.DonenessHint(RibEyeProfile(), Doneness.Rare));
    }

    [Fact]
    public void Roast_rows_read_as_the_render()
    {
        var rows = CookPlanText.Rows(RibEyePlan(), RibEyeProfile(), Zone);

        Assert.Equal(
        [
            ("3:53 pm", "Out of the fridge", "Bench 60 min, covered"),
            ("4:33 pm", "Turn the oven on to 220 °C", "20 min to heat"),
            ("4:53 pm", "Into the oven at 220 °C", "20 min to brown"),
            ("5:13 pm", "Turn down to 180 °C", "57 min (22 min per kg × 2.6 kg)"),
            ("5:20 pm", "Roast the potatoes beside the beef.", "50 min"),
            ("6:10 pm", "Out to rest", "Probe 54 °C in the centre"),
            ("6:30 pm", "Carve and serve", "Rest 20 min under foil"),
        ], rows.Select(r => (r.Time, r.Title, r.Sub)));
        Assert.Equal(At(15, 53), rows[0].Start);
        Assert.Equal(60, rows[0].Minutes);
    }

    [Fact]
    public void A_guide_without_a_first_stage_goes_straight_in()
    {
        var profile = new RoastProfile
        {
            Id = "rib-eye", Name = "Beef", OvenC = 200, BenchMinutes = 20, RestMinutes = 20,
            Timings = { new RoastTiming { Doneness = Doneness.Rare, MinutesPerKg = 30, TargetCoreC = 60 } },
        };
        var recipe = new Mise.Contracts.Recipes.V1.Recipe { Id = "r3", Title = "Roast", Servings = 6, RoastProfileId = "rib-eye" };
        var plan = Mise.Server.Cooking.CookPlanner.Plan(new(recipe, profile, 6, 3000, Doneness.Rare, At(18, 30), null, At(12, 0)));

        var rows = CookPlanText.Rows(plan, profile, Zone);

        Assert.Contains(rows, r => r.Title == "Turn the oven on to 200 °C");
        var oven = Assert.Single(rows, r => r.Title == "Into the oven at 200 °C");
        Assert.Equal("1 h 30 min (30 min per kg × 3 kg)", oven.Sub);
        Assert.Equal("4:40 pm", oven.Time);
        Assert.Equal("Probe 60 °C in the centre", rows.Single(r => r.Title == "Out to rest").Sub);
    }

    [Fact]
    public void A_plain_recipe_gets_start_timed_steps_and_serve()
    {
        var rows = CookPlanText.Rows(BolognesePlan(), null, Zone);

        Assert.Equal(("5:10 pm", "Start", "Dice the onion, carrots and celery."), (rows[0].Time, rows[0].Title, rows[0].Sub));
        Assert.Equal(("5:35 pm", "Simmer, lid ajar, stirring now and then.", "45 min"), (rows[3].Time, rows[3].Title, rows[3].Sub));
        Assert.Equal(("6:30 pm", "Serve"), (rows[^1].Time, rows[^1].Title));
        Assert.Equal(6, rows.Count); // start, four timed steps, serve
    }

    [Fact]
    public void The_oven_line_spells_out_the_oven_time()
    {
        Assert.Equal("Oven time 77 min: 20 min at 220 °C, then 22 min per kg × 2.6 kg at 180 °C.",
            CookPlanText.OvenLine(RibEyePlan(), RibEyeProfile()));
    }
}
