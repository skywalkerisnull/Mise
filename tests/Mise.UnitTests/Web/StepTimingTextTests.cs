using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>The timer pill on a step ("8 min", "Roast guide · bench 60 min") and its accessible name.</summary>
public class StepTimingTextTests
{
    private static readonly RoastProfile RibEye = new() { Id = "rib", Name = "Beef: rib eye", BenchMinutes = 60, RestMinutes = 20 };

    internal static StepTiming Fixed(int minutes) => new() { Kind = StepTimingKind.Fixed, Minutes = minutes };
    internal static StepTiming PerKg(double perKg, int plus) => new() { Kind = StepTimingKind.PerKg, MinutesPerKg = perKg, PlusMinutes = plus };
    internal static StepTiming Guide(RoastStage stage) => new() { Kind = StepTimingKind.RoastGuide, RoastStage = stage };

    [Fact]
    public void Pills_read_as_the_renders_do()
    {
        Assert.Equal("8 min", StepTimingText.Pill(Fixed(8), null, false));
        Assert.Equal("1 h 5 min", StepTimingText.Pill(Fixed(65), null, false));
        Assert.Equal("22 min per kg + 20 min", StepTimingText.Pill(PerKg(22, 20), null, false));
        Assert.Equal("22 min per kg", StepTimingText.Pill(PerKg(22, 0), null, false));
        Assert.Equal("22.5 min per kg", StepTimingText.Pill(PerKg(22.5, 0), null, false));
        Assert.Equal("Roast guide", StepTimingText.Pill(Guide(RoastStage.Oven), RibEye, true));
        Assert.Equal("Roast guide · bench 60 min", StepTimingText.Pill(Guide(RoastStage.Bench), RibEye, true));
        Assert.Equal("Roast guide · rest 20 min", StepTimingText.Pill(Guide(RoastStage.Rest), RibEye, true));
        Assert.Null(StepTimingText.Pill(new StepTiming { Kind = StepTimingKind.None }, null, false));
        Assert.Null(StepTimingText.Pill(new StepTiming(), null, false));
    }

    [Fact]
    public void A_roast_guide_step_without_a_guide_says_so()
    {
        Assert.Equal("Roast guide (none chosen)", StepTimingText.Pill(Guide(RoastStage.Bench), null, false));
        Assert.Equal("Roast guide (none chosen)", StepTimingText.Pill(Guide(RoastStage.Oven), RibEye, false));
    }

    [Fact]
    public void Aria_labels_name_the_step()
    {
        Assert.Equal("Step 6 timer: 45 min", StepTimingText.AriaLabel(6, Fixed(45), null, false));
        Assert.Equal("Step 1 timer: none", StepTimingText.AriaLabel(1, new StepTiming { Kind = StepTimingKind.None }, null, false));
        Assert.Equal("Step 2 timer: Roast guide · rest 20 min", StepTimingText.AriaLabel(2, Guide(RoastStage.Rest), RibEye, true));
    }
}
