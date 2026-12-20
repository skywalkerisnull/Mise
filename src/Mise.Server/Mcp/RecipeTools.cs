using System.ComponentModel;
using System.Text.Json.Serialization;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>One step of a recipe's method, as an assistant writes it.</summary>
public sealed record StepInput([property: Description("What to do.")] string Text, [property: Description("How long it takes, for a timer. 0 for none.")] int Minutes = 0,
    [property: Description("For meat timed by weight: minutes per kilo. Minutes is then added on top.")] double MinutesPerKg = 0,
    [property: Description("For a recipe with a roasting guide: the stage of the roast this step is, timed by the guide.")] Stage? Roast = null);

/// <summary>The stages a roasting guide times.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Stage>))]
public enum Stage { Bench = 1, Oven, Rest }

/// <summary>The household's recipes, and cooking from them.</summary>
[McpServerToolType]
internal sealed class RecipeTools(MiseApiClient api)
{
    [Rpc("ListRecipes")]
    [McpServerTool(Name = "search_recipes", Title = "Search recipes", ReadOnly = true, OpenWorld = false)]
    [Description("The household's recipes, up to 200, as summaries. Searches titles, ingredients and tags.")]
    public async Task<string> Search([Description("Leave out for all of them.")] string? query = null, CancellationToken ct = default) => McpJson.Of(await api.ListRecipesAsync(query, ct));

    [Rpc("GetRecipe")]
    [McpServerTool(Name = "get_recipe", Title = "A recipe", ReadOnly = true, OpenWorld = false)]
    [Description("One recipe in full: ingredients, method with step times, servings. Also any allergy or dislike it hits in the household.")]
    public async Task<string> Get(string recipeId, CancellationToken ct) =>
        McpJson.Of(("recipe", await FindAsync(recipeId, ct)), ("warnings", await api.ListFoodWarningsAsync([recipeId], null, ct)));

    [Rpc("MatchRecipes")]
    [McpServerTool(Name = "find_recipes_for_ingredients", Title = "What can we make?", ReadOnly = true, OpenWorld = false)]
    [Description("Recipes that use the given ingredients, best match first, with what's missing from each.")]
    public async Task<string> Match([Description("Ingredient names. Leave out to use what's in the pantry, fridge and garden.")] string[]? ingredients = null, CancellationToken ct = default)
    {
        if (ingredients is null || ingredients.Length == 0)
        {
            ingredients = [.. (await api.ListPantryItemsAsync(ct))
                .Where(i => i.Location != Contracts.Pantry.V1.PantryLocation.Garden || i.InSeason).Select(i => i.Name)];
        }

        return ingredients.Length == 0 ? "The pantry is empty: say which ingredients to use." : McpJson.Of(("matches", await api.MatchRecipesAsync(ingredients, ct)));
    }

    [Rpc("CreateRecipe", "ParseIngredients")]
    [McpServerTool(Name = "create_recipe", Title = "Add a recipe", Destructive = false, OpenWorld = false)]
    [Description("Saves a new recipe. To take one from a web page, call read_recipe_from_web first and save what it finds with this.")]
    public async Task<string> Create(
        string title,
        int servings,
        [Description("One line each, e.g. \"2 cups flour, sifted\".")] string[] ingredients,
        StepInput[] steps,
        string? description = null,
        int prepMinutes = 0,
        int cookMinutes = 0,
        string[]? tags = null,
        [Description("The web page it came from.")] string? sourceUrl = null,
        [Description("Whether it keeps well enough to cook once for several days.")] bool batchable = false,
        [Description("The part of a meal it usually is.")] ServedAs? servedAs = null,
        [Description("For a roast: its guide, from list_roast_guides.")] string? roastGuideId = null,
        CancellationToken ct = default)
    {
        var recipe = new Recipe
        {
            Title = title, Servings = servings, Description = description ?? "", PrepMinutes = prepMinutes, CookMinutes = cookMinutes, SourceUrl = sourceUrl ?? "", Batchable = batchable,
            Course = (Course)(servedAs ?? 0),
            RoastProfileId = roastGuideId ?? "",
        };
        recipe.Ingredients.AddRange(await api.ParseIngredientsAsync(ingredients, ct));
        recipe.Method.AddRange(steps.Select(s => ToStep(s, [])));
        recipe.Tags.AddRange(tags ?? []);
        return McpJson.Of(await api.CreateRecipeAsync(recipe, ct));
    }

    [Rpc("UpdateRecipe")]
    [McpServerTool(Name = "update_recipe", Title = "Change a recipe", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes a recipe. Only what's given changes; a given list replaces the whole of that list.")]
    public async Task<string> Update(
        string recipeId,
        string? title = null,
        int? servings = null,
        [Description("Every ingredient line, not just the changed ones.")] string[]? ingredients = null,
        [Description("Every step, not just the changed ones. A step whose words don't change keeps its roast or per-kilo timing.")] StepInput[]? steps = null,
        string? description = null,
        int? prepMinutes = null,
        int? cookMinutes = null,
        string[]? tags = null,
        bool? batchable = null,
        ServedAs? servedAs = null,
        [Description("From list_roast_guides; empty takes it off.")] string? roastGuideId = null,
        string? sourceUrl = null,
        CancellationToken ct = default)
    {
        var recipe = await FindAsync(recipeId, ct);
        if (title is not null) recipe.Title = title;
        if (servings is { } s) recipe.Servings = s;
        if (description is not null) recipe.Description = description;
        if (prepMinutes is { } prep) recipe.PrepMinutes = prep;
        if (cookMinutes is { } cook) recipe.CookMinutes = cook;
        if (batchable is { } b) recipe.Batchable = b;
        if (roastGuideId is not null) recipe.RoastProfileId = roastGuideId;
        if (sourceUrl is not null) recipe.SourceUrl = sourceUrl;
        if (servedAs is { } course) recipe.Course = (Course)course;
        if (ingredients is not null)
        {
            var parsed = await api.ParseIngredientsAsync(ingredients, ct);
            recipe.Ingredients.Clear();
            recipe.Ingredients.AddRange(parsed);
        }

        if (steps is not null)
        {
            var before = recipe.Method.ToList();
            recipe.Steps.Clear();
            recipe.Method.Clear();
            recipe.Method.AddRange(steps.Select(x => ToStep(x, before)));
        }

        if (tags is not null)
        {
            recipe.Tags.Clear();
            recipe.Tags.AddRange(tags);
        }

        return McpJson.Of(await api.UpdateRecipeAsync(recipe, ct));
    }

    [Rpc("DeleteRecipe")]
    [McpServerTool(Name = "delete_recipe", Title = "Delete a recipe", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Deletes a recipe for good. Check with the person first.")]
    public async Task<string> Delete(string recipeId, CancellationToken ct) => await api.DeleteRecipeAsync(recipeId, ct) ? "Deleted." : "It was already gone.";

    [Rpc("ImportRecipe")]
    [McpServerTool(Name = "read_recipe_from_web", Title = "Read a recipe from the web", ReadOnly = true, OpenWorld = true)]
    [Description("Reads the recipe on a public web page. Nothing is saved: show it, then use create_recipe.")]
    public async Task<string> Import([Description("The page's full address.")] string url, CancellationToken ct) => McpJson.Of(await api.ImportRecipeAsync(url, ct));

    [Rpc("GetCookPlan")]
    [McpServerTool(Name = "get_cook_plan", Title = "When to do what", ReadOnly = true, OpenWorld = false)]
    [Description("A recipe's ingredients scaled to the servings and each step's clock time, worked back from when to eat (or forward from now). Roasts need the weight.")]
    public async Task<string> CookPlan(
        string recipeId,
        [Description("0 for the recipe's own.")] int servings = 0,
        [Description("The meat's weight, for a roast or a per-kilo recipe.")] int weightGrams = 0,
        Done? doneness = null,
        [Description("When to eat, with its offset, e.g. 2026-12-20T18:30:00+10:00. Leave out to start now.")] DateTimeOffset? serveAt = null,
        CancellationToken ct = default) =>
        McpJson.Of(await api.GetCookPlanAsync(recipeId, servings, weightGrams, doneness.ToDoneness(), serveAt, null, ct));

    private async Task<Recipe> FindAsync(string id, CancellationToken ct) =>
        await api.GetRecipeAsync(id, ct) ?? throw new McpException("Not found: check the id with search_recipes.");

    private static RecipeStep ToStep(StepInput step, List<RecipeStep> before) =>
        step is { Minutes: <= 0, MinutesPerKg: <= 0, Roast: null } && before.FirstOrDefault(b => b.Text == step.Text.Trim() && b.Timing?.Kind is StepTimingKind.PerKg or StepTimingKind.RoastGuide) is { } kept
            ? kept
            : new RecipeStep
            {
                Text = step.Text,
                Timing = step.Roast is { } stage ? new StepTiming { Kind = StepTimingKind.RoastGuide, RoastStage = (RoastStage)stage }
                    : step.MinutesPerKg > 0 ? new StepTiming { Kind = StepTimingKind.PerKg, MinutesPerKg = step.MinutesPerKg, PlusMinutes = step.Minutes }
                    : step.Minutes > 0 ? new StepTiming { Kind = StepTimingKind.Fixed, Minutes = step.Minutes } : new StepTiming { Kind = StepTimingKind.None },
            };
}
