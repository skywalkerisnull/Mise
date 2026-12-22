using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Notifications.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Household;
using Mise.Server.Infrastructure;
using Mise.Server.Plans;
using Npgsql;

namespace Mise.Server.Notifications;

/// <summary>Hand-written handlers behind the generated <c>NotificationService</c> base: each caller's own devices and preferences.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class NotificationGrpcService(MiseDbContext db, PersonDirectory people, VapidKeys vapid, NotificationSender sender, TimeProvider clock)
    : NotificationService.NotificationServiceBase
{
    public const int MaxDevices = 20;

    public override async Task<GetVapidPublicKeyResponse> GetVapidPublicKey(GetVapidPublicKeyRequest request, ServerCallContext context) =>
        new() { PublicKey = (await vapid.GetAsync(context.CancellationToken)).PublicKey };

    public override async Task<CreatePushDeviceResponse> CreatePushDevice(CreatePushDeviceRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var given = request.Device ?? throw RpcErrors.Invalid("device", "Give the browser's subscription.");
        var endpoint = given.Endpoint.Trim();
        var errors = PushEndpoints.Problems(endpoint, given.P256Dh.Trim(), given.Auth.Trim());
        if (given.Label.Trim().Length > PushEndpoints.MaxLabel) errors["label"] = $"Keep the name to {PushEndpoints.MaxLabel} characters.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, ct);
        var label = given.Label.Trim() is { Length: > 0 } l ? l : PushEndpoints.LabelFor(context.GetHttpContext().Request.Headers.UserAgent, endpoint);
        if (label.Length > PushEndpoints.MaxLabel) label = label[..PushEndpoints.MaxLabel];
        for (var attempt = 1; ; attempt++)
        {
            // The same browser subscribing again is the same device: kept up to date, and the caller's now.
            var device = await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == endpoint, ct);
            if (device is null)
            {
                if (await db.PushSubscriptions.CountAsync(s => s.PersonId == me.Id, ct) >= MaxDevices)
                {
                    throw RpcErrors.FailedPrecondition($"That's {MaxDevices} devices already: remove one first.");
                }

                device = new PushSubscriptionEntity { Id = Guid.CreateVersion7(), Endpoint = endpoint, P256dh = "", Auth = "", CreatedAt = clock.GetUtcNow() };
                db.PushSubscriptions.Add(device);
            }

            device.PersonId = me.Id;
            device.P256dh = given.P256Dh.Trim();
            device.Auth = given.Auth.Trim();
            // Signed up again with no name given: it keeps the one it had.
            device.Label = given.Label.Trim().Length == 0 && device.Label.Length > 0 ? device.Label : label;
            device.Enabled = true;
            device.Failures = 0;
            try
            {
                await db.SaveChangesAsync(ct);
                return new CreatePushDeviceResponse { Device = ToContract(device) };
            }
            catch (DbUpdateException e) when (attempt < 3 && e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // The same subscription posted twice at once: the other got in first, so update that one.
                db.ChangeTracker.Clear();
            }
        }
    }

    public override async Task<ListPushDevicesResponse> ListPushDevices(ListPushDevicesRequest request, ServerCallContext context)
    {
        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, context.CancellationToken);
        var devices = await db.PushSubscriptions.AsNoTracking().Where(s => s.PersonId == me.Id)
            .OrderByDescending(s => s.CreatedAt).ThenBy(s => s.Id).ToListAsync(context.CancellationToken);
        var response = new ListPushDevicesResponse();
        response.Devices.AddRange(devices.Select(ToContract));
        return response;
    }

    public override async Task<UpdatePushDeviceResponse> UpdatePushDevice(UpdatePushDeviceRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        if (request.HasLabel && request.Label.Trim().Length > PushEndpoints.MaxLabel) throw RpcErrors.Invalid("label", $"Keep the name to {PushEndpoints.MaxLabel} characters.");
        var device = await MineAsync(request.Id, context);
        if (request.HasEnabled) device.Enabled = request.Enabled;
        if (request.HasLabel) device.Label = request.Label.Trim();
        await db.SaveChangesAsync(ct);
        return new UpdatePushDeviceResponse { Device = ToContract(device) };
    }

    public override async Task<DeletePushDeviceResponse> DeletePushDevice(DeletePushDeviceRequest request, ServerCallContext context)
    {
        var device = await MineAsync(request.Id, context);
        db.PushSubscriptions.Remove(device);
        await db.SaveChangesAsync(context.CancellationToken);
        return new DeletePushDeviceResponse();
    }

    public override async Task<GetNotificationPreferencesResponse> GetNotificationPreferences(GetNotificationPreferencesRequest request, ServerCallContext context)
    {
        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, context.CancellationToken);
        return new GetNotificationPreferencesResponse { Preferences = await PreferencesAsync(me.Id, context.CancellationToken) };
    }

    public override async Task<UpdateNotificationPreferencesResponse> UpdateNotificationPreferences(UpdateNotificationPreferencesRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var errors = new Dictionary<string, string>();
        foreach (var setting in request.Kinds)
        {
            if (NotificationKinds.Find(setting.Kind) is null) errors["kinds"] = $"There's no kind of notification called \"{(setting.Kind.Length > 40 ? setting.Kind[..40] : setting.Kind)}\".";
        }

        ThawLeadSetting? lead = null;
        if (request.ThawLead is { } given)
        {
            if (given.DaysBefore is < 0 or > ThawLeadSetting.MaxDays) errors["thaw_lead.days_before"] = $"Say how many days before: 0 to {ThawLeadSetting.MaxDays}.";
            if (!ServeTimes.TryParse(given.Time, out var time) || time is null) errors["thaw_lead.time"] = ServeTimes.Problem;
            else lead = new ThawLeadSetting(given.DaysBefore, time.Value);
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);
        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, ct);
        var rows = await db.NotificationPreferences.Where(p => p.PersonId == me.Id).ToListAsync(ct);
        NotificationPreferenceEntity Row(NotificationKind kind)
        {
            if (rows.FirstOrDefault(r => r.Kind == kind.Id) is { } row) return row;
            row = new NotificationPreferenceEntity { PersonId = me.Id, Kind = kind.Id, Enabled = kind.DefaultOn };
            db.NotificationPreferences.Add(row);
            rows.Add(row);
            return row;
        }

        var now = clock.GetUtcNow();
        foreach (var setting in request.Kinds.GroupBy(k => k.Kind).Select(g => g.Last()))
        {
            var row = Row(NotificationKinds.Find(setting.Kind)!);
            row.Enabled = setting.Enabled;
            row.UpdatedAt = now;
        }

        if (lead is not null)
        {
            var row = Row(NotificationKinds.Thaw);
            row.LeadDays = (short)lead.DaysBefore;
            row.LeadTime = lead.Time;
            row.UpdatedAt = now;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Two saves at once from two of the person's devices: say so rather than half-apply.
            throw RpcErrors.FailedPrecondition("Your settings changed at the same moment on another device: try again.");
        }

        return new UpdateNotificationPreferencesResponse { Preferences = await PreferencesAsync(me.Id, ct) };
    }

    public override async Task<SendTestNotificationResponse> SendTestNotification(SendTestNotificationRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, ct);
        if (!await db.PushSubscriptions.AnyAsync(s => s.PersonId == me.Id && s.Enabled, ct))
        {
            throw RpcErrors.FailedPrecondition("Turn on notifications on a phone first: there's nowhere to send it.");
        }

        var (delivered, failed) = await sender.SendAsync(me.Id,
            new PushPayload("Mise notifications are on", "This is what they look like. Tap to see your settings.", "/notifications", "test"),
            TimeSpan.FromMinutes(10), urgent: false, ct);
        return new SendTestNotificationResponse { Delivered = delivered, Failed = failed };
    }

    private async Task<NotificationPreferences> PreferencesAsync(Guid personId, CancellationToken ct)
    {
        var rows = await db.NotificationPreferences.AsNoTracking().Where(p => p.PersonId == personId).ToListAsync(ct);
        var set = rows.ToDictionary(r => r.Kind, r => r.Enabled);
        var preferences = new NotificationPreferences();
        preferences.Kinds.AddRange(NotificationKinds.All.Select(k => new NotificationKindSetting
        {
            Kind = k.Id, Title = k.Title, Description = k.Description, Enabled = NotificationRules.IsOn(k, set), DefaultEnabled = k.DefaultOn,
        }));
        var thaw = rows.FirstOrDefault(r => r.Kind == NotificationKinds.Thaw.Id);
        var lead = new ThawLeadSetting(thaw?.LeadDays ?? ThawLeadSetting.Default.DaysBefore, thaw?.LeadTime ?? ThawLeadSetting.Default.Time);
        preferences.ThawLead = new ThawLead { DaysBefore = lead.DaysBefore, Time = ServeTimes.ToText(lead.Time) };
        return preferences;
    }

    /// <summary>One of the caller's own devices, tracked; another person's is NOT_FOUND, as if it weren't there.</summary>
    private async Task<PushSubscriptionEntity> MineAsync(string id, ServerCallContext context)
    {
        var me = await people.EnsureCallerAsync(context.GetHttpContext().User, context.CancellationToken);
        var guid = Guid.TryParse(id, out var g) ? g : throw RpcErrors.NotFound("Device");
        return await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Id == guid && s.PersonId == me.Id, context.CancellationToken)
            ?? throw RpcErrors.NotFound("Device");
    }

    private static PushDevice ToContract(PushSubscriptionEntity s)
    {
        var device = new PushDevice
        {
            Id = s.Id.ToString(),
            Endpoint = s.Endpoint,
            Label = s.Label,
            Enabled = s.Enabled,
            CreateTime = Timestamp.FromDateTimeOffset(s.CreatedAt),
            PushService = PushEndpoints.Service(s.Endpoint),
        };
        if (s.LastSentAt is { } sent) device.LastSentTime = Timestamp.FromDateTimeOffset(sent);
        return device;
    }
}
