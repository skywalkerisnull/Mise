using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.HttpResults;
using Mise.Server.Auth;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Cooking;

namespace Mise.Server.Web;

/// <summary>
/// The cook session form posts. Each is a plain form post answered with 303 See Other; when htmx sent it
/// (HX-Request) the answer is 204 with HX-Redirect, so htmx follows it as a full page load. Any member may cook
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
    }

    private static IResult Go(HttpContext http, string url)
    {
        if (!IsHtmx(http)) return SeeOther(http, url);
        http.Response.Headers["HX-Redirect"] = url;
        return Results.NoContent();
    }

    private static IResult SeeOther(HttpContext http, string url)
    {
        http.Response.Headers.Location = url;
        return Results.StatusCode(StatusCodes.Status303SeeOther);
    }

    private static bool IsHtmx(HttpContext http) => http.Request.Headers.ContainsKey("HX-Request");
}
