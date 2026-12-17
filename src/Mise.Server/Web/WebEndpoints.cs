using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Plans;
using Mise.Server.Web.Components.Partials;

namespace Mise.Server.Web;

/// <summary>Non-page endpoints of the web front end: htmx fragments and plain form posts.</summary>
internal static class WebEndpoints
{
    public static void MapWebEndpoints(this WebApplication app)
    {
        // htmx: live search results.
        app.MapGet("/recipes/_results", async (string? q, MiseApiClient api, CancellationToken ct) =>
            new RazorComponentResult<RecipeResults>(new { Recipes = (await api.ListRecipesAsync(q, ct)).Recipes, Query = q }));

        // htmx: ingredients rescaled to a different number of servings.
        app.MapGet("/recipes/{id}/_ingredients", async Task<IResult> (string id, int? servings, MiseApiClient api, CancellationToken ct) =>
        {
            var recipe = await api.GetRecipeAsync(id, ct);
            if (recipe is null) return Results.NotFound();
            var shown = servings is >= 1 and <= 100 ? servings.Value : recipe.Servings;
            var factor = recipe.Servings < 1 ? 1d : (double)shown / recipe.Servings;
            return new RazorComponentResult<IngredientList>(new { Ingredients = recipe.Ingredients, Factor = factor });
        });

        // htmx: preview of how the ingredient lines parse. Antiforgery-checked: it carries form data.
        app.MapPost("/recipes/_parse", async ([FromForm(Name = "Form.IngredientsText")] string? text, MiseApiClient api, CancellationToken ct) =>
            new RazorComponentResult<IngredientPreview>(new { Ingredients = await api.ParseIngredientsAsync(RecipeForm.Lines(text ?? "").Take(200), ct) }))
            .RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/recipes/{id}/delete", async (string id, [FromForm] string? confirm, MiseApiClient api, CancellationToken ct) =>
        {
            if (confirm != "yes") return Results.Redirect($"/recipes/{Uri.EscapeDataString(id)}/edit");
            await api.DeleteRecipeAsync(id, ct);
            return Results.Redirect("/recipes");
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPlanEndpoints();

        app.MapPost("/signout", async (HttpContext context, [FromForm] string? _) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties { RedirectUri = "/" });
        }).RequireAuthorization();
    }

    /// <summary>
    /// Plan and shopping actions. Each is a plain form post that redirects back to the page; when htmx sent it
    /// (HX-Request), the affected fragment is returned instead for an in-place swap.
    /// </summary>
    private static void MapPlanEndpoints(this WebApplication app)
    {
        app.MapPost("/plan/{week}/entries", async Task<IResult> (string week, [FromForm] AddEntryForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            var entry = new MealEntry
            {
                Date = form.Date ?? "",
                Slot = form.Slot is >= 1 and <= 3 ? (MealSlot)form.Slot : MealSlot.Unspecified,
                RecipeId = form.RecipeId ?? "",
                Servings = form.Servings ?? 0,
                Status = form.Mode == "vote" ? MealEntryStatus.Candidate : MealEntryStatus.Planned,
            };
            if (!string.IsNullOrEmpty(entry.RecipeId))
            {
                await api.CreateMealEntryAsync(entry, ct);
            }

            return await DayResultAsync(http, api, form.Date, ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/delete", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            await api.DeleteMealEntryAsync(id, ct);
            return await DayResultAsync(http, api, form.Date, ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/choose", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            await api.ChooseMealEntryAsync(id, ct);
            return await DayResultAsync(http, api, form.Date, ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/vote", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            await api.VoteForMealEntryAsync(id, ct);
            return await DayResultAsync(http, api, form.Date, ct);
        });

        app.MapPost("/shopping/{week}/check", async Task<IResult> (string week, [FromForm] CheckForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            if (!Weeks.TryParse(week, out var date)) return Results.NotFound();
            var weekStart = Weeks.ToText(Weeks.StartOf(date));
            await api.SetShoppingItemCheckedAsync(weekStart, form.Key ?? "", form.Checked, ct);
            if (!IsHtmx(http)) return Results.Redirect($"/shopping/{weekStart}");
            var list = await api.GetShoppingListAsync(weekStart, ct);
            return new RazorComponentResult<ShoppingListView>(new { WeekStart = weekStart, Items = list.Items });
        });
    }

    private static async Task<IResult> DayResultAsync(HttpContext http, MiseApiClient api, string? dateText, CancellationToken ct)
    {
        if (!Weeks.TryParse(dateText, out var date)) return Results.Redirect("/plan");
        var weekStart = Weeks.ToText(Weeks.StartOf(date));
        if (!IsHtmx(http)) return Results.Redirect($"/plan/{weekStart}#d-{Weeks.ToText(date)}");

        var isParent = PlanView.IsParent(http.User);
        var week = await api.GetWeekAsync(weekStart, ct);
        var day = PlanView.Days(week, await PlanView.RecipeOptionsAsync(api, isParent, ct), isParent).Single(d => d.Date == date);
        var today = Weeks.Today(http.RequestServices.GetRequiredService<TimeProvider>(), http.RequestServices.GetRequiredService<IConfiguration>());
        return new RazorComponentResult<DayCard>(new { Day = day, Today = (DateOnly?)today });
    }

    private static bool IsHtmx(HttpContext http) => http.Request.Headers.ContainsKey("HX-Request");

    internal sealed class AddEntryForm
    {
        public string? Date { get; set; }
        public int Slot { get; set; }
        public string? RecipeId { get; set; }
        public int? Servings { get; set; }
        public string? Mode { get; set; }
    }

    internal sealed class DayForm
    {
        public string? Date { get; set; }
    }

    internal sealed class CheckForm
    {
        public string? Key { get; set; }
        public bool Checked { get; set; }
    }
}
