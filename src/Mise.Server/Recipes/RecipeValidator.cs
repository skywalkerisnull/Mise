using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Recipes;

/// <summary>Server-side rules for a recipe's content. Returns field → message, empty when valid.</summary>
public static class RecipeValidator
{
    public static Dictionary<string, string> Validate(Recipe r)
    {
        var errors = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(r.Title)) errors["title"] = "A recipe needs a title.";
        else if (r.Title.Trim().Length > 200) errors["title"] = "Keep the title under 200 characters.";
        if (r.Description.Length > 4000) errors["description"] = "Keep the description under 4000 characters.";
        if (r.Servings is < 1 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (r.PrepMinutes is < 0 or > 10_000) errors["prep_minutes"] = "Prep time must be between 0 and 10000 minutes.";
        if (r.CookMinutes is < 0 or > 10_000) errors["cook_minutes"] = "Cook time must be between 0 and 10000 minutes.";
        if (r.SourceUrl.Length > 0 && (!Uri.TryCreate(r.SourceUrl.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https") || r.SourceUrl.Length > 2000))
            errors["source_url"] = "The source must be an http or https address.";
        if (r.Ingredients.Count > 200) errors["ingredients"] = "That's more than 200 ingredients.";
        else if (r.Ingredients.Any(i => string.IsNullOrWhiteSpace(i.Name) || i.Name.Length > 200 || i.Note.Length > 500 || i.OriginalText.Length > 500 || i.Unit.Length > 32))
            errors["ingredients"] = "Every ingredient needs a name; keep each line under 200 characters.";
        else if (r.Ingredients.Any(i => i.HasQuantity && (double.IsNaN(i.Quantity) || i.Quantity <= 0 || i.Quantity > 100_000)))
            errors["ingredients"] = "Ingredient quantities must be positive.";
        if (r.Steps.Count > 200 || r.Steps.Any(s => s.Length > 4000)) errors["steps"] = "Keep the method under 200 steps of 4000 characters.";
        if (r.Tags.Count > 30 || r.Tags.Any(t => t.Length > 50)) errors["tags"] = "Use at most 30 tags of up to 50 characters.";
        return errors;
    }
}
