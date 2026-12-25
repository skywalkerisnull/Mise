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
            Batchable = e.Batchable,
            Course = (Course)e.Course,
            CreateTime = Timestamp.FromDateTimeOffset(e.CreatedAt),
            UpdateTime = Timestamp.FromDateTimeOffset(e.UpdatedAt),
        };
        r.Tags.AddRange(e.Tags);
        if (includeDetail)
        {
            r.Ingredients.AddRange(e.Ingredients.OrderBy(i => i.Position).Select(i =>
            {
                var c = new Ingredient { Unit = i.Unit, Name = i.Name, Note = i.Note, OriginalText = i.OriginalText, PickGroup = i.PickGroup, PickedByDefault = i.PickGroup.Length > 0 && i.PickedByDefault, PickOne = i.PickGroup.Length > 0 && i.PickOne };
                if (i.Quantity is { } q) c.Quantity = (double)q;
                return c;
            }));
            foreach (var step in e.Steps.OrderBy(s => s.Position))
            {
                r.Method.Add(new RecipeStep { Text = step.Text, Timing = ToTiming(step), Appliance = (Appliance)step.Appliance, Celsius = step.Appliance == 0 ? 0 : step.Celsius });
                r.Steps.Add(step.Text);
            }
        }

        return r;
    }

    /// <summary>A stored step's timer, with the fields that don't belong to its kind zeroed.</summary>
    private static StepTiming ToTiming(RecipeStepEntity s)
    {
        var kind = (StepTimingKind)s.TimingKind;
        return kind switch
        {
            StepTimingKind.Fixed => new StepTiming { Kind = kind, Minutes = s.TimingMinutes },
            StepTimingKind.PerKg => new StepTiming { Kind = kind, MinutesPerKg = (double)s.MinutesPerKg, PlusMinutes = s.PlusMinutes },
            StepTimingKind.RoastGuide => new StepTiming { Kind = kind, RoastStage = (RoastStage)s.RoastStage },
            _ => new StepTiming { Kind = StepTimingKind.None },
        };
    }

    /// <summary>
    /// Copies a validated contract recipe's content onto an entity, replacing lines wholesale. A non-empty
    /// <c>method</c> is used as given. Otherwise each <c>steps</c> string becomes a step, and keeps the timer of the
    /// <paramref name="previous"/> step at the same position with the same text, so a steps-only client doesn't wipe timers.
    /// </summary>
    public static void Apply(this RecipeEntity e, Recipe r, IReadOnlyList<RecipeStepEntity>? previous = null)
    {
        e.Title = r.Title.Trim();
        e.Description = r.Description.Trim();
        e.Servings = r.Servings;
        e.PrepMinutes = r.PrepMinutes;
        e.CookMinutes = r.CookMinutes;
        e.SourceUrl = r.SourceUrl.Trim();
        e.RoastProfileId = Guid.TryParse(r.RoastProfileId, out var roast) ? roast : null;
        e.Batchable = r.Batchable;
        e.Course = (short)r.Course;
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
            PickGroup = i.PickGroup.Trim(),
            PickedByDefault = i.PickGroup.Trim().Length > 0 && i.PickedByDefault,
            PickOne = i.PickGroup.Trim().Length > 0 && i.PickOne,
        }).ToList();
        if (r.Method.Count > 0)
        {
            e.Steps = r.Method.Select(s => (Text: s.Text.Trim(), Step: s)).Where(s => s.Text.Length > 0)
                .Select((s, n) => WithHeat(WithTiming(new RecipeStepEntity { RecipeId = e.Id, Position = n, Text = s.Text }, s.Step.Timing), s.Step))
                .ToList();
        }
        else
        {
            var before = (previous ?? []).ToDictionary(s => s.Position);
            e.Steps = r.Steps.Select(s => s.Trim()).Where(s => s.Length > 0).Select((s, n) =>
            {
                var step = new RecipeStepEntity { RecipeId = e.Id, Position = n, Text = s };
                if (before.TryGetValue(n, out var old) && old.Text == s)
                {
                    step.TimingKind = old.TimingKind;
                    step.TimingMinutes = old.TimingMinutes;
                    step.MinutesPerKg = old.MinutesPerKg;
                    step.PlusMinutes = old.PlusMinutes;
                    step.RoastStage = old.RoastStage;
                    step.Appliance = old.Appliance;
                    step.Celsius = old.Celsius;
                }

                return step;
            }).ToList();
        }
    }

    /// <summary>Stores a validated step's appliance and temperature; no appliance keeps no temperature.</summary>
    private static RecipeStepEntity WithHeat(RecipeStepEntity step, RecipeStep source)
    {
        step.Appliance = (short)source.Appliance;
        step.Celsius = source.Appliance == Appliance.Unspecified ? 0 : source.Celsius;
        return step;
    }

    /// <summary>Stores a validated timer on a step, keeping only the fields its kind uses.</summary>
    private static RecipeStepEntity WithTiming(RecipeStepEntity step, StepTiming? timing)
    {
        var t = timing ?? new StepTiming();
        switch (t.Kind)
        {
            case StepTimingKind.Fixed:
                step.TimingKind = (short)StepTimingKind.Fixed;
                step.TimingMinutes = t.Minutes;
                break;
            case StepTimingKind.PerKg:
                step.TimingKind = (short)StepTimingKind.PerKg;
                step.MinutesPerKg = Math.Round((decimal)t.MinutesPerKg, 2);
                step.PlusMinutes = t.PlusMinutes;
                break;
            case StepTimingKind.RoastGuide:
                step.TimingKind = (short)StepTimingKind.RoastGuide;
                step.RoastStage = (short)(t.RoastStage == RoastStage.Unspecified ? RoastStage.Oven : t.RoastStage);
                break;
            default:
                step.TimingKind = (short)StepTimingKind.None;
                break;
        }

        return step;
    }
}
