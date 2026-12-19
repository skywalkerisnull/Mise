using Microsoft.AspNetCore.SignalR;

namespace Mise.Server.Cooking;

/// <summary>
/// Tells a session's watchers it changed, after the change commits. Only the id and new version go out: pages
/// re-fetch the state over HTTP. A notification that fails is logged and never fails the RPC that made the change.
/// </summary>
public sealed partial class CookSessionNotifier(IHubContext<CookHub> hub, ILogger<CookSessionNotifier> log)
{
    public async Task ChangedAsync(Guid id, long version)
    {
        try
        {
            await hub.Clients.Group(CookHub.Group(id)).SendAsync("changed", id.ToString(), version);
        }
        catch (Exception ex)
        {
            NotifyFailed(log, ex, id, version);
        }
    }

    /// <summary>
    /// Tells every page showing kitchen timers that they changed: the <see cref="CookHub.KitchenGroup"/>, and the session's
    /// group too for a session's timer. Only the stamp goes out; a page already at that stamp does nothing.
    /// </summary>
    public async Task TimersChangedAsync(Guid? sessionId, long stamp)
    {
        try
        {
            IReadOnlyList<string> groups = sessionId is { } id ? [CookHub.KitchenGroup, CookHub.Group(id)] : [CookHub.KitchenGroup];
            await hub.Clients.Groups(groups).SendAsync("timersChanged", stamp);
        }
        catch (Exception ex)
        {
            TimersNotifyFailed(log, ex, stamp);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not announce the kitchen timers at stamp {Stamp}")]
    private static partial void TimersNotifyFailed(ILogger logger, Exception exception, long stamp);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not announce cook session {Id} at version {Version}")]
    private static partial void NotifyFailed(ILogger logger, Exception exception, Guid id, long version);
}
