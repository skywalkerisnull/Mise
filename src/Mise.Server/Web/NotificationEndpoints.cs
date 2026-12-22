using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Mise.Contracts.Notifications.V1;
using Mise.Server.Notifications;
using Mise.Server.Web.Components.Notifications;

namespace Mise.Server.Web;

/// <summary>
/// The notifications page's form posts (/notifications). Each is a plain post that comes back to the page saying what
/// happened; the preferences form, under htmx, swaps itself instead. All go through the API as the signed-in person,
/// which keeps each person to their own devices and settings. Needs only the fallback policy: children manage their own.
/// </summary>
public static class NotificationEndpoints
{
    private const string Page = "/notifications";

    public static void MapNotificationEndpoints(this WebApplication app)
    {
        app.MapPost("/notifications/preferences", async Task<IResult> ([FromForm] PreferencesForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            var on = (form.On ?? []).ToHashSet(StringComparer.Ordinal);
            var kinds = (form.Kind ?? []).Distinct(StringComparer.Ordinal).Select(k => (k, on.Contains(k))).ToList();
            ThawLead? lead = form.ThawDays is { } days && form.ThawTime is { Length: > 0 } time ? new ThawLead { DaysBefore = days, Time = time } : null;
            string? error = null;
            try
            {
                await api.UpdateNotificationPreferencesAsync(kinds, lead, ct);
            }
            catch (ApiValidationException e)
            {
                error = e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message;
            }

            if (!http.Request.Headers.ContainsKey("HX-Request")) return Back(error is null ? "saved" : null, error);
            // The form stays as it is (it holds what was just chosen): only its status line changes.
            return new RazorComponentResult<SettingsStatus>(new { Message = error is null ? NotificationText.Done("saved", null, null) : null, Error = error });
        });

        // The browser's subscription, posted by js/notifications.js once the phone has said yes.
        app.MapPost("/notifications/devices", async ([FromForm] DeviceForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            var endpoint = form.Endpoint ?? "";
            var device = new PushDevice
            {
                Endpoint = endpoint,
                P256Dh = form.P256dh ?? "",
                Auth = form.Auth ?? "",
                // The API sees the web front end, not the phone: name it from the phone's own browser.
                Label = form.Label is { Length: > 0 } l ? l : PushEndpoints.LabelFor(http.Request.Headers.UserAgent, endpoint),
            };
            return await TryAsync(() => api.CreatePushDeviceAsync(device, ct), "on");
        });

        app.MapPost("/notifications/devices/{id}/enabled", async (string id, [FromForm] EnabledForm form, MiseApiClient api, CancellationToken ct) =>
            await TryAsync(() => api.UpdatePushDeviceAsync(id, form.Enabled, null, ct), form.Enabled ? "resumed" : "off"));

        app.MapPost("/notifications/devices/{id}/delete", async (string id, MiseApiClient api, CancellationToken ct) =>
            await TryAsync(() => api.DeletePushDeviceAsync(id, ct), "removed"));

        app.MapPost("/notifications/test", async Task<IResult> (MiseApiClient api, CancellationToken ct) =>
        {
            try
            {
                var result = await api.SendTestNotificationAsync(ct);
                return Results.Redirect($"{Page}?done=test&sent={result.Delivered}&failed={result.Failed}");
            }
            catch (ApiValidationException e)
            {
                return Back(null, e.Message);
            }
        });
    }

    private static async Task<IResult> TryAsync(Func<Task> action, string done)
    {
        try
        {
            await action();
            return Back(done, null);
        }
        catch (ApiValidationException e)
        {
            return Back(null, e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message);
        }
        catch (MiseApiClient.ApiNotFoundException)
        {
            return Back(null, "That device isn't there any more.");
        }
    }

    private static IResult Back(string? done, string? error) => Results.Redirect(
        error is not null ? $"{Page}?error={Uri.EscapeDataString(error.Length > 300 ? error[..300] : error)}" : done is not null ? $"{Page}?done={done}" : Page);

    internal sealed class PreferencesForm
    {
        /// <summary>Every kind shown on the form: those not in <see cref="On"/> are off.</summary>
        public string[]? Kind { get; set; }
        /// <summary>The kinds ticked.</summary>
        public string[]? On { get; set; }
        public int? ThawDays { get; set; }
        /// <summary>"HH:mm", as an &lt;input type=time&gt; sends it.</summary>
        public string? ThawTime { get; set; }
    }

    internal sealed class DeviceForm
    {
        public string? Endpoint { get; set; }
        public string? P256dh { get; set; }
        public string? Auth { get; set; }
        public string? Label { get; set; }
    }

    internal sealed class EnabledForm
    {
        public bool Enabled { get; set; }
    }
}
