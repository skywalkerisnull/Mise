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
        else if (r.Ingredients.Any(i => i.PickGroup.Trim().Length > IngredientPicking.MaxGroupLength))
            errors["ingredients"] = $"Keep each “Pick from” group's name to {IngredientPicking.MaxGroupLength} characters.";
        if (!Enum.IsDefined(r.Course)) errors["course"] = "Choose entrée, main, sauce, side or dessert.";
        if (MethodError(r) is { } method) errors["method"] = method;
        if (r.Tags.Count > 30 || r.Tags.Any(t => t.Length > 50)) errors["tags"] = "Use at most 30 tags of up to 50 characters.";
        return errors;
    }

    /// <summary>
    /// The first problem with the method, from whichever field carries it: method when it has steps, steps otherwise.
    /// Steps are numbered from 1 after blank steps are dropped, as they are stored.
    /// </summary>
    private static string? MethodError(Recipe r)
    {
        var texts = r.Method.Count > 0 ? r.Method.Select(s => s.Text).ToList() : r.Steps.ToList();
        if (texts.Count > 200 || texts.Any(t => t.Length > 4000)) return "Keep the method under 200 steps of 4000 characters.";

        var n = 0;
        foreach (var step in r.Method.Where(s => !string.IsNullOrWhiteSpace(s.Text)))
        {
            n++;
            if (!Enum.IsDefined(step.Appliance)) return $"Step {n}: choose none, oven or air fryer for what it cooks in.";
            if (step.Celsius != 0 && step.Appliance == Appliance.Unspecified) return $"Step {n}: choose what it cooks in for the temperature.";
            if (step.Celsius is not 0 and (< 30 or > 300)) return $"Step {n}: give a temperature of 30 to 300 °C, or leave it blank.";
            var t = step.Timing ?? new StepTiming();
            switch (t.Kind)
            {
                case StepTimingKind.Fixed when t.Minutes is < 1 or > 1440:
                    return $"Step {n}: give the timer 1 to 1440 minutes.";
                case StepTimingKind.PerKg when !(Math.Round(t.MinutesPerKg, 2) is > 0 and <= 600):
                    return $"Step {n}: give the minutes per kg, up to 600.";
                case StepTimingKind.PerKg when t.PlusMinutes is < 0 or > 1440:
                    return $"Step {n}: keep the extra minutes to 1440 or less.";
                case StepTimingKind.RoastGuide when r.RoastProfileId.Length == 0:
                    return $"Step {n} uses the roast guide: choose a roast guide for the recipe, or change the step's timer.";
                case StepTimingKind.RoastGuide when t.RoastStage is not (RoastStage.Unspecified or RoastStage.Bench or RoastStage.Oven or RoastStage.Rest):
                    return $"Step {n}: choose bench, oven or rest for the roast guide timer.";
                case not (StepTimingKind.Unspecified or StepTimingKind.None or StepTimingKind.Fixed or StepTimingKind.PerKg or StepTimingKind.RoastGuide):
                    return $"Step {n}: choose none, fixed, per kg or roast guide for the timer.";
            }
        }

        return null;
    }
}
