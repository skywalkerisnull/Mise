using Mise.Contracts.Cooking.V1;

namespace Mise.Server.Web.Components.Cooking.Timers;

/// <summary>The attributes kitchen-timers.js counts a timer down by: its id, state, end (ms since 1970, on the server's
/// clock), name, and the aria-label to keep up to date with "{left}" read out.</summary>
internal static class KitchenTimerLive
{
    public static Dictionary<string, object> Attributes(KitchenTimersModel model, KitchenTimer timer, string aria)
    {
        var attributes = new Dictionary<string, object>
        {
            ["data-kt-id"] = timer.Id,
            ["data-kt-state"] = model.DataState(timer),
            ["data-kt-label"] = timer.Label,
        };
        if (model.StateOf(timer) == KitchenTimerState.Running)
        {
            attributes["data-kt-end"] = KitchenTimersModel.EndAttribute(timer) ?? "";
            attributes["data-kt-aria"] = aria;
        }

        return attributes;
    }
}
