using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Mise.Server.Auth;
using Mise.Server.Data;

namespace Mise.Server.Cooking;

/// <summary>
/// The notify-only hub (ADR-0004, the ARCH-010 carve-out for a push channel transcoding can't express). Open cook
/// pages <see cref="Watch"/> a session and hear <c>changed(id, version)</c> after each commit, then re-fetch over
/// HTTP. It carries no state and takes no changes: every change is a <c>/v1/cook-sessions</c> call.
/// </summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class CookHub(MiseDbContext db) : Hub
{
    /// <summary>The group every watcher of a session is in.</summary>
    public static string Group(Guid id) => $"cook-session:{id}";

    /// <summary>Hear about changes to a session, finished or not. An unknown or malformed id is refused.</summary>
    public async Task Watch(string sessionId)
    {
        if (!Guid.TryParse(sessionId, out var id)
            || !await db.CookSessions.AnyAsync(s => s.Id == id, Context.ConnectionAborted))
        {
            throw new HubException("No such cook session.");
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, Group(id), Context.ConnectionAborted);
    }
}
