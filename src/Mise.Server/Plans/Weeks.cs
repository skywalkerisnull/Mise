using System.Globalization;

namespace Mise.Server.Plans;

/// <summary>The household plans Saturday to Friday: the big shop is on Saturday.</summary>
public static class Weeks
{
    public const DayOfWeek FirstDay = DayOfWeek.Saturday;
    private const string Format = "yyyy-MM-dd";

    public static DateOnly StartOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek - (int)FirstDay + 7) % 7));

    public static IEnumerable<DateOnly> Days(DateOnly weekStart) => Enumerable.Range(0, 7).Select(weekStart.AddDays);

    public static bool TryParse(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    public static string ToText(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>Today in the household's time zone (config Mise:TimeZone, default Australia/Brisbane).</summary>
    public static DateOnly Today(TimeProvider clock, IConfiguration configuration) => LocalDate(clock.GetUtcNow(), configuration);

    /// <summary>The household's date at <paramref name="instant"/> (config Mise:TimeZone, default Australia/Brisbane).</summary>
    public static DateOnly LocalDate(DateTimeOffset instant, IConfiguration configuration) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone(configuration)).DateTime);

    /// <summary>The household's time zone (config Mise:TimeZone, default Australia/Brisbane; UTC when unknown).</summary>
    public static TimeZoneInfo Zone(IConfiguration configuration)
    {
        var zoneId = configuration["Mise:TimeZone"] ?? "Australia/Brisbane";
        return TimeZoneInfo.TryFindSystemTimeZoneById(zoneId, out var found) ? found : TimeZoneInfo.Utc;
    }
}
