using System.ComponentModel;
using Mise.Contracts.Notifications.V1;
using Mise.Server.Web;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>The caller's own notifications: what they're told about, and the phones it goes to.</summary>
[McpServerToolType]
internal sealed class NotificationTools(MiseApiClient api)
{
    private const string DeviceId = "From list_my_devices.";

    [Rpc("GetNotificationPreferences")]
    [McpServerTool(Name = "get_notification_settings", Title = "My notifications", ReadOnly = true, OpenWorld = false)]
    [Description("What the caller gets notifications about: every kind there is (start-by, timers and the oven, plan changes, thawing from the freezer, and any added later), each on or off, and when thaw reminders come (days before, at a time of day). Only the caller's own.")]
    public async Task<string> Settings(CancellationToken ct) => McpJson.Of(await api.GetNotificationPreferencesAsync(ct));

    [Rpc("UpdateNotificationPreferences")]
    [McpServerTool(Name = "set_notification_settings", Title = "Change my notifications", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Turns kinds of notification on or off for the caller, and sets when thaw reminders come. Only what's given changes. Kinds are those get_notification_settings lists.")]
    public async Task<string> SetSettings(
        [Description("Kinds to turn on, by id (e.g. start_by, cook_timers, plan_activity, thaw).")] string[]? turnOn = null,
        [Description("Kinds to turn off, by id.")] string[]? turnOff = null,
        [Description("Thaw reminders this many days before the meal, 0 to 7 (0: on the day). Give with thawTime.")] int? thawDaysBefore = null,
        [Description("Thaw reminders at this time of day, HH:mm (household time), e.g. 17:00. Give with thawDaysBefore.")] string? thawTime = null,
        CancellationToken ct = default)
    {
        var kinds = (turnOn ?? []).Select(k => (k, true)).Concat((turnOff ?? []).Select(k => (k, false)));
        ThawLead? lead = null;
        if (thawDaysBefore is not null || thawTime is not null)
        {
            var current = (await api.GetNotificationPreferencesAsync(ct)).ThawLead;
            lead = new ThawLead { DaysBefore = thawDaysBefore ?? current?.DaysBefore ?? 1, Time = thawTime ?? current?.Time ?? "17:00" };
        }

        return McpJson.Of(await api.UpdateNotificationPreferencesAsync(kinds, lead, ct));
    }

    [Rpc("ListPushDevices")]
    [McpServerTool(Name = "list_my_devices", Title = "My devices", ReadOnly = true, OpenWorld = false)]
    [Description("The phones and computers the caller gets notifications on, each on or off, with when one last reached it.")]
    public async Task<string> Devices(CancellationToken ct) => McpJson.Of(("devices", await api.ListPushDevicesAsync(ct)));

    [Rpc("UpdatePushDevice")]
    [McpServerTool(Name = "set_device_notifications", Title = "Turn a device on or off", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Turns notifications on or off for one of the caller's devices, or renames it. Only what's given changes.")]
    public async Task<string> SetDevice([Description(DeviceId)] string deviceId, bool? enabled = null,
        [Description("A new name for it, e.g. \"Kitchen iPad\".")] string? name = null, CancellationToken ct = default) =>
        McpJson.Of(await api.UpdatePushDeviceAsync(deviceId, enabled, name, ct));

    [Rpc("DeletePushDevice")]
    [McpServerTool(Name = "remove_device", Title = "Remove a device", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes one of the caller's devices: it gets no more notifications until it's turned on again from that phone. Ask first.")]
    public async Task<string> Remove([Description(DeviceId)] string deviceId, CancellationToken ct)
    {
        await api.DeletePushDeviceAsync(deviceId, ct);
        return McpJson.Of(("removed", deviceId));
    }

    [Rpc("SendTestNotification")]
    [McpServerTool(Name = "send_test_notification", Title = "Send a test", Destructive = false, OpenWorld = true)]
    [Description("Sends a test notification to each of the caller's devices that's on, and says how many it reached.")]
    public async Task<string> Test(CancellationToken ct) => McpJson.Of(await api.SendTestNotificationAsync(ct));

    [Rpc("GetVapidPublicKey", "CreatePushDevice")]
    [McpServerTool(Name = "push_signup_help", Title = "Notifications on a phone", ReadOnly = true, OpenWorld = false)]
    [Description("How a phone gets notifications. Signing a device up is for its browser (the Push API), not for an assistant: this says where to do it and gives the key a browser subscribes with.")]
    public async Task<string> Help(CancellationToken ct) => McpJson.Of(
        ("howTo", "Open Mise on the phone, go to More, then Notifications, and tap \"Turn on notifications on this phone\". On an iPhone, add Mise to the Home Screen first (iOS 16.4 or later)."),
        ("page", "/notifications"),
        ("vapidPublicKey", await api.GetVapidPublicKeyAsync(ct)));
}
