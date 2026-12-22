namespace Mise.Server.Notifications;

/// <summary>One kind of notification: its id (stored and sent over the API), its words, and whether it's on for someone who never said.</summary>
public sealed record NotificationKind(string Id, string Title, string Description, bool DefaultOn);

/// <summary>
/// Every kind of notification Mise sends, in the order the settings page shows them. The one list: a kind added here
/// shows up as its own toggle everywhere (the API lists these), on or off by its own default until a person says.
/// </summary>
public static class NotificationKinds
{
    public static readonly NotificationKind StartBy = new("start_by", "Time to start cooking",
        "15 minutes before a planned meal with a serve time needs starting, and again when it does. Goes to its cooks, or to everyone when nobody's named.", true);

    public static readonly NotificationKind CookTimers = new("cook_timers", "Timers and the oven",
        "When a cook-mode or kitchen timer is done, and when the oven or air fryer needs turning on, up, down or off, so you hear it with the phone locked.", true);

    public static readonly NotificationKind PlanActivity = new("plan_activity", "Plan changes",
        "When someone suggests a meal, votes, or a parent picks one. Never for what you did yourself.", true);

    public static readonly NotificationKind Thaw = new("thaw", "Thaw from the freezer",
        "Before a planned freezer meal: time to move it to the fridge. Goes to its cooks, or to everyone when nobody's named.", true);

    public static IReadOnlyList<NotificationKind> All { get; } = [StartBy, CookTimers, PlanActivity, Thaw];

    public static NotificationKind? Find(string id) => All.FirstOrDefault(k => k.Id == id);
}
