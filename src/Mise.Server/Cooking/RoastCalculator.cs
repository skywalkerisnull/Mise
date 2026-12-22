using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Cooking.V1;

namespace Mise.Server.Cooking;

/// <summary>
/// Turns a roasting profile, a weight and a doneness into a timeline, worked back from when we want to eat:
/// bench → preheat → (initial stage) → roast → rest → serve. Offsets are minutes from the roast going in.
/// </summary>
public static class RoastCalculator
{
    /// <summary>How long a domestic oven takes to come up to temperature.</summary>
    public const int PreheatMinutes = 20;

    public static RoastPlan Plan(RoastProfile profile, int weightGrams, Doneness doneness, DateTimeOffset? serveTime)
    {
        var timing = doneness == Doneness.Unspecified
            ? profile.Timings.First()
            : profile.Timings.First(t => t.Doneness == doneness);
        var roastMinutes = (int)Math.Round(timing.MinutesPerKg * weightGrams / 1000.0, MidpointRounding.AwayFromZero);
        var ovenMinutes = profile.InitialMinutes + roastMinutes;

        var steps = new List<RoastStep>();
        if (profile.BenchMinutes > 0)
        {
            steps.Add(Step(RoastStepKind.Bench, "Out of the fridge onto the bench", profile.BenchMinutes, -profile.BenchMinutes));
        }

        steps.Add(Step(RoastStepKind.Preheat, $"Turn the oven on to {(profile.InitialMinutes > 0 ? InitialTemperature(profile) : $"{profile.OvenC}°C")}", PreheatMinutes, -PreheatMinutes));
        if (profile.InitialMinutes > 0)
        {
            steps.Add(Step(RoastStepKind.Initial, profile.InitialNote.Length > 0 ? $"Into the oven: {profile.InitialNote}" : "Into the oven", profile.InitialMinutes, 0));
        }

        steps.Add(Step(RoastStepKind.Roast,
            profile.InitialMinutes > 0 ? $"Turn the oven down to {profile.OvenC}°C" : $"Into the oven at {profile.OvenC}°C",
            roastMinutes, profile.InitialMinutes));
        steps.Add(Step(RoastStepKind.Rest, $"Out of the oven when the probe reads {timing.TargetCoreC}°C; rest it, loosely covered", profile.RestMinutes, ovenMinutes));
        steps.Add(Step(RoastStepKind.Serve, "Carve and serve", 0, ovenMinutes + profile.RestMinutes));

        // Bench and preheat both count down to the oven: list them in the order they start.
        steps = steps.OrderBy(s => s.OffsetMinutes).ThenBy(s => s.Kind).ToList();
        if (serveTime is { } serve)
        {
            var ovenIn = serve.AddMinutes(-(ovenMinutes + profile.RestMinutes));
            foreach (var s in steps) s.StartTime = Timestamp.FromDateTimeOffset(ovenIn.AddMinutes(s.OffsetMinutes));
        }

        var plan = new RoastPlan
        {
            ProfileId = profile.Id,
            WeightGrams = weightGrams,
            Doneness = timing.Doneness,
            TargetCoreC = timing.TargetCoreC,
            OvenMinutes = ovenMinutes,
        };
        plan.Steps.AddRange(steps);
        return plan;
    }

    // The initial note usually names its temperature ("220°C for the crackling"); fall back to the main one.
    private static string InitialTemperature(RoastProfile profile) => $"{InitialCelsius(profile)}°C";

    /// <summary>The first stage's temperature: the first "220°C" in its note, else the main one.</summary>
    /// <summary>The doneness a guide is cooked to when nobody says: medium rare, else medium, else its first timing.</summary>
    public static Doneness DefaultDoneness(RoastProfile profile) =>
        new[] { Doneness.MediumRare, Doneness.Medium }.FirstOrDefault(d => profile.Timings.Any(t => t.Doneness == d),
            profile.Timings.FirstOrDefault()?.Doneness ?? Doneness.Unspecified);

    /// <summary><paramref name="wanted"/> when the guide has a timing for it, else its <see cref="DefaultDoneness"/>.</summary>
    public static Doneness DonenessOr(RoastProfile profile, Doneness wanted) =>
        wanted != Doneness.Unspecified && profile.Timings.Any(t => t.Doneness == wanted) ? wanted : DefaultDoneness(profile);

    public static int InitialCelsius(RoastProfile profile)
    {
        var m = System.Text.RegularExpressions.Regex.Match(profile.InitialNote, @"(\d{2,3})\s*°C");
        return m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : profile.OvenC;
    }

    private static RoastStep Step(RoastStepKind kind, string label, int minutes, int offset) =>
        new() { Kind = kind, Label = label, Minutes = minutes, OffsetMinutes = offset };

    public static string DonenessName(Doneness d) => d switch
    {
        Doneness.Rare => "Rare",
        Doneness.MediumRare => "Medium rare",
        Doneness.Medium => "Medium",
        Doneness.MediumWell => "Medium well",
        Doneness.WellDone => "Well done",
        _ => "",
    };
}
