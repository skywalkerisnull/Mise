using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class RoastFormTests
{
    private static RoastProfile Lamb() => new()
    {
        Id = "lamb",
        Name = "Lamb leg",
        OvenC = 170,
        BenchMinutes = 30,
        InitialMinutes = 20,
        InitialNote = "220°C to brown",
        RestMinutes = 15,
        Notes = "MLA",
        Timings =
        {
            new RoastTiming { Doneness = Doneness.MediumRare, MinutesPerKg = 22.5, TargetCoreC = 60 },
            new RoastTiming { Doneness = Doneness.WellDone, MinutesPerKg = 35, TargetCoreC = 75 },
        },
    };

    [Fact]
    public void A_stored_guide_fills_the_form_and_comes_back_the_same()
    {
        var form = RoastForm.From(Lamb());

        Assert.Equal([null, 22.5, null, null, 35], form.MinutesPerKg);
        Assert.Equal([null, 60, null, null, 75], form.TargetCoreC);
        Assert.Equal(Lamb(), form.ToProfile("lamb"));
    }

    [Fact]
    public void A_new_guide_starts_with_a_180_degree_oven_and_the_rest_blank()
    {
        var form = RoastForm.New();

        Assert.Equal(180, form.OvenC);
        Assert.Null(form.BenchMinutes);
        Assert.All(form.MinutesPerKg, Assert.Null);
    }

    [Fact]
    public void Blank_numbers_go_to_the_api_as_zero_so_it_refuses_them_beside_the_field()
    {
        var profile = new RoastForm { Name = "  Pork  " }.ToProfile(null);

        Assert.Equal("", profile.Id);
        Assert.Equal("Pork", profile.Name);
        Assert.Equal(0, profile.OvenC);
        Assert.Equal(0, profile.BenchMinutes);
    }

    [Fact]
    public void A_doneness_row_missing_either_number_is_left_out()
    {
        var form = new RoastForm { Name = "Pork", OvenC = 220 };
        form.MinutesPerKg[2] = 55.5;
        form.TargetCoreC[3] = 70;
        form.MinutesPerKg[4] = 60;
        form.TargetCoreC[4] = 75;

        var timing = Assert.Single(form.ToProfile(null).Timings);
        Assert.Equal(Doneness.WellDone, timing.Doneness);
    }

    [Fact]
    public void Every_field_the_api_validates_has_a_place_on_the_form() =>
        Assert.Equal(["bench_minutes", "initial_minutes", "initial_note", "name", "notes", "oven_c", "rest_minutes", "timings"], RoastForm.Fields.Keys.Order());
}
