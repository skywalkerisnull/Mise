using System.Globalization;
using System.Text.RegularExpressions;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;

namespace Mise.Server.Web;

/// <summary>One line of a cook timeline: its clock time, what to do and a note under it.</summary>
/// <param name="Minutes">How long it lasts (0 for a moment such as "Serve"): a row is done once its end is past.</param>
public sealed record TimelineRow(string Time, string Title, string Sub, DateTimeOffset Start, int Minutes)
{
    public DateTimeOffset End => Start.AddMinutes(Minutes);
}

/// <summary>The words of a cook plan on the start sheet and the timeline (m-start-cooking, m-start-roast,
/// d-start-cooking): the summary, the scale, the late warning and the timeline rows. Pure.</summary>
public static partial class CookPlanText
{
    private static readonly CultureInfo AuEnglish = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>"6:30 pm", in the household's zone.</summary>
    public static string Clock(DateTimeOffset t, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(t, zone).ToString("h:mm tt", AuEnglish).ToLowerInvariant();

    /// <summary>"Ingredients scaled ×1.25", or "Ingredients as written" at the recipe's own servings; "3 dishes, ready together" for a meal.</summary>
    public static string Scale(CookPlan plan) =>
        plan.Dishes.Count > 0 ? $"{plan.Dishes.Count} dishes, ready together"
        : Math.Abs(plan.Scale - 1) < 0.0001 || plan.Scale <= 0
            ? "Ingredients as written"
            : $"Ingredients scaled ×{plan.Scale.ToString("0.##", CultureInfo.InvariantCulture)}";

    /// <summary>"Start 5:10 pm · eat 6:30 pm"; a serve time on another day adds "tomorrow" (or the day).</summary>
    public static string Summary(CookPlan plan, TimeZoneInfo zone, DateOnly today)
    {
        var serve = plan.ServeTime.ToDateTimeOffset();
        return $"Start {Clock(plan.StartTime.ToDateTimeOffset(), zone)} · eat {Clock(serve, zone)}{Day(serve, zone, today)}";
    }

    /// <summary>"Too late to eat at 6:30 pm: it needs 2 h 37 min." when the plan should have started over a minute ago.</summary>
    public static string? LateWarning(CookPlan plan, DateTimeOffset now, TimeZoneInfo zone) =>
        plan.StartTime.ToDateTimeOffset() < now.AddMinutes(-1)
            ? $"Too late to eat at {Clock(plan.ServeTime.ToDateTimeOffset(), zone)}: it needs {Time.Format(plan.TotalMinutes)}."
            : null;

    /// <summary>"Probe 54 °C in the centre for medium rare".</summary>
    public static string DonenessHint(RoastProfile profile, Doneness doneness)
    {
        var timing = profile.Timings.FirstOrDefault(t => t.Doneness == doneness) ?? profile.Timings.FirstOrDefault();
        return timing is null ? "" : $"Probe {timing.TargetCoreC} °C in the centre for {RoastCalculator.DonenessName(timing.Doneness).ToLowerInvariant()}";
    }

    /// <summary>d-start-cooking's line: "Oven time 77 min: 20 min at 220 °C, then 22 min per kg × 2.6 kg at 180 °C."</summary>
    public static string? OvenLine(CookPlan plan, RoastProfile? profile)
    {
        if (plan.Roast is not { } roast || profile is null) return null;
        var perKg = $"{PerKg(profile, roast)} min per kg × {Kg(plan.WeightGrams)} kg at {profile.OvenC} °C";
        return profile.InitialMinutes > 0
            ? $"Oven time {roast.OvenMinutes} min: {profile.InitialMinutes} min at {InitialHeat(profile)}, then {perKg}."
            : $"Oven time {roast.OvenMinutes} min: {perKg}.";
    }

    /// <summary>
    /// The timeline: with a roast, the roast's stages (out of the fridge, oven on, in, turn down, rest, carve) and every
    /// other timed step, in clock order. Without one: "Start", the timed steps and "Serve".
    /// </summary>
    public static IReadOnlyList<TimelineRow> Rows(CookPlan plan, RoastProfile? profile, TimeZoneInfo zone)
    {
        var rows = new List<TimelineRow>();
        TimelineRow Row(DateTimeOffset start, string title, string sub, int minutes) => new(Clock(start, zone), title, sub, start, minutes);

        var hasGuide = plan.Roast is not null && profile is not null;
        if (hasGuide)
        {
            foreach (var step in plan.Roast!.Steps)
            {
                var at = step.StartTime?.ToDateTimeOffset() ?? plan.StartTime.ToDateTimeOffset();
                var row = step.Kind switch
                {
                    RoastStepKind.Bench => Row(at, "Out of the fridge", $"Bench {step.Minutes} min, covered", step.Minutes),
                    RoastStepKind.Preheat => Row(at, $"Turn the oven on to {(profile!.InitialMinutes > 0 ? InitialHeat(profile) : $"{profile.OvenC} °C")}",
                        $"{step.Minutes} min to heat", step.Minutes),
                    RoastStepKind.Initial => Row(at, $"Into the oven at {InitialHeat(profile!)}", InitialSub(profile!, step.Minutes), step.Minutes),
                    RoastStepKind.Roast => Row(at, profile!.InitialMinutes > 0 ? $"Turn down to {profile.OvenC} °C" : $"Into the oven at {profile.OvenC} °C",
                        $"{Time.Format(step.Minutes)} ({PerKg(profile, plan.Roast)} min per kg × {Kg(plan.WeightGrams)} kg)", step.Minutes),
                    RoastStepKind.Rest => Row(at, "Out to rest", $"Probe {plan.Roast.TargetCoreC} °C in the centre", step.Minutes),
                    RoastStepKind.Serve => Row(at, "Carve and serve", profile!.RestMinutes > 0 ? $"Rest {profile.RestMinutes} min under foil" : "", 0),
                    _ => null,
                };
                if (row is not null) rows.Add(row);
            }
        }
        else
        {
            rows.Add(Row(plan.StartTime.ToDateTimeOffset(), "Start", plan.Steps.FirstOrDefault()?.Text ?? "", 0));
        }

        foreach (var heat in plan.Heat) rows.Add(Row(heat.Time.ToDateTimeOffset(), HeatTitle(heat), HeatSub(heat), 0));

        foreach (var step in plan.Steps.Where(s => s.Minutes > 0 && (s.Timing?.Kind != StepTimingKind.RoastGuide || !hasGuide)))
        {
            // A timed roast guide step without the plan's own guide is a roast dish's (timed by its guide): its length says it.
            var sub = step.TimingNote.Length > 0 ? step.TimingNote
                : step.Timing?.Kind == StepTimingKind.RoastGuide && !hasGuide ? Time.Format(step.Minutes)
                : StepTimingText.Pill(step.Timing, profile, hasGuide) ?? Time.Format(step.Minutes);
            rows.Add(Row(step.StartTime.ToDateTimeOffset(), step.Text, step.Dish.Length > 0 ? $"{step.Dish} · {sub}" : sub, step.Minutes));
        }

        if (!hasGuide) rows.Add(Row(plan.ServeTime.ToDateTimeOffset(), "Serve", "", 0));

        // In clock order; on a tie the roast's own stage (or Start) stays first, and Serve stays last.
        return rows.Select((r, i) => (r, i)).OrderBy(x => x.r.Start).ThenBy(x => x.i).Select(x => x.r).ToList();
    }

    /// <summary>"Turn the oven on to 200 °C", "Turn the oven up to 200 °C", "Turn the air fryer off".</summary>
    public static string HeatTitle(HeatChange h)
    {
        var name = h.Appliance == Mise.Contracts.Recipes.V1.Appliance.AirFryer ? "air fryer" : "oven";
        if (h.Celsius == 0) return $"Turn the {name} off";
        if (h.FromCelsius == 0) return $"Turn the {name} on to {h.Celsius} °C";
        return $"Turn the {name} {(h.Celsius > h.FromCelsius ? "up" : "down")} to {h.Celsius} °C";
    }

    /// <summary>"Roast vegetables · 20 min to heat", "Roast vegetables", or "" when it goes off.</summary>
    public static string HeatSub(HeatChange h) =>
        h.Celsius == 0 ? "" : h.FromCelsius == 0 ? $"{h.Dish} · {Mise.Server.Cooking.CookPlanner.HeatUpMinutes(h.Appliance)} min to heat" : h.Dish;

    /// <summary>"Roast vegetables wants the oven at 200 °C at 5:30 pm, while Beef roast has it at 160 °C."</summary>
    public static string ClashText(HeatClash c, TimeZoneInfo zone) =>
        $"{c.Dish} wants the {(c.Appliance == Mise.Contracts.Recipes.V1.Appliance.AirFryer ? "air fryer" : "oven")} at {c.Celsius} °C at {Clock(c.Time.ToDateTimeOffset(), zone)}, while {c.WithDish} has it at {c.WithCelsius} °C.";

    private static string Day(DateTimeOffset t, TimeZoneInfo zone, DateOnly today)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t, zone).DateTime);
        if (date == today) return "";
        return date == today.AddDays(1) ? " tomorrow" : $" {date.ToString("dddd d", AuEnglish)}";
    }

    private static string Kg(int grams) => (grams / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);

    private static string PerKg(RoastProfile profile, RoastPlan roast) =>
        (profile.Timings.FirstOrDefault(t => t.Doneness == roast.Doneness)?.MinutesPerKg ?? 0).ToString("0.##", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\s*(\d{2,3})\s*°\s*C\s*")]
    private static partial Regex LeadingHeat();

    [GeneratedRegex(@"(\d{2,3})\s*°\s*C")]
    private static partial Regex AnyHeat();

    /// <summary>The first stage's heat, read from its note as <see cref="RoastCalculator"/> does ("220°C to brown" → "220 °C").</summary>
    internal static string InitialHeat(RoastProfile profile) =>
        AnyHeat().Match(profile.InitialNote) is { Success: true } m ? $"{m.Groups[1].Value} °C" : $"{profile.OvenC} °C";

    // "20 min to brown" from "220°C to brown"; a note that isn't led by its heat follows a dot ("20 min · for the crackling").
    private static string InitialSub(RoastProfile profile, int minutes)
    {
        var note = profile.InitialNote.Trim();
        var time = Time.Format(minutes);
        if (note.Length == 0) return time;
        var lead = LeadingHeat().Match(note);
        if (lead.Success)
        {
            var rest = note[lead.Length..].Trim();
            return rest.Length > 0 ? $"{time} {rest}" : time;
        }

        return $"{time} · {note}";
    }
}
