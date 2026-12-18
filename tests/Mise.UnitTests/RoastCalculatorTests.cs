using Mise.Contracts.Cooking.V1;
using Mise.Server.Cooking;

namespace Mise.UnitTests;

public class RoastCalculatorTests
{
    private static RoastProfile RibEye() => new()
    {
        Id = "p", Name = "Rib eye", OvenC = 200, BenchMinutes = 20, RestMinutes = 20,
        Timings =
        {
            new RoastTiming { Doneness = Doneness.Rare, MinutesPerKg = 30, TargetCoreC = 60 },
            new RoastTiming { Doneness = Doneness.Medium, MinutesPerKg = 40, TargetCoreC = 65 },
        },
    };

    [Theory]
    [InlineData(3000, 120)]
    [InlineData(2000, 80)]
    [InlineData(1500, 60)]
    public void Oven_time_scales_with_weight(int grams, int expected) =>
        Assert.Equal(expected, RoastCalculator.Plan(RibEye(), grams, Doneness.Medium, null).OvenMinutes);

    [Fact]
    public void A_3kg_rib_eye_works_back_from_dinner_time()
    {
        var serve = new DateTimeOffset(2026, 12, 19, 8, 30, 0, TimeSpan.Zero);
        var plan = RoastCalculator.Plan(RibEye(), 3000, Doneness.Rare, serve);

        Assert.Equal(90, plan.OvenMinutes); // 30 min/kg × 3 kg
        Assert.Equal(60, plan.TargetCoreC);
        var steps = plan.Steps.ToDictionary(s => s.Kind);
        Assert.Equal(new[] { RoastStepKind.Bench, RoastStepKind.Preheat, RoastStepKind.Roast, RoastStepKind.Rest, RoastStepKind.Serve }, plan.Steps.Select(s => s.Kind));
        Assert.Equal(serve, steps[RoastStepKind.Serve].StartTime.ToDateTimeOffset());
        Assert.Equal(serve.AddMinutes(-20), steps[RoastStepKind.Rest].StartTime.ToDateTimeOffset());
        Assert.Equal(serve.AddMinutes(-110), steps[RoastStepKind.Roast].StartTime.ToDateTimeOffset());
        Assert.Equal(serve.AddMinutes(-130), steps[RoastStepKind.Bench].StartTime.ToDateTimeOffset());
        Assert.Equal(serve.AddMinutes(-130), steps[RoastStepKind.Preheat].StartTime.ToDateTimeOffset());
    }

    [Fact]
    public void A_crackling_stage_runs_before_the_per_kg_roast()
    {
        var pork = new RoastProfile
        {
            Id = "p", Name = "Pork leg", OvenC = 180, InitialMinutes = 50, InitialNote = "240°C until the rind crackles", RestMinutes = 10,
            Timings = { new RoastTiming { Doneness = Doneness.WellDone, MinutesPerKg = 35, TargetCoreC = 70 } },
        };

        var plan = RoastCalculator.Plan(pork, 2000, Doneness.Unspecified, null);

        Assert.Equal(120, plan.OvenMinutes); // 50 + 35 × 2
        Assert.Equal(Doneness.WellDone, plan.Doneness);
        Assert.Contains("240°C", plan.Steps.Single(s => s.Kind == RoastStepKind.Preheat).Label);
        Assert.Equal(50, plan.Steps.Single(s => s.Kind == RoastStepKind.Roast).OffsetMinutes);
        Assert.DoesNotContain(plan.Steps, s => s.Kind == RoastStepKind.Bench); // no bench time set
    }
}
