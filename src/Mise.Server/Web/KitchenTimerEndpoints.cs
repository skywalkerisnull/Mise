using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Mise.Server.Auth;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Cooking.Timers;

namespace Mise.Server.Web;

/// <summary>
/// The kitchen timer form posts (create, pause, resume, +1 min, dismiss), each a plain form post answered with 303 See
/// Other to the form's <c>back</c>. With htmx the answer is the screen's timers region: <c>#cook-live</c> when it came
/// from cook mode, <c>#kitchen-timers</c> from the Cook tab. Any member may manage any timer (the API re-checks every
/// call). Antiforgery-checked: every one reads the posted form.
/// </summary>
internal static class KitchenTimerEndpoints
{
    public static void MapKitchenTimerEndpoints(this WebApplication app)
    {
        app.MapPost("/cook/timers", (IFormCollection form, HttpContext http) =>
        {
            var (label, seconds, error) = KitchenTimerInput.Read(key => form[key].FirstOrDefault());
            var session = form["session"].FirstOrDefault() is { Length: > 0 } s ? s : null;
            return ActAsync(http, form, error is null ? (api, ct) => api.CreateKitchenTimerAsync(label, seconds, session, ct) : null, error);
        }).TimerAction();
        app.MapPost("/cook/timers/{id}/pause", (string id, IFormCollection form, HttpContext http) =>
            ActAsync(http, form, (api, ct) => api.PauseKitchenTimerAsync(id, ct))).TimerAction();
        app.MapPost("/cook/timers/{id}/resume", (string id, IFormCollection form, HttpContext http) =>
            ActAsync(http, form, (api, ct) => api.ResumeKitchenTimerAsync(id, ct))).TimerAction();
        app.MapPost("/cook/timers/{id}/add", (string id, IFormCollection form, HttpContext http) =>
            ActAsync(http, form, (api, ct) => api.AddKitchenTimerTimeAsync(id, 60, ct))).TimerAction();
        app.MapPost("/cook/timers/{id}/dismiss", (string id, IFormCollection form, HttpContext http) =>
            ActAsync(http, form, (api, ct) => api.DismissKitchenTimerAsync(id, ct))).TimerAction();

        // The Cook tab's timers, re-fetched by kitchen-timers.js when the hub says they changed.
        app.MapGet(KitchenTimersModel.LiveUrl, async (HttpContext http, CancellationToken ct) =>
            new RazorComponentResult<KitchenTimersPanel>(await PanelAsync(http, null, ct))).RequireAuthorization(MisePolicies.Member);
    }

    private static RouteHandlerBuilder TimerAction(this RouteHandlerBuilder builder) =>
        builder.RequireAuthorization(MisePolicies.Member).WithMetadata(new RequireAntiforgeryTokenAttribute());

    /// <summary>
    /// One timer action, then the answer for the screen it came from. A refusal is shown in that screen's alert: cook
    /// mode's at the top of <c>#cook-live</c> (<c>error=</c> without htmx), the Cook tab's in its timers.
    /// </summary>
    private static async Task<IResult> ActAsync(HttpContext http, IFormCollection form,
        Func<MiseApiClient, CancellationToken, Task<Mise.Contracts.Cooking.V1.KitchenTimer>>? call, string? error = null)
    {
        var api = http.RequestServices.GetRequiredService<MiseApiClient>();
        if (call is not null)
        {
            try
            {
                await call(api, http.RequestAborted);
            }
            catch (ApiValidationException e)
            {
                error = e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message;
            }
            catch (MiseApiClient.ApiNotFoundException)
            {
                error = "That timer isn't there any more: someone may have dismissed it.";
            }
        }

        if (error is not null && error.Length > 300) error = error[..300];
        var back = form["back"].FirstOrDefault();
        if (SessionOf(back) is { } session)
        {
            var parsed = CookSessionModel.ParseBack(session, back);
            return await CookEndpoints.AnswerAsync(http, session, parsed, parsed, error);
        }

        if (!CookEndpoints.IsHtmx(http))
        {
            return CookEndpoints.SeeOther(http, error is null ? KitchenTimersModel.CookTabUrl : $"{KitchenTimersModel.CookTabUrl}?timerError={Uri.EscapeDataString(error)}#kitchen-timers");
        }

        return new RazorComponentResult<KitchenTimersPanel>(await PanelAsync(http, error, http.RequestAborted));
    }

    /// <summary>The Cook tab's timers panel's parameters.</summary>
    internal static async Task<Dictionary<string, object?>> PanelAsync(HttpContext http, string? error, CancellationToken ct)
    {
        var model = await LoadAsync(http.RequestServices, error, ct);
        return new() { ["Model"] = model, ["Id"] = "kitchen-timers", ["Heading"] = true, ["Live"] = true };
    }

    /// <summary>The Cook tab's timers: all of the household's, with the people for "set by".</summary>
    internal static async Task<KitchenTimersModel> LoadAsync(IServiceProvider services, string? error, CancellationToken ct)
    {
        var api = services.GetRequiredService<MiseApiClient>();
        var timersTask = api.ListKitchenTimersAsync(ct);
        var people = await api.ListPeopleAsync(ct);
        var timers = await timersTask;
        return KitchenTimersModel.From(timers, services.GetRequiredService<TimeProvider>().GetUtcNow(), Weeks.Zone(services.GetRequiredService<IConfiguration>())) with
        {
            People = people, MeId = people.FirstOrDefault(p => p.IsMe)?.Id ?? "", Error = error,
        };
    }

    /// <summary>The session a form's <c>back</c> is in ("/cook/sessions/{id}…"), or null for anywhere else.</summary>
    internal static string? SessionOf(string? back)
    {
        const string root = "/cook/sessions/";
        if (back is null || !back.StartsWith(root, StringComparison.Ordinal)) return null;
        var rest = back[root.Length..];
        var end = rest.IndexOfAny(['/', '?', '#']);
        var id = Uri.UnescapeDataString(end < 0 ? rest : rest[..end]);
        return id.Length > 0 ? id : null;
    }
}
