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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not announce cook session {Id} at version {Version}")]
    private static partial void NotifyFailed(ILogger logger, Exception exception, Guid id, long version);
}
