using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Pantry.V1;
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

        // The theme switch: a plain form post that sets the mise-theme cookie and goes back where it came from.
        // Antiforgery-checked; the fallback member policy applies.
        app.MapPost("/theme", ([FromForm] ThemeForm form, HttpContext http, TimeProvider clock) =>
        {
            var choice = Theme.Parse(form.Theme);
            http.Response.Cookies.Append(Theme.CookieName, Theme.ToAttribute(choice), Theme.CookieOptions(http.Request.IsHttps, clock.GetUtcNow()));
            return Results.Redirect(Theme.SafeReturnUrl(form.ReturnUrl));
        });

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
                Servings = form.Servings ?? 0,
                ExtraToFreeze = form.ExtraToFreeze ?? 0,
                Status = form.Mode == "vote" ? MealEntryStatus.Candidate : MealEntryStatus.Planned,
            };
            var meal = form.Meal ?? "";
            if (meal.StartsWith("f:", StringComparison.Ordinal)) entry.FreezerBatchId = meal[2..];
            else if (meal.StartsWith("r:", StringComparison.Ordinal)) entry.RecipeId = meal[2..];
            if (entry.FreezerBatchId.Length > 0)
            {
                entry.ExtraToFreeze = 0; // a freezer meal is already cooked
            }

            return await DayActionAsync(http, api, form.Date, async () =>
            {
                if (entry.RecipeId.Length + entry.FreezerBatchId.Length > 0) await api.CreateMealEntryAsync(entry, ct);
            }, ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/delete", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            return await DayActionAsync(http, api, form.Date, () => api.DeleteMealEntryAsync(id, ct), ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/choose", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            return await DayActionAsync(http, api, form.Date, () => api.ChooseMealEntryAsync(id, ct), ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/cook", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            return await DayActionAsync(http, api, form.Date, () => api.CookMealEntryAsync(id, ct), ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/plan/entries/{id}/vote", async (string id, [FromForm] DayForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            return await DayActionAsync(http, api, form.Date, () => api.VoteForMealEntryAsync(id, ct), ct);
        });

        app.MapPost("/freezer", async ([FromForm] FreezerForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
            await FreezerActionAsync(http, api, () => api.CreateFreezerBatchAsync(new FreezerBatch
            {
                Name = form.Name ?? "",
                RecipeId = form.RecipeId ?? "",
                Portions = form.Portions ?? 0,
                FrozenOn = form.FrozenOn ?? "",
                Note = form.Note ?? "",
            }, ct), ct)).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/freezer/{id}/adjust", async (string id, [FromForm] AdjustForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            return await FreezerActionAsync(http, api, async () =>
            {
                var batch = (await api.ListFreezerBatchesAsync(true, ct)).FirstOrDefault(b => b.Id == id);
                if (batch is null) return;
                batch.Portions = Math.Clamp(batch.Portions + Math.Clamp(form.Delta, -100, 100), 0, 100);
                await api.UpdateFreezerBatchAsync(batch, ct);
            }, ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/freezer/{id}/delete", async (string id, HttpContext http, MiseApiClient api, CancellationToken ct) =>
        {
            return await FreezerActionAsync(http, api, () => api.DeleteFreezerBatchAsync(id, ct), ct);
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/pantry", async ([FromForm] PantryForm form, HttpContext http, MiseApiClient api, CancellationToken ct) =>
            await PantryActionAsync(http, api, () => api.CreatePantryItemAsync(new PantryItem
            {
                Name = form.Name ?? "",
                Location = form.Location is >= 1 and <= 3 ? (PantryLocation)form.Location : PantryLocation.Pantry,
                Note = form.Note ?? "",
                InSeason = form.InSeason,
            }, ct), ct));

        app.MapPost("/pantry/{id}/season", async (string id, HttpContext http, MiseApiClient api, CancellationToken ct) =>
            await PantryActionAsync(http, api, async () =>
            {
                var item = (await api.ListPantryItemsAsync(ct)).FirstOrDefault(i => i.Id == id);
                if (item is null) return;
                item.InSeason = !item.InSeason;
                await api.UpdatePantryItemAsync(item, ct);
            }, ct));

        app.MapPost("/pantry/{id}/delete", async (string id, HttpContext http, MiseApiClient api, CancellationToken ct) =>
            await PantryActionAsync(http, api, () => api.DeletePantryItemAsync(id, ct), ct));

        app.MapPost("/roasts/save", async ([FromForm] RoastForm form, MiseApiClient api, CancellationToken ct) =>
        {
            var profile = form.ToProfile();
            string? id = form.Id;
            var error = await TryAsync(async () =>
            {
                id = string.IsNullOrEmpty(form.Id)
                    ? (await api.CreateRoastProfileAsync(profile, ct)).Id
                    : (await api.UpdateRoastProfileAsync(profile, ct)).Id;
            });
            if (error is null) return Results.Redirect("/roasts");
            return Results.Redirect((string.IsNullOrEmpty(form.Id) ? "/roasts/new" : $"/roasts/{Uri.EscapeDataString(form.Id)}/edit") + ErrorQuery(error));
        }).RequireAuthorization(MisePolicies.Parent);

        app.MapPost("/roasts/{id}/delete", async (string id, MiseApiClient api, CancellationToken ct) =>
        {
            await api.DeleteRoastProfileAsync(id, ct);
            return Results.Redirect("/roasts");
        }).RequireAuthorization(MisePolicies.Parent);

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

    /// <summary>
    /// Runs a plan change. If the API refuses it (not enough left in the freezer, already chosen, gone), the
    /// reason is shown on the day card, or on the page via ?error= for a plain form post.
    /// </summary>
    private static async Task<IResult> DayActionAsync(HttpContext http, MiseApiClient api, string? dateText, Func<Task> action, CancellationToken ct)
    {
        var error = await TryAsync(action);
        if (!Weeks.TryParse(dateText, out var date)) return Results.Redirect("/plan");
        var weekStart = Weeks.ToText(Weeks.StartOf(date));
        if (!IsHtmx(http)) return Results.Redirect($"/plan/{weekStart}{ErrorQuery(error)}#d-{Weeks.ToText(date)}");

        var isParent = PlanView.IsParent(http.User);
        var week = await api.GetWeekAsync(weekStart, ct);
        var day = PlanView.Days(week, await PlanView.ChoicesAsync(api, isParent, ct), isParent).Single(d => d.Date == date);
        var today = Weeks.Today(http.RequestServices.GetRequiredService<TimeProvider>(), http.RequestServices.GetRequiredService<IConfiguration>());
        return new RazorComponentResult<DayCard>(new { Day = day, Today = (DateOnly?)today, Error = error });
    }

    private static async Task<IResult> FreezerActionAsync(HttpContext http, MiseApiClient api, Func<Task> action, CancellationToken ct)
    {
        var error = await TryAsync(action);
        if (!IsHtmx(http)) return Results.Redirect("/freezer" + ErrorQuery(error));
        var batches = await api.ListFreezerBatchesAsync(false, ct);
        return new RazorComponentResult<FreezerList>(new { Batches = batches, IsParent = PlanView.IsParent(http.User), Error = error });
    }

    private static async Task<IResult> PantryActionAsync(HttpContext http, MiseApiClient api, Func<Task> action, CancellationToken ct)
    {
        var error = await TryAsync(action);
        if (!IsHtmx(http)) return Results.Redirect("/pantry" + ErrorQuery(error));
        return new RazorComponentResult<PantryList>(new { Items = await api.ListPantryItemsAsync(ct), Error = error });
    }

    private static async Task<string?> TryAsync(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (ApiValidationException e)
        {
            return e.Fields.Count > 0 ? string.Join(" ", e.Fields.Values) : e.Message;
        }
        catch (MiseApiClient.ApiNotFoundException)
        {
            return "That's no longer there: someone else may have changed it.";
        }
    }

    private static string ErrorQuery(string? error) => error is null ? "" : "?error=" + Uri.EscapeDataString(error.Length > 300 ? error[..300] : error);

    private static bool IsHtmx(HttpContext http) => http.Request.Headers.ContainsKey("HX-Request");

    internal sealed class AddEntryForm
    {
        public string? Date { get; set; }
        public int Slot { get; set; }
        public string? Meal { get; set; }
        public int? Servings { get; set; }
        public int? ExtraToFreeze { get; set; }
        public string? Mode { get; set; }
    }

    internal sealed class FreezerForm
    {
        public string? Name { get; set; }
        public string? RecipeId { get; set; }
        public int? Portions { get; set; }
        public string? FrozenOn { get; set; }
        public string? Note { get; set; }
    }

    internal sealed class PantryForm
    {
        public string? Name { get; set; }
        public int Location { get; set; }
        public string? Note { get; set; }
        public bool InSeason { get; set; }
    }

    internal sealed class AdjustForm
    {
        public int Delta { get; set; }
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

    internal sealed class ThemeForm
    {
        public string? Theme { get; set; }
        public string? ReturnUrl { get; set; }
    }
}
