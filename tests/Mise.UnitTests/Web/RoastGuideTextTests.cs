using Mise.Contracts.Cooking.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class RoastGuideTextTests
{
    [Theory]
    [InlineData("220°C to brown", "220 °C")]
    [InlineData("240 °C until the rind crackles (up to 50 min)", "240 °C")]
    [InlineData("Sear in a hot pan", "Sear in a hot pan")]
    [InlineData("", "Hot oven")]
    public void The_first_stage_reads_its_heat_from_the_note(string note, string expected) =>
        Assert.Equal(expected, RoastGuideText.FirstStageHeat(new RoastProfile { InitialNote = note, InitialMinutes = 20 }));

    [Fact]
    public void Per_kg_is_the_first_timings()
    {
        var profile = new RoastProfile
        {
            Timings = { new RoastTiming { Doneness = Doneness.MediumRare, MinutesPerKg = 22 }, new RoastTiming { Doneness = Doneness.Medium, MinutesPerKg = 27.5 } },
        };
        Assert.Equal("22 min per kg", RoastGuideText.PerKg(profile));
        Assert.Equal("by weight", RoastGuideText.PerKg(new RoastProfile()));
    }
}
