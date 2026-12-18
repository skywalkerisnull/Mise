using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Recipes;

namespace Mise.UnitTests.Ui;

/// <summary>The recipe editor's step rows (m-recipe-edit, d-recipe-edit): text, timer picker and move buttons.</summary>
public class RecipeComponentTests
{
    private static RecipeForm TwoRows() => new()
    {
        Title = "Bolognese",
        Steps =
        [
            new StepRow { Text = "Dice the onion." },
            new StepRow { Text = "Soften the vegetables.", Rule = StepTimingKind.Fixed, Minutes = 8 },
        ],
    };

    private static Task<AngleSharp.Dom.IElement> RenderEditor(RecipeForm form, string? error = null) =>
        UiRenderer.RenderAsync<StepsEditor>(new Dictionary<string, object?> { ["Form"] = form, ["Error"] = error });

    [Fact]
    public async Task Each_row_has_text_rule_and_move_buttons()
    {
        var root = await RenderEditor(TwoRows());

        var section = root.QuerySelector("section#steps-editor.steps-editor")!;
        var rows = section.QuerySelectorAll("ol > li.steps-editor__row");
        Assert.Equal(2, rows.Length);
        Assert.Equal("1", rows[0].QuerySelector(".method__num")!.TextContent);

        var text = section.QuerySelector("input#step-1")!;
        Assert.Equal("Form.Steps[0].Text", text.GetAttribute("name"));
        Assert.Equal("Dice the onion.", text.GetAttribute("value"));
        Assert.Equal("Step 1", section.QuerySelector("label[for=step-1]")!.TextContent.Trim());

        var summary = rows[0].QuerySelector("details.rule-picker > summary")!;
        Assert.Equal("Step 1 timer: none", summary.GetAttribute("aria-label"));
        Assert.Equal("Add timer", summary.QuerySelector(".rule")!.TextContent.Trim());

        var body = rows[0].QuerySelector("details.rule-picker")!;
        Assert.Equal("Step 1 timer", body.QuerySelector("h3")!.TextContent.Trim());
        Assert.Equal("Timer rule", body.QuerySelector(".segmented.segmented--radios")!.GetAttribute("aria-label"));
        Assert.Equal(["None", "Fixed", "PerKg", "RoastGuide"],
            body.QuerySelectorAll("input[type=radio][name='Form.Steps[0].Rule']").Select(r => r.GetAttribute("value")));
        Assert.NotNull(body.QuerySelector("input[type=radio][value=None][checked]"));
        Assert.Equal("Set timer", body.QuerySelector("button[type=button][data-close-details]")!.TextContent.Trim());

        var up = section.QuerySelector("button[name='Form.Command'][value='up:1']")!;
        Assert.Equal("Move step 2 up", up.GetAttribute("aria-label"));
        Assert.Equal("closest form", up.GetAttribute("hx-include"));
        Assert.Equal("#steps-editor", up.GetAttribute("hx-target"));
        Assert.Equal("Move step 1 down", section.QuerySelector("button[value='down:0']")!.GetAttribute("aria-label"));
        Assert.Equal("Delete step 2", section.QuerySelector("button[value='delete:1']")!.GetAttribute("aria-label"));
        Assert.Null(section.QuerySelector("button[value='up:0']"));
        Assert.Null(section.QuerySelector("button[value='down:1']"));

        var add = section.QuerySelector("button[name='Form.Command'][value=add]")!;
        Assert.Equal("Add a step", add.TextContent.Trim());
        Assert.StartsWith("Timer rules: None; Fixed", section.QuerySelector("p.t-small.muted")!.TextContent);
    }

    [Fact]
    public async Task The_rule_radios_mark_the_current_rule()
    {
        var root = await RenderEditor(TwoRows());

        var row = root.QuerySelectorAll("li.steps-editor__row")[1];
        Assert.NotNull(row.QuerySelector("input[type=radio][value=Fixed][checked]"));
        Assert.Null(row.QuerySelector("input[type=radio][value=None][checked]"));
        Assert.Equal("8 min", row.QuerySelector("summary .rule")!.TextContent.Trim());
        Assert.Equal("Step 2 timer: 8 min", row.QuerySelector("summary")!.GetAttribute("aria-label"));
        Assert.Equal("8", row.QuerySelector("input[name='Form.Steps[1].Minutes']")!.GetAttribute("value"));
        Assert.Equal("An 8 min timer starts when the cook reaches this step.", row.QuerySelector(".rule-picker__fixed .field__hint")!.TextContent.Trim());
    }

    [Fact]
    public async Task A_method_error_shows_at_the_top()
    {
        var root = await RenderEditor(TwoRows(), "Step 2: give the timer 1 to 1440 minutes.");

        var alert = root.QuerySelector("#steps-editor > .alert.alert--error")!;
        Assert.Equal("Step 2: give the timer 1 to 1440 minutes.", alert.TextContent.Trim());
    }
}
