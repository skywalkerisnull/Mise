using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Mise.Server.Auth;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Cooking;
using Mise.Server.Web.Components.Cooking.Session;

namespace Mise.Server.Web;

/// <summary>
/// The cook session form posts. Each is a plain form post answered with 303 See Other. Starting and joining answer
/// htmx (HX-Request) with 204 and HX-Redirect, so htmx follows it as a full page load; cook mode's actions answer it
/// with <see cref="CookLive"/> for the form's <c>back</c>, which htmx swaps into <c>#cook-live</c>. Any member may cook
/// (the API re-checks every call). Antiforgery-checked: every one reads the posted form.
/// </summary>
internal static class CookEndpoints
{
    public static void MapCookEndpoints(this WebApplication app)
    {
        // Start a session from the sheet (htmx) or "Ready to start" (no JS): the sheet's fields, named as in its address.
        app.MapPost("/cook/sessions", async Task<IResult> (IFormCollection form, HttpContext http, MiseApiClient api, TimeProvider clock,
            IConfiguration configuration, CancellationToken ct) =>
        {
            var recipeId = form["recipe"].FirstOrDefault() ?? "";
            if (recipeId.Length == 0) return Results.NotFound();
            var query = StartCookingQuery.FromForm(form);
            var model = await StartCookingModel.LoadAsync(api, recipeId, query, clock.GetUtcNow(), Weeks.Zone(configuration), ct);
            if (model is null) return Results.NotFound();

            string? error = null;
            if (model.Running is null && model.StartRequest() is { } request)
            {
                try
                {
                    // Picks changed for the meal's dishes are saved to them first, so the plan and shopping list match the cook.
                    if (!model.Choices.OnlyThis)
                    {
                        foreach (var dish in model.DishPicks.Where(d => d.Changed)) await api.SetMealEntryPicksAsync(dish.Entry.Id, dish.Picks?.Names ?? [], ct);
                    }

                    // The weight weighed (and doneness) are kept on the planned meal, so the plan remembers them.
                    if (model.RoastToSave() is { } roast) await api.SetMealEntryRoastAsync(model.Entry!.Id, roast.Grams, roast.Doneness, ct);

                    var session = await api.StartCookSessionAsync(request, ct);
                    return Go(http, $"/cook/sessions/{Uri.EscapeDataString(session.Id)}");
                }
                catch (ApiValidationException e)
                {
                    error = e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message;
                }
            }

            // Refused, incomplete, or someone started it meanwhile: back to the sheet, which says why (or offers to join).
            if (IsHtmx(http))
            {
                if (error is not null)
                {
                    model = await StartCookingModel.LoadAsync(api, recipeId, query, clock.GetUtcNow(), Weeks.Zone(configuration), ct) ?? model;
                    model = model with { Errors = new Dictionary<string, string>(model.Errors) { [""] = error } };
                }

                http.Response.Headers["HX-Retarget"] = "#start-panel form.start-sheet";
                http.Response.Headers["HX-Reswap"] = "outerHTML";
                return new RazorComponentResult<StartCookingSheet>(new { Model = model });
            }

            var back = model.Url(start: false);
            return SeeOther(http, error is null ? back : $"{back}&error={Uri.EscapeDataString(error.Length > 300 ? error[..300] : error)}");
        }).RequireAuthorization(MisePolicies.Member).WithMetadata(new RequireAntiforgeryTokenAttribute());

        // "Join Dad and Ella" (the Cook tab) and "Join Dad" (the start sheet).
        app.MapPost("/cook/sessions/{id}/join", async Task<IResult> (string id, IFormCollection form, HttpContext http, MiseApiClient api,
            CancellationToken ct) =>
        {
            try
            {
                await api.JoinCookSessionAsync(id, ct);
            }
            catch (ApiValidationException)
            {
                // Finished meanwhile: the session's page says so.
            }

            return Go(http, $"/cook/sessions/{Uri.EscapeDataString(id)}");
        }).RequireAuthorization(MisePolicies.Member).WithMetadata(new RequireAntiforgeryTokenAttribute());

        // Cook mode: claims, ticks and timers. Each form carries "back", the address it was on.
        app.MapPost("/cook/sessions/{id}/steps/{n:int}/claim", (string id, int n, IFormCollection form, HttpContext http) =>
            ActAsync(http, id, form, (api, ct) => api.ClaimCookStepAsync(id, n, ct))).CookAction();
        app.MapPost("/cook/sessions/{id}/steps/{n:int}/release", (string id, int n, IFormCollection form, HttpContext http) =>
            ActAsync(http, id, form, (api, ct) => api.ReleaseCookStepAsync(id, n, ct))).CookAction();
        app.MapPost("/cook/sessions/{id}/steps/{n:int}/complete", (string id, int n, IFormCollection form, HttpContext http) =>
        {
            var reopen = form["reopen"].FirstOrDefault() == "true";
            var next = !reopen && form["next"].FirstOrDefault() == "1";
            var finish = next && form["finish"].FirstOrDefault() == "1";
            return ActAsync(http, id, form, async (api, ct) =>
                {
                    var session = await api.CompleteCookStepAsync(id, n, reopen, ct);
                    // "Finish" on the last step: checked again here, as another cook may have started a timer or undone a step since.
                    if (!finish || !CookSessionModel.ReadyToFinish(session, n, http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow())) return session;
                    return await api.FinishCookSessionAsync(id, PlanView.IsParent(http.User) && session.MealEntryId.Length > 0, 0, 0, "", "", ct);
                },
                next ? session => Onward(session, n) : null);
        }).CookAction();
        app.MapPost("/cook/sessions/{id}/ingredients/{i:int}/tick", (string id, int i, IFormCollection form, HttpContext http) =>
            ActAsync(http, id, form, (api, ct) => api.TickCookIngredientAsync(id, i, form["ticked"].FirstOrDefault() != "false", ct))).CookAction();
        app.MapPost("/cook/sessions/{id}/timers/start", (string id, IFormCollection form, HttpContext http) =>
        {
            var timer = form["timer"].FirstOrDefault() is { Length: > 0 } t ? t : null;
            int? step = int.TryParse(form["step"].FirstOrDefault(), out var s) && s > 0 ? s : null;
            var label = form["label"].FirstOrDefault()?.Trim() is { Length: > 0 } l ? l : null;
            int? minutes = int.TryParse(form["minutes"].FirstOrDefault(), out var m) ? m : null;
            if (timer is null && step is null && (label is not null || form.ContainsKey("minutes"))) minutes ??= 0;
            return ActAsync(http, id, form, (api, ct) => api.StartCookTimerAsync(id, timer, step, label, minutes, ct));
        }).CookAction();
        app.MapPost("/cook/sessions/{id}/timers/{t}/pause", (string id, string t, IFormCollection form, HttpContext http) =>
            ActAsync(http, id, form, (api, ct) => api.PauseCookTimerAsync(id, t, ct))).CookAction();
        app.MapPost("/cook/sessions/{id}/timers/{t}/reset", (string id, string t, IFormCollection form, HttpContext http) =>
            ActAsync(http, id, form, (api, ct) => api.ResetCookTimerAsync(id, t, ct))).CookAction();
        app.MapPost("/cook/sessions/{id}/timers/{t}/stop", (string id, string t, IFormCollection form, HttpContext http) =>
            ActAsync(http, id, form, (api, ct) => api.StopCookTimerAsync(id, t, ct))).CookAction();

        // Finish (m-cook-finished): "Mark as cooked" and "Freeze 4 portions" are parent-only, which the API re-checks; the
        // answer is the Cook tab, which says it's finished (ActAsync).
        app.MapPost("/cook/sessions/{id}/finish", (string id, IFormCollection form, HttpContext http) =>
        {
            var cooked = form["cooked"].FirstOrDefault() == "on";
            var freeze = int.TryParse(form["freeze"].FirstOrDefault(), out var f) ? f : 0;
            var perContainer = int.TryParse(form["perContainer"].FirstOrDefault(), out var each) ? each : 0;
            var part = form["part"].FirstOrDefault() ?? "";
            var note = form["note"].FirstOrDefault() ?? "";
            return ActAsync(http, id, form, (api, ct) => api.FinishCookSessionAsync(id, cooked, freeze, perContainer, part, note, ct));
        }).CookAction();

        // "Done with this?" on the Cook tab: ends a cook finished another way (or given up) without its steps; with cooked,
        // a parent also marks its meal cooked. Back to the Cook tab either way.
        app.MapPost("/cook/sessions/{id}/end", async Task<IResult> (string id, IFormCollection form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            string? error = null;
            try
            {
                await api.FinishCookSessionAsync(id, form["cooked"].FirstOrDefault() == "on", 0, 0, "", "", ct);
            }
            catch (ApiValidationException e)
            {
                error = e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message;
            }
            catch (ApiForbiddenException)
            {
                error = "Ask a parent to mark it cooked.";
            }
            catch (MiseApiClient.ApiNotFoundException)
            {
            }

            return Go(http, error is null ? "/cook" : $"/cook?timerError={Uri.EscapeDataString(error.Length > 300 ? error[..300] : error)}");
        }).CookAction();

        // The live fragment: this view at this step, re-fetched by cook-live.js (Task 8).
        app.MapGet("/cook/sessions/{id}/_live", async Task<IResult> (string id, string? view, string? step, HttpContext http, MiseApiClient api,
            TimeProvider clock, IConfiguration configuration, CancellationToken ct) =>
        {
            var v = Enum.TryParse<CookView>(view, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed) ? parsed : CookView.Step;
            int? n = int.TryParse(step, out var s) && s > 0 ? s : null;
            var model = await CookSessionModel.LoadAsync(api, id, v, n, clock.GetUtcNow(), Weeks.Zone(configuration), PlanView.IsParent(http.User), ct);
            return model is null ? Results.NotFound() : new RazorComponentResult<CookLive>(new { Model = model });
        }).RequireAuthorization(MisePolicies.Member);
    }

    private static RouteHandlerBuilder CookAction(this RouteHandlerBuilder builder) =>
        builder.RequireAuthorization(MisePolicies.Member).WithMetadata(new RequireAntiforgeryTokenAttribute());

    /// <summary>Where "Next" goes once step <paramref name="n"/> is ticked off: the next step, or the finish screen.</summary>
    private static (string Url, CookView View, int? Step) Onward(Mise.Contracts.Cooking.V1.CookSession session, int n)
    {
        var root = $"/cook/sessions/{Uri.EscapeDataString(session.Id)}";
        return session.Plan.Steps.Any(s => s.Number == n + 1) ? ($"{root}?step={n + 1}", CookView.Step, n + 1) : ($"{root}/finish", CookView.Finish, null);
    }

    /// <summary>
    /// One cook mode action. Without htmx: 303 to the form's <c>back</c> (or onward), with <c>error=</c> when refused. With
    /// htmx: <see cref="CookLive"/> for it, the refusal in an alert at its top; moving onward also replaces the address.
    /// An action that finished the cook goes straight to the Cook tab: there is nothing left to press here.
    /// </summary>
    private static async Task<IResult> ActAsync(HttpContext http, string id, IFormCollection form,
        Func<MiseApiClient, CancellationToken, Task<Mise.Contracts.Cooking.V1.CookSession>> call,
        Func<Mise.Contracts.Cooking.V1.CookSession, (string Url, CookView View, int? Step)>? onward = null)
    {
        var services = http.RequestServices;
        var api = services.GetRequiredService<MiseApiClient>();
        var ct = http.RequestAborted;
        var back = CookSessionModel.ParseBack(id, form["back"].FirstOrDefault());
        var target = back;
        string? error = null;
        try
        {
            var session = await call(api, ct);
            if (session.State == Mise.Contracts.Cooking.V1.CookSessionState.Finished) return Go(http, $"/cook?finished={Uri.EscapeDataString(session.Id)}");
            if (onward is not null) target = onward(session);
        }
        catch (ApiValidationException e)
        {
            error = e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message;
        }
        catch (MiseApiClient.ApiNotFoundException)
        {
            error = "That isn't there any more: someone may have reset it. Have another look.";
        }

        return await AnswerAsync(http, id, back, target, error);
    }

    /// <summary>
    /// Answers a cook mode action that has been made (or refused with <paramref name="error"/>): without htmx, 303 to
    /// <paramref name="target"/>; with htmx, <see cref="CookLive"/> for it. Kitchen timer actions in cook mode answer
    /// the same way.
    /// </summary>
    internal static async Task<IResult> AnswerAsync(HttpContext http, string id, (string Url, CookView View, int? Step) back,
        (string Url, CookView View, int? Step) target, string? error)
    {
        if (error is not null && error.Length > 300) error = error[..300];
        if (!IsHtmx(http))
        {
            return SeeOther(http, error is null ? target.Url : $"{target.Url}{(target.Url.Contains('?') ? '&' : '?')}error={Uri.EscapeDataString(error)}");
        }

        var services = http.RequestServices;
        var model = await CookSessionModel.LoadAsync(services.GetRequiredService<MiseApiClient>(), id, target.View, target.Step,
            services.GetRequiredService<TimeProvider>().GetUtcNow(), Weeks.Zone(services.GetRequiredService<IConfiguration>()),
            PlanView.IsParent(http.User), http.RequestAborted);
        if (model is null) return Results.NotFound();
        if (target.Url != back.Url) http.Response.Headers["HX-Replace-Url"] = target.Url;
        return new RazorComponentResult<CookLive>(new { Model = model with { Error = error } });
    }

    private static IResult Go(HttpContext http, string url)
    {
        if (!IsHtmx(http)) return SeeOther(http, url);
        http.Response.Headers["HX-Redirect"] = url;
        return Results.NoContent();
    }

    internal static IResult SeeOther(HttpContext http, string url)
    {
        http.Response.Headers.Location = url;
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }

    internal static bool IsHtmx(HttpContext http) => http.Request.Headers.ContainsKey("HX-Request");
}
