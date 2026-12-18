using System.Globalization;
using System.Text.RegularExpressions;
using Mise.Contracts.Cooking.V1;

namespace Mise.Server.Web;

/// <summary>The words on a recipe page's roast guide card (m-recipe-roast): "220 °C" for 20 min, then "22 min per kg". Pure.</summary>
public static partial class RoastGuideText
{
    /// <summary>
    /// The first stage's oven, read from the front of its note ("220°C to brown" → "220 °C"). A note that doesn't start
    /// with a temperature is shown as written; no note reads "Hot oven".
    /// </summary>
    public static string FirstStageHeat(RoastProfile profile)
    {
        var note = profile.InitialNote.Trim();
        if (LeadingCelsius().Match(note) is { Success: true } m) return $"{m.Groups[1].Value} °C";
        return note.Length > 0 ? note : "Hot oven";
    }

    /// <summary>The default doneness's rate ("22 min per kg"): the guide's first timing, as the start sheet assumes.</summary>
    public static string PerKg(RoastProfile profile) => profile.Timings.Count > 0
        ? $"{profile.Timings[0].MinutesPerKg.ToString("0.##", CultureInfo.InvariantCulture)} min per kg"
        : "by weight";

    [GeneratedRegex(@"^(\d{2,3})\s*°\s*C\b", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingCelsius();
}
