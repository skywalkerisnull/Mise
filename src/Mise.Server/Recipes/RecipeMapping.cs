using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Data;

namespace Mise.Server.Recipes;

internal static class RecipeMapping
{
    public static Recipe ToContract(this RecipeEntity e, bool includeDetail = true)
    {
        var r = new Recipe
        {
            Id = e.Id.ToString(),
            Title = e.Title,
            Description = e.Description,
            Servings = e.Servings,
            PrepMinutes = e.PrepMinutes,
            CookMinutes = e.CookMinutes,
            SourceUrl = e.SourceUrl,
            RoastProfileId = e.RoastProfileId?.ToString() ?? "",
            CreateTime = Timestamp.FromDateTimeOffset(e.CreatedAt),
            UpdateTime = Timestamp.FromDateTimeOffset(e.UpdatedAt),
        };
        r.Tags.AddRange(e.Tags);
        if (includeDetail)
        {
            r.Ingredients.AddRange(e.Ingredients.OrderBy(i => i.Position).Select(i =>
            {
                var c = new Ingredient { Unit = i.Unit, Name = i.Name, Note = i.Note, OriginalText = i.OriginalText };
                if (i.Quantity is { } q) c.Quantity = (double)q;
                return c;
            }));
            r.Steps.AddRange(e.Steps.OrderBy(s => s.Position).Select(s => s.Text));
        }

        return r;
    }

    /// <summary>Copies a validated contract recipe's content onto an entity, replacing lines wholesale.</summary>
    public static void Apply(this RecipeEntity e, Recipe r)
    {
        e.Title = r.Title.Trim();
        e.Description = r.Description.Trim();
        e.Servings = r.Servings;
        e.PrepMinutes = r.PrepMinutes;
        e.CookMinutes = r.CookMinutes;
        e.SourceUrl = r.SourceUrl.Trim();
        e.RoastProfileId = Guid.TryParse(r.RoastProfileId, out var roast) ? roast : null;
        e.Tags = r.Tags.Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct().ToArray();
        e.Ingredients = r.Ingredients.Select((i, n) => new RecipeIngredientEntity
        {
            RecipeId = e.Id,
            Position = n,
            Quantity = i.HasQuantity ? Math.Round((decimal)i.Quantity, 4) : null,
            Unit = i.Unit.Trim(),
            Name = i.Name.Trim(),
            Note = i.Note.Trim(),
            OriginalText = i.OriginalText.Trim(),
        }).ToList();
        e.Steps = r.Steps.Select(s => s.Trim()).Where(s => s.Length > 0).Select((s, n) => new RecipeStepEntity
        {
            RecipeId = e.Id,
            Position = n,
            Text = s,
        }).ToList();
    }
}
