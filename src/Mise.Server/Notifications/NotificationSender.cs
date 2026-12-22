using Microsoft.EntityFrameworkCore;
using Mise.Server.Data;

namespace Mise.Server.Notifications;

/// <summary>
/// Sends notifications to people's devices. A notification that's due (rather than a test) is first claimed in the
/// <c>notifications_sent</c> log, keyed by person, kind, subject and due time: only the claim that gets in sends, so a
/// restart, a second instance or the next tick never sends it twice.
/// </summary>
public sealed class NotificationSender(MiseDbContext db, IPushTransport transport, TimeProvider clock, ILogger<NotificationSender> log)
{
    /// <summary>The people who'd get <paramref name="kind"/>: they have a device turned on and the kind on (or left at its default).</summary>
    public async Task<IReadOnlyList<Guid>> HaveOnAsync(NotificationKind kind, CancellationToken ct)
    {
        var people = await db.PushSubscriptions.AsNoTracking().Where(s => s.Enabled).Select(s => s.PersonId).Distinct().ToListAsync(ct);
        if (people.Count == 0) return [];
        var set = await db.NotificationPreferences.AsNoTracking().Where(p => p.Kind == kind.Id && people.Contains(p.PersonId))
            .ToDictionaryAsync(p => p.PersonId, p => p.Enabled, ct);
        return [.. people.Where(p => set.TryGetValue(p, out var on) ? on : kind.DefaultOn)];
    }

    /// <summary>
    /// Sends a due notification to one person, unless it has been sent (or is being sent) already. Returns whether this
    /// call sent it.
    /// </summary>
    public async Task<bool> SendOnceAsync(Guid personId, NotificationKind kind, string subject, DateTimeOffset due, PushPayload payload, CancellationToken ct)
    {
        // To the second: the same moment worked out again is the same row.
        var at = new DateTimeOffset(due.UtcTicks - due.UtcTicks % TimeSpan.TicksPerSecond, TimeSpan.Zero);
        var key = subject.Length > 120 ? subject[..120] : subject;
        var claimed = await db.Database.ExecuteSqlAsync(
            $"INSERT INTO notifications_sent (person_id, kind, subject, due_at, sent_at) VALUES ({personId}, {kind.Id}, {key}, {at}, {clock.GetUtcNow()}) ON CONFLICT DO NOTHING", ct);
        if (claimed == 0) return false;
        var urgent = kind == NotificationKinds.CookTimers || kind == NotificationKinds.StartBy;
        await SendAsync(personId, payload, NotificationRules.Grace(kind), urgent, ct);
        return true;
    }

    /// <summary>Sends to each of the person's devices that's turned on; a device its push service says is gone is removed.</summary>
    public async Task<(int Delivered, int Failed)> SendAsync(Guid personId, PushPayload payload, TimeSpan timeToLive, bool urgent, CancellationToken ct)
    {
        var devices = await db.PushSubscriptions.Where(s => s.PersonId == personId && s.Enabled).ToListAsync(ct);
        var (delivered, failed) = (0, 0);
        foreach (var device in devices)
        {
            PushOutcome outcome;
            try
            {
                outcome = await transport.SendAsync(device, payload, timeToLive, urgent, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning(e, "Push to {Service} failed", PushEndpoints.Service(device.Endpoint));
                outcome = PushOutcome.Failed;
            }

            switch (outcome)
            {
                case PushOutcome.Delivered:
                    delivered++;
                    device.LastSentAt = clock.GetUtcNow();
                    device.Failures = 0;
                    break;
                case PushOutcome.Gone:
                    failed++;
                    db.PushSubscriptions.Remove(device);
                    break;
                default:
                    failed++;
                    device.Failures++;
                    break;
            }
        }

        if (devices.Count > 0)
        {
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                // Removed meanwhile (the person took it away): nothing to record.
                db.ChangeTracker.Clear();
            }
        }

        return (delivered, failed);
    }
}
