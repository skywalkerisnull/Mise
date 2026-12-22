using System.Globalization;
using Mise.Contracts.Notifications.V1;

namespace Mise.Server.Web;

/// <summary>The words of the notifications page (/notifications). Pure.</summary>
public static class NotificationText
{
    private static readonly CultureInfo Au = CultureInfo.GetCultureInfo("en-AU");

    /// <summary>The thaw lead's choices: "On the day", "The day before", "2 days before" … up to 7.</summary>
    public static IReadOnlyList<(int Days, string Text)> LeadChoices { get; } =
        [.. Enumerable.Range(0, Notifications.ThawLeadSetting.MaxDays + 1).Select(d => (d, DaysBefore(d)))];

    public static string DaysBefore(int days) => days switch
    {
        0 => "On the day",
        1 => "The day before",
        _ => $"{days} days before",
    };

    /// <summary>What happened, from the page's ?done= after a form post; null for nothing (or something unknown).</summary>
    public static string? Done(string? done, int? sent, int? failed) => done switch
    {
        "saved" => "Saved.",
        "on" => "Notifications are on for this phone.",
        "off" => "Turned off for that device.",
        "resumed" => "Turned on again for that device.",
        "removed" => "That device won't get notifications any more.",
        "test" when sent > 0 && failed > 0 => $"Sent to {Devices(sent.Value)}; {Devices(failed.Value)} didn't take it.",
        "test" when sent > 0 => $"Sent to {Devices(sent.Value)}. It should show in a moment.",
        "test" => "It didn't reach any device. Turn notifications on again on the phone.",
        _ => null,
    };

    public static string Devices(int n) => n == 1 ? "1 device" : $"{n} devices";

    /// <summary>"web.push.apple.com · added 22 Dec · last sent 5:10 pm 23 Dec".</summary>
    public static string DeviceLine(PushDevice device, TimeZoneInfo zone)
    {
        var parts = new List<string>();
        if (device.PushService.Length > 0) parts.Add(device.PushService);
        if (device.CreateTime is { } created) parts.Add($"added {TimeZoneInfo.ConvertTime(created.ToDateTimeOffset(), zone).ToString("d MMM", Au)}");
        if (device.LastSentTime is { } sent)
        {
            var local = TimeZoneInfo.ConvertTime(sent.ToDateTimeOffset(), zone);
            parts.Add($"last sent {local.ToString("h:mm tt", Au).ToLowerInvariant()} {local.ToString("d MMM", Au)}");
        }

        if (!device.Enabled) parts.Add("turned off");
        return string.Join(" · ", parts);
    }
}
