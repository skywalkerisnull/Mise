using System.Globalization;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Web;

/// <summary>The words for a step's timer rule: the pill on the step ("8 min", "Roast guide · bench 60 min") and its accessible name.</summary>
public static class StepTimingText
{
    /// <summary>
    /// The pill text, or null for a step with no timer. <paramref name="profile"/> is the recipe's roast guide, if it was
    /// loaded; <paramref name="hasGuide"/> says whether the recipe links one at all. A roast guide step on a recipe
    /// with no guide reads "Roast guide (none chosen)": the start sheet treats it as untimed.
    /// </summary>
    public static string? Pill(StepTiming? timing, RoastProfile? profile, bool hasGuide) => timing?.Kind switch
    {
        StepTimingKind.Fixed => Time.Format(timing.Minutes) is { Length: > 0 } text ? text : "0 min",
        StepTimingKind.PerKg => timing.PlusMinutes > 0
            ? $"{PerKg(timing.MinutesPerKg)} + {Time.Format(timing.PlusMinutes)}"
            : PerKg(timing.MinutesPerKg),
        StepTimingKind.RoastGuide when !hasGuide => "Roast guide (none chosen)",
        StepTimingKind.RoastGuide => timing.RoastStage switch
        {
            RoastStage.Bench when profile is { BenchMinutes: > 0 } => $"Roast guide · bench {profile.BenchMinutes} min",
            RoastStage.Bench => "Roast guide · bench",
            RoastStage.Rest when profile is { RestMinutes: > 0 } => $"Roast guide · rest {profile.RestMinutes} min",
            RoastStage.Rest => "Roast guide · rest",
            _ => "Roast guide",
        },
        _ => null,
    };

    /// <summary>"Step 6 timer: 45 min"; "Step 1 timer: none".</summary>
    public static string AriaLabel(int number, StepTiming? timing, RoastProfile? profile, bool hasGuide) =>
        $"Step {number} timer: {Pill(timing, profile, hasGuide) ?? "none"}";

    /// <summary>"A 45 min timer starts…" or "An 8 min timer starts…": the article for a spoken number.</summary>
    public static string Article(string spoken) =>
        spoken.StartsWith('8') || spoken.StartsWith("11 ", StringComparison.Ordinal) || spoken.StartsWith("18 ", StringComparison.Ordinal) ? "An" : "A";

    private static string PerKg(double minutesPerKg) =>
        $"{minutesPerKg.ToString("0.##", CultureInfo.InvariantCulture)} min per kg";
}
