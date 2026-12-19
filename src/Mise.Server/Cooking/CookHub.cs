using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Mise.Server.Auth;
using Mise.Server.Data;

namespace Mise.Server.Cooking;

/// <summary>
/// The notify-only hub (ADR-0004, the ARCH-010 carve-out for a push channel transcoding can't express). Open cook
/// pages <see cref="Watch"/> a session and hear <c>changed(id, version)</c> after each commit, then re-fetch over
/// HTTP; pages showing kitchen timers <see cref="WatchKitchen"/> and hear <c>timersChanged(stamp)</c> (ADR-0004 D6).
/// It carries no state and takes no changes: every change is a <c>/v1/cook-sessions</c> or <c>/v1/kitchen-timers</c> call.
/// </summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class CookHub(MiseDbContext db) : Hub
{
    /// <summary>The group every watcher of a session is in.</summary>
    public static string Group(Guid id) => $"cook-session:{id}";

    /// <summary>The group every page showing kitchen timers is in (the Cook tab and cook mode).</summary>
    public const string KitchenGroup = "kitchen-timers";

    /// <summary>
    /// Hear about changes to a session, finished or not, and get the version it is at. The connection joins the group
    /// before the version is read, so a change made after the answer is always heard; a page compares the answer with
    /// the version it shows and re-fetches only when it is behind. An unknown or malformed id is refused.
    /// </summary>
    public async Task<long> Watch(string sessionId)
    {
        if (!Guid.TryParse(sessionId, out var id)) throw new HubException("No such cook session.");

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(id), Context.ConnectionAborted);
        var version = await db.CookSessions.Where(s => s.Id == id).Select(s => (long?)s.Version)
            .SingleOrDefaultAsync(Context.ConnectionAborted);
        if (version is null)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(id), Context.ConnectionAborted);
            throw new HubException("No such cook session.");
        }

        return version.Value;
    }

    /// <summary>
    /// Hear <c>timersChanged(stamp)</c> whenever any kitchen timer changes, and get the stamp the timers are at now (0
    /// before the first). As with <see cref="Watch"/>, the connection joins first, so no change is missed; a page whose
    /// timers are at an older stamp re-fetches.
    /// </summary>
    public async Task<long> WatchKitchen()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, KitchenGroup, Context.ConnectionAborted);
        var latest = await db.KitchenTimers.MaxAsync(t => (DateTimeOffset?)t.UpdatedAt, Context.ConnectionAborted);
        return latest is { } at ? KitchenTimers.Stamp(at) : 0;
    }
}
