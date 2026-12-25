using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Recipes;

namespace Mise.Server.Web;

/// <summary>
/// The edit form's shape: ingredients and tags as text (one per line, tags by comma), and the method as rows, each
/// with its own timer rule. The add, move and delete buttons post <see cref="Command"/> with the rest of the form;
/// <see cref="ApplyCommand"/> carries it out, so a row's timer travels with the row.
/// </summary>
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
    public List<StepRow> Steps { get; set; } = [];
    public string TagsText { get; set; } = "";
    public string RoastProfileId { get; set; } = "";
    /// <summary>Good for batch cooking: cook once, eat over several days.</summary>
    public bool Batchable { get; set; }
    /// <summary>The part of a meal it usually is (<c>Course</c>'s number); 0 when nobody has said.</summary>
    public int Course { get; set; }

    /// <summary>A step command from the button pressed: "add", "up:{i}", "down:{i}" or "delete:{i}" (0-based), or <see cref="ChoiceCommand"/> and an ingredient line. Null on Save.</summary>
    public string? Command { get; set; }

    /// <summary>"Make this a choice": followed by the ingredient line to write as a "Pick one from" group.</summary>
    public const string ChoiceCommand = "choice:";

    /// <summary>An empty form for a new recipe: one blank step row.</summary>
    public static RecipeForm New() => new() { Steps = [new StepRow()] };

    public static RecipeForm From(Recipe r)
    {
        var form = new RecipeForm
        {
            Title = r.Title,
            Description = r.Description,
            Servings = r.Servings is >= 1 and <= 100 ? r.Servings : 4,
            PrepMinutes = r.PrepMinutes,
            CookMinutes = r.CookMinutes,
            SourceUrl = r.SourceUrl,
            IngredientsText = IngredientParser.ToText(r.Ingredients),
            TagsText = string.Join(", ", r.Tags),
            RoastProfileId = r.RoastProfileId,
            Batchable = r.Batchable,
            Course = (int)r.Course,
        };
        // An imported draft (or an old client's recipe) has only the steps strings: they become untimed rows.
        form.Steps.AddRange(r.Method.Count > 0
            ? r.Method.Select(StepRow.From)
            : r.Steps.Select(text => new StepRow { Text = text }));
        form.Steps.Add(new StepRow());
        return form;
    }

    /// <summary>
    /// The ingredients box's lines, trimmed. Blank lines are kept (one for a run of them, none at either end) because a blank
    /// line ends a "Pick from" group.
    /// </summary>
    public static IEnumerable<string> Lines(string text)
    {
        var blank = false;
        var any = false;
        foreach (var line in text.Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.Length == 0)
            {
                blank = any;
                continue;
            }

            if (blank) yield return "";
            blank = false;
            any = true;
            yield return line;
        }
    }

    /// <summary>
    /// Carries out <see cref="Command"/> and clears it. True when the post was a step command or a choice (re-render, don't save),
    /// false for a save. An index out of range changes nothing. Deleting the only row leaves one blank row.
    /// </summary>
    public bool ApplyCommand()
    {
        var command = Command;
        Command = null;
        if (string.IsNullOrEmpty(command)) return false;
        if (command == "add")
        {
            Steps.Add(new StepRow());
            return true;
        }

        if (command.StartsWith(ChoiceCommand, StringComparison.Ordinal))
        {
            IngredientsText = IngredientChoices.Apply(IngredientsText, command[ChoiceCommand.Length..]);
            return true;
        }

        var colon = command.IndexOf(':');
        if (colon < 0) return false;
        var verb = command[..colon];
        if (verb is not ("up" or "down" or "delete")) return false;
        if (!int.TryParse(command[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var i) || i >= Steps.Count) return true;

        switch (verb)
        {
            case "up" when i > 0:
                (Steps[i - 1], Steps[i]) = (Steps[i], Steps[i - 1]);
                break;
            case "down" when i < Steps.Count - 1:
                (Steps[i], Steps[i + 1]) = (Steps[i + 1], Steps[i]);
                break;
            case "delete":
                Steps.RemoveAt(i);
                if (Steps.Count == 0) Steps.Add(new StepRow());
                break;
        }
        return true;
    }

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
            Batchable = Batchable,
            Course = (Course)Course,
        };
        r.Ingredients.AddRange(parsedIngredients);
        // Only method is sent: the API fills the steps mirror from it.
        r.Method.AddRange(Steps.Where(s => !string.IsNullOrWhiteSpace(s.Text)).Select(s => s.ToStep()));
        r.Tags.AddRange(TagsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return r;
    }
}

/// <summary>One method step in the editor: its text and timer rule. Fields for other rules are kept while editing and dropped on save.</summary>
public sealed class StepRow
{
    public string Text { get; set; } = "";
    public StepTimingKind Rule { get; set; } = StepTimingKind.None;
    /// <summary>Fixed: the timer's minutes. Blank is sent as 0, which the API refuses with the step's number.</summary>
    public int? Minutes { get; set; }
    /// <summary>Per kg: minutes for each kilogram of the weight entered at Start cooking.</summary>
    public double? MinutesPerKg { get; set; }
    /// <summary>Per kg: extra minutes on top.</summary>
    public int? PlusMinutes { get; set; }
    /// <summary>Roast guide: which stage of the guide times this step.</summary>
    public RoastStage Stage { get; set; } = RoastStage.Oven;
    /// <summary>What the step cooks in, for the cook plan's temperature changes. Unspecified is none.</summary>
    public Appliance Appliance { get; set; } = Appliance.Unspecified;
    /// <summary>The appliance's °C for the step. Blank is 0: whatever it is already at. Dropped on save with no appliance.</summary>
    public int? Celsius { get; set; }

    public static StepRow From(RecipeStep step)
    {
        var t = step.Timing ?? new StepTiming();
        var row = new StepRow
        {
            Text = step.Text,
            Appliance = step.Appliance,
            Celsius = step.Appliance != Appliance.Unspecified && step.Celsius > 0 ? step.Celsius : null,
        };
        switch (t.Kind)
        {
            case StepTimingKind.Fixed:
                row.Rule = StepTimingKind.Fixed;
                row.Minutes = t.Minutes;
                break;
            case StepTimingKind.PerKg:
                row.Rule = StepTimingKind.PerKg;
                row.MinutesPerKg = t.MinutesPerKg;
                row.PlusMinutes = t.PlusMinutes;
                break;
            case StepTimingKind.RoastGuide:
                row.Rule = StepTimingKind.RoastGuide;
                row.Stage = t.RoastStage == RoastStage.Unspecified ? RoastStage.Oven : t.RoastStage;
                break;
        }
        return row;
    }

    /// <summary>The step as the API takes it: trimmed text, only the chosen rule's fields, and a temperature only with an appliance.</summary>
    public RecipeStep ToStep() => new()
    {
        Text = Text.Trim(),
        Timing = ToTiming(),
        Appliance = Appliance,
        Celsius = Appliance == Appliance.Unspecified ? 0 : Celsius ?? 0,
    };

    public StepTiming ToTiming() => Rule switch
    {
        StepTimingKind.Fixed => new StepTiming { Kind = StepTimingKind.Fixed, Minutes = Minutes ?? 0 },
        StepTimingKind.PerKg => new StepTiming { Kind = StepTimingKind.PerKg, MinutesPerKg = MinutesPerKg ?? 0, PlusMinutes = PlusMinutes ?? 0 },
        StepTimingKind.RoastGuide => new StepTiming { Kind = StepTimingKind.RoastGuide, RoastStage = Stage == RoastStage.Unspecified ? RoastStage.Oven : Stage },
        _ => new StepTiming { Kind = StepTimingKind.None },
    };
}
