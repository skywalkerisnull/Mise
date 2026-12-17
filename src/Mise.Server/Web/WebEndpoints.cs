using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Mise.Server.Auth;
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

        app.MapPost("/signout", async (HttpContext context, [FromForm] string? _) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            await context.SignOutAsync(OpenIdConnectDefaults.AuthenticationScheme, new AuthenticationProperties { RedirectUri = "/" });
        }).RequireAuthorization();
    }
}
