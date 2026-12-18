using System.ComponentModel.DataAnnotations;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Recipes;

namespace Mise.Server.Web;

/// <summary>The edit form's shape: ingredients, steps and tags as text, one per line (tags by comma).</summary>
public sealed class RecipeForm
{
    [Required(ErrorMessage = "A recipe needs a title."), StringLength(200)]
    public string Title { get; set; } = "";
    [StringLength(4000)]
    public string Description { get; set; } = "";
    [Range(1, 100, ErrorMessage = "Servings must be between 1 and 100.")]
    public int Servings { get; set; } = 4;
    [Range(0, 10_000)]
    public int PrepMinutes { get; set; }
    [Range(0, 10_000)]
    public int CookMinutes { get; set; }
    [StringLength(2000)]
    public string SourceUrl { get; set; } = "";
    public string IngredientsText { get; set; } = "";
    public string StepsText { get; set; } = "";
    public string TagsText { get; set; } = "";
    public string RoastProfileId { get; set; } = "";

    public static RecipeForm From(Recipe r) => new()
    {
        Title = r.Title,
        Description = r.Description,
        Servings = r.Servings is >= 1 and <= 100 ? r.Servings : 4,
        PrepMinutes = r.PrepMinutes,
        CookMinutes = r.CookMinutes,
        SourceUrl = r.SourceUrl,
        IngredientsText = string.Join('\n', r.Ingredients.Select(ToLine)),
        StepsText = string.Join("\n", r.Steps),
        TagsText = string.Join(", ", r.Tags),
        RoastProfileId = r.RoastProfileId,
    };

    public static IEnumerable<string> Lines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public Recipe ToRecipe(string id, IEnumerable<Ingredient> parsedIngredients)
    {
        var r = new Recipe
        {
            Id = id,
            Title = Title.Trim(),
            Description = Description.Trim(),
            Servings = Servings,
            PrepMinutes = PrepMinutes,
            CookMinutes = CookMinutes,
            SourceUrl = SourceUrl.Trim(),
            RoastProfileId = RoastProfileId.Trim(),
        };
        r.Ingredients.AddRange(parsedIngredients);
        r.Steps.AddRange(Lines(StepsText));
        r.Tags.AddRange(TagsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return r;
    }

    private static string ToLine(Ingredient i)
    {
        if (!string.IsNullOrWhiteSpace(i.OriginalText)) return i.OriginalText;
        var parts = new List<string>();
        if (i.HasQuantity) parts.Add(QuantityFormatter.Format(i.Quantity));
        if (i.Unit.Length > 0) parts.Add(i.Unit);
        parts.Add(i.Name);
        var line = string.Join(' ', parts);
        return i.Note.Length > 0 ? $"{line}, {i.Note}" : line;
    }
}
