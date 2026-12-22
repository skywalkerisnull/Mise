using System.Globalization;

namespace Mise.Server.Plans;

/// <summary>When a meal is served: HH:mm local time on its date (<c>MealEntry.serve_time</c>).</summary>
public static class ServeTimes
{
    private const string Format = "HH:mm";

    public const string Problem = "Give the time as HH:mm, e.g. 18:00.";

    /// <summary>Reads HH:mm (00:00 to 23:59); empty or blank is "not set".</summary>
    public static bool TryParse(string? text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        // TimeOnly reads "24:00" as midnight; the day has no 24th hour.
        if (text.Trim().StartsWith("24", StringComparison.Ordinal)) return false;
        if (!TimeOnly.TryParseExact(text.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        time = parsed;
        return true;
    }

    public static string ToText(TimeOnly? time) => time?.ToString(Format, CultureInfo.InvariantCulture) ?? "";

    /// <summary>The instant a meal on <paramref name="date"/> served at <paramref name="time"/> is, in the household's zone.</summary>
    public static DateTimeOffset At(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }
}
