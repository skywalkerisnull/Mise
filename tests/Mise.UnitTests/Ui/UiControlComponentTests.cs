using Microsoft.AspNetCore.Components;
using Mise.Server.Web.Components.Ui;
using static Mise.UnitTests.Ui.UiRenderer;

namespace Mise.UnitTests.Ui;

public class UiControlComponentTests
{
    private static Dictionary<string, object?> P(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    private static string[] Classes(AngleSharp.Dom.IElement element) => element.ClassList.ToArray();

    private static RenderFragment Markup(string html) => b => b.AddMarkupContent(0, html);

    [Fact]
    public async Task ListRow_link_with_chevron()
    {
        var root = await RenderAsync<ListRow>(P(("Href", "/pantry"), ("Title", "Pantry"), ("Sub", "What we have"),
            ("Chevron", true)));
        var a = root.QuerySelector("a.row");
        Assert.NotNull(a);
        Assert.Equal("/pantry", a.GetAttribute("href"));
        Assert.Equal("Pantry", a.QuerySelector(".row__body > .row__title")!.TextContent);
        Assert.Equal("What we have", a.QuerySelector(".row__body > .row__sub")!.TextContent);
        Assert.NotNull(a.QuerySelector(".row__chev svg"));
    }

    [Fact]
    public async Task ListRow_states()
    {
        var root = await RenderAsync<ListRow>(P(("Title", "Milk"), ("Selected", true), ("Done", true), ("Dense", true)));
        var row = root.QuerySelector("div.row")!;
        Assert.Equal(["row", "row--selected", "row--done", "row--dense"], Classes(row));
        Assert.Null(row.QuerySelector(".row__chev"));

        var li = await RenderAsync<ListRow>(P(("Tag", "li"), ("Title", "Milk"), ("Lead", Text("L")), ("Trail", Text("T"))));
        var item = li.QuerySelector("li.row")!;
        Assert.Equal("L", item.FirstChild!.TextContent);
        Assert.Equal("T", item.LastChild!.TextContent);

        var custom = await RenderAsync<ListRow>(P(("ChildContent", Markup("<b>custom</b>"))));
        Assert.NotNull(custom.QuerySelector(".row__body > b"));
        Assert.Null(custom.QuerySelector(".row__title"));

        await Assert.ThrowsAnyAsync<Exception>(() => RenderAsync<ListRow>(P(("Tag", "script"))));
    }

    [Fact]
    public async Task SearchSelect_is_a_drop_down_of_radios_that_works_without_javascript()
    {
        SelectOption[] options = [new("", "Not from a recipe"), new("k", "Chicken korma")];
        var root = await RenderAsync<SearchSelect>(P(("Id", "r"), ("Name", "recipeId"), ("Label", "Recipe"), ("Options", options), ("Hint", "Optional")));

        Assert.Equal("Not from a recipe", root.QuerySelector("details#r > summary")!.TextContent.Trim());
        Assert.Equal(["", "k"], root.QuerySelectorAll("input[type=radio][name=recipeId]").Select(i => i.GetAttribute("value")));
        Assert.Equal("", root.QuerySelector("input[type=radio][checked]")!.GetAttribute("value"));
        // The search box only filters with JavaScript: hidden until then, and never posted.
        Assert.True(root.QuerySelector("[data-search-select-search]")!.HasAttribute("hidden"));
        Assert.Null(root.QuerySelector("input[type=search]")!.GetAttribute("name"));

        var chosen = await RenderAsync<SearchSelect>(P(("Id", "r"), ("Name", "recipeId"), ("Label", "Recipe"), ("Options", options), ("Value", "k")));
        Assert.Equal("Chicken korma", chosen.QuerySelector("summary")!.TextContent.Trim());
        Assert.Equal("k", chosen.QuerySelector("input[type=radio][checked]")!.GetAttribute("value"));
    }

    [Fact]
    public async Task CheckRow_is_a_checkbox_button()
    {
        var root = await RenderAsync<CheckRow>(P(("Checked", false), ("Title", "butter"),
            ("CheckedLabel", "Need butter after all"), ("UncheckedLabel", "Already have butter")));
        var button = root.QuerySelector("button[type=submit][role=checkbox]")!;
        Assert.NotNull(button);
        Assert.Equal(["row", "check-row"], Classes(button));
        Assert.Equal("false", button.GetAttribute("aria-checked"));
        Assert.Equal("Already have butter", button.GetAttribute("aria-label"));
        var check = button.QuerySelector(".check")!;
        Assert.DoesNotContain("check--on", Classes(check));
        Assert.Null(check.QuerySelector("svg"));
        Assert.Equal("butter", button.QuerySelector(".row__title")!.TextContent);
    }

    [Fact]
    public async Task CheckRow_checked_and_auto()
    {
        var root = await RenderAsync<CheckRow>(P(("Checked", true), ("Title", "butter"),
            ("CheckedLabel", "Need butter after all"), ("Sub", "Pantry")));
        var button = root.QuerySelector("button")!;
        Assert.Equal("true", button.GetAttribute("aria-checked"));
        Assert.Contains("row--done", Classes(button));
        Assert.Equal("Need butter after all", button.GetAttribute("aria-label"));
        var check = button.QuerySelector(".check")!;
        Assert.Contains("check--on", Classes(check));
        Assert.NotNull(check.QuerySelector("svg"));

        var auto = await RenderAsync<CheckRow>(P(("Checked", true), ("Auto", true), ("Title", "butter")));
        var autoCheck = auto.QuerySelector(".check")!;
        Assert.Contains("check--auto", Classes(autoCheck));
        Assert.DoesNotContain("check--on", Classes(autoCheck));
    }

    [Fact]
    public async Task CheckRow_sub_can_carry_a_hook_class()
    {
        var root = await RenderAsync<CheckRow>(P(("Title", "butter"), ("Sub", "Pie, Tart"), ("SubClass", "item-sources")));
        var sub = root.QuerySelector("button .row__sub")!;
        Assert.Equal(["row__sub", "item-sources"], Classes(sub));
        Assert.Equal("Pie, Tart", sub.TextContent);
    }

    [Fact]
    public async Task TextField_labels_and_describes()
    {
        var root = await RenderAsync<TextField>(P(("Id", "title"), ("Label", "Title"), ("Name", "Title"),
            ("Value", "Soup"), ("Hint", "Up to 200"), ("Error", "Give it a title"), ("maxlength", "200")));
        var field = root.QuerySelector("div.field")!;
        var label = field.QuerySelector("label.field__label[for=title]")!;
        Assert.Equal("Title", label.TextContent);
        Assert.DoesNotContain("sr-only", Classes(label));
        var input = field.QuerySelector("input#title")!;
        Assert.Equal(["input", "input--invalid"], Classes(input));
        Assert.Equal("text", input.GetAttribute("type"));
        Assert.Equal("Title", input.GetAttribute("name"));
        Assert.Equal("Soup", input.GetAttribute("value"));
        Assert.Equal("true", input.GetAttribute("aria-invalid"));
        Assert.Equal("title-hint title-error", input.GetAttribute("aria-describedby"));
        Assert.Equal("200", input.GetAttribute("maxlength"));
        Assert.Equal("Up to 200", field.QuerySelector("p.field__hint#title-hint")!.TextContent);
        Assert.Equal("Give it a title", field.QuerySelector("p.field__error#title-error[role=alert]")!.TextContent);

        var plain = await RenderAsync<TextField>(P(("Id", "q"), ("Label", "Search")));
        var plainInput = plain.QuerySelector("input#q")!;
        Assert.False(plainInput.HasAttribute("aria-invalid"));
        Assert.False(plainInput.HasAttribute("aria-describedby"));
        Assert.Null(plain.QuerySelector(".field__hint"));
        Assert.Null(plain.QuerySelector(".field__error"));
    }

    [Fact]
    public async Task TextField_multiline_unit_and_hidden_label()
    {
        var multi = await RenderAsync<TextField>(P(("Id", "method"), ("Label", "Method"), ("Multiline", true),
            ("Rows", 10), ("Value", "Stir")));
        var textarea = multi.QuerySelector("textarea.textarea#method")!;
        Assert.Equal("10", textarea.GetAttribute("rows"));
        Assert.Equal("Stir", textarea.TextContent);
        Assert.Null(multi.QuerySelector("input"));

        var unit = await RenderAsync<TextField>(P(("Id", "weight"), ("Label", "Weight"), ("Unit", "kg"),
            ("Type", "number"), ("Small", true), ("HideLabel", true)));
        var wrap = unit.QuerySelector(".input-unit")!;
        Assert.NotNull(wrap.QuerySelector("input.input.input--sm[type=number]"));
        Assert.Equal("kg", wrap.QuerySelector("span.muted")!.TextContent);
        Assert.Contains("sr-only", Classes(unit.QuerySelector("label")!));
    }

    [Fact]
    public async Task TextField_wraps_a_bound_child()
    {
        var root = await RenderAsync<TextField>(P(("Id", "x"), ("Label", "Name"),
            ("ChildContent", Markup("<input id='x' class='input'>"))));
        Assert.Single(root.QuerySelectorAll("input"));
        Assert.NotNull(root.QuerySelector("input#x.input"));
        Assert.NotNull(root.QuerySelector("label[for=x]"));
    }

    [Fact]
    public async Task SelectField_marks_the_selected_option()
    {
        IReadOnlyList<SelectOption> options = [new("1", "Pantry"), new("3", "Garden")];
        var root = await RenderAsync<SelectField>(P(("Id", "location"), ("Label", "Where"), ("Name", "Location"),
            ("Options", options), ("Value", "3"), ("Error", "Pick one")));
        var select = root.QuerySelector("div.field select.select#location")!;
        Assert.Equal("Location", select.GetAttribute("name"));
        Assert.Equal("true", select.GetAttribute("aria-invalid"));
        Assert.Equal("location-error", select.GetAttribute("aria-describedby"));
        Assert.NotNull(root.QuerySelector("label[for=location]"));
        Assert.True(select.QuerySelector("option[value='3']")!.HasAttribute("selected"));
        Assert.False(select.QuerySelector("option[value='1']")!.HasAttribute("selected"));
        Assert.Equal("Pantry", select.QuerySelector("option[value='1']")!.TextContent);
    }

    [Fact]
    public async Task Stepper_posts_deltas()
    {
        var root = await RenderAsync<Stepper>(P(("Label", "Portions"), ("Value", 2), ("Unit", "portions"),
            ("Action", "/freezer/b1/adjust"), ("HxTarget", "#freezer-list"),
            ("DecreaseLabel", "One fewer portion"), ("IncreaseLabel", "One more portion")));
        var group = root.QuerySelector("div.stepper[role=group]")!;
        Assert.Equal("Portions", group.GetAttribute("aria-label"));
        var forms = group.QuerySelectorAll("form");
        Assert.Equal(2, forms.Length);
        foreach (var form in forms)
        {
            Assert.Equal("post", form.GetAttribute("method"));
            Assert.Equal("/freezer/b1/adjust", form.GetAttribute("action"));
            Assert.Equal("/freezer/b1/adjust", form.GetAttribute("hx-post"));
            Assert.Equal("#freezer-list", form.GetAttribute("hx-target"));
            Assert.Equal("outerHTML", form.GetAttribute("hx-swap"));
            Assert.NotNull(form.QuerySelector("input[type=hidden][name=__RequestVerificationToken]"));
        }
        Assert.Equal("-1", forms[0].QuerySelector("input[name=delta]")!.GetAttribute("value"));
        Assert.Equal("1", forms[1].QuerySelector("input[name=delta]")!.GetAttribute("value"));
        Assert.Equal("One fewer portion", forms[0].QuerySelector("button.btn-icon")!.GetAttribute("aria-label"));
        Assert.Equal("One more portion", forms[1].QuerySelector("button.btn-icon")!.GetAttribute("aria-label"));
        Assert.Equal("2", group.QuerySelector(".stepper__value")!.TextContent.Trim());
        Assert.Equal("portions", group.QuerySelector("span.t-small.muted")!.TextContent);
    }

    [Fact]
    public async Task Stepper_disables_at_the_bounds()
    {
        var root = await RenderAsync<Stepper>(P(("Label", "Portions"), ("Value", 0), ("Min", 0),
            ("Action", "/a"), ("DecreaseLabel", "Less"), ("IncreaseLabel", "More"), ("Small", true)));
        Assert.Contains("stepper--sm", Classes(root.QuerySelector(".stepper")!));
        Assert.Null(root.QuerySelector("form[hx-post]"));
        var buttons = root.QuerySelectorAll("button");
        Assert.True(buttons[0].HasAttribute("disabled"));
        Assert.False(buttons[1].HasAttribute("disabled"));

        var top = await RenderAsync<Stepper>(P(("Label", "Portions"), ("Value", 5), ("Max", 5),
            ("Action", "/a"), ("DecreaseLabel", "Less"), ("IncreaseLabel", "More")));
        var topButtons = top.QuerySelectorAll("button");
        Assert.False(topButtons[0].HasAttribute("disabled"));
        Assert.True(topButtons[1].HasAttribute("disabled"));
    }

    [Fact]
    public async Task Segmented_is_a_radiogroup_of_submit_buttons()
    {
        IReadOnlyList<SegmentedOption> options =
            [new("auto", "Auto"), new("light", "Light", IconName.Sun), new("dark", "Dark", IconName.Moon)];
        var root = await RenderAsync<Segmented>(P(("Label", "Theme"), ("Name", "theme"), ("Options", options),
            ("Selected", "dark")));
        var group = root.QuerySelector("div.segmented[role=radiogroup]")!;
        Assert.Equal("Theme", group.GetAttribute("aria-label"));
        var buttons = group.QuerySelectorAll("button[type=submit][name=theme][role=radio]");
        Assert.Equal(3, buttons.Length);
        foreach (var button in buttons)
        {
            var expected = button.GetAttribute("value") == "dark" ? "true" : "false";
            Assert.Equal(expected, button.GetAttribute("aria-checked"));
        }
        Assert.NotNull(buttons[2].QuerySelector("svg"));
        Assert.Null(buttons[0].QuerySelector("svg"));
        Assert.Equal("Dark", buttons[2].TextContent.Trim());
    }

    [Fact]
    public async Task Switch_reports_its_state()
    {
        var root = await RenderAsync<Switch>(P(("On", true), ("Label", "In season")));
        var button = root.QuerySelector("span.switch-tap > button.switch[type=submit][role=switch]")!;
        Assert.Equal("true", button.GetAttribute("aria-checked"));
        Assert.Equal("In season", button.GetAttribute("aria-label"));

        var off = await RenderAsync<Switch>(P(("On", false), ("Label", "In season")));
        Assert.Equal("false", off.QuerySelector("button.switch")!.GetAttribute("aria-checked"));
    }

    [Fact]
    public async Task Switch_can_be_a_checkbox_posted_with_its_form()
    {
        var root = await RenderAsync<Switch>(P(("On", true), ("Label", "Ella is out"), ("FieldName", "out"), ("Value", "ella")));
        var input = root.QuerySelector("label.switch-tap > input.switch[type=checkbox][role=switch]")!;
        Assert.Equal("out", input.GetAttribute("name"));
        Assert.Equal("ella", input.GetAttribute("value"));
        Assert.True(input.HasAttribute("checked"));
        Assert.Equal("Ella is out", input.GetAttribute("aria-label"));
        Assert.Null(root.QuerySelector("button"));

        var off = await RenderAsync<Switch>(P(("On", false), ("Label", "Ella is out"), ("FieldName", "out"), ("Value", "ella"), ("disabled", true)));
        Assert.False(off.QuerySelector("input.switch")!.HasAttribute("checked"));
        Assert.True(off.QuerySelector("input.switch")!.HasAttribute("disabled"));
    }

    [Fact]
    public async Task Tabs_mark_the_current_page()
    {
        IReadOnlyList<TabItem> items =
            [new("Ingredients", "/r/1", false), new("Method", "/r/1/method", true), new("Notes", "/r/1/notes", false)];
        var root = await RenderAsync<Tabs>(P(("Label", "Recipe sections"), ("Items", items)));
        var nav = root.QuerySelector("nav.tabs")!;
        Assert.Equal("Recipe sections", nav.GetAttribute("aria-label"));
        var links = nav.QuerySelectorAll("a.tab");
        Assert.Equal(3, links.Length);
        Assert.Contains("tab--active", Classes(links[1]));
        Assert.Equal("page", links[1].GetAttribute("aria-current"));
        Assert.Equal("/r/1/method", links[1].GetAttribute("href"));
        Assert.False(links[0].HasAttribute("aria-current"));
        Assert.False(links[2].HasAttribute("aria-current"));
        Assert.DoesNotContain("tab--active", Classes(links[0]));
        Assert.Null(root.QuerySelector("[role=tab]"));
    }

    [Fact]
    public async Task PersonToggle_pressed_state()
    {
        var root = await RenderAsync<PersonToggle>(P(("Name", "Ella"), ("Pressed", false), ("Sub", "Away"),
            ("FieldName", "person"), ("value", "ella")));
        var button = root.QuerySelector("button.person-toggle[type=submit]")!;
        Assert.Equal("false", button.GetAttribute("aria-pressed"));
        Assert.Equal("person", button.GetAttribute("name"));
        Assert.Equal("ella", button.GetAttribute("value"));
        Assert.NotNull(button.QuerySelector(".avatar.avatar--lg"));
        Assert.Contains("Ella", button.TextContent);
        Assert.Equal("Away", button.QuerySelector("span.t-small.muted")!.TextContent);

        var pressed = await RenderAsync<PersonToggle>(P(("Name", "Ella"), ("Pressed", true)));
        Assert.Equal("true", pressed.QuerySelector("button")!.GetAttribute("aria-pressed"));
        Assert.Null(pressed.QuerySelector(".muted"));
    }

    [Fact]
    public async Task PersonCheck_is_a_checkbox_inside_a_person_tile()
    {
        var root = await RenderAsync<PersonCheck>(P(("Name", "Ella"), ("FieldName", "eaters"), ("Value", "ella"), ("Checked", true), ("Colour", 3)));
        var label = root.QuerySelector("label.person-toggle")!;
        var box = label.QuerySelector("input[type=checkbox].sr-only")!;
        Assert.Equal(("eaters", "ella"), (box.GetAttribute("name"), box.GetAttribute("value")));
        Assert.True(box.HasAttribute("checked"));
        Assert.False(box.HasAttribute("disabled"));
        Assert.False(box.HasAttribute("id"));
        Assert.Equal("eater-ella", (await RenderAsync<PersonCheck>(P(("Name", "Ella"), ("FieldName", "eater"), ("Value", "ella"), ("InputId", "eater-ella"))))
            .QuerySelector("input[type=checkbox]")!.Id);
        Assert.NotNull(label.QuerySelector(".avatar.avatar--lg.pc"));
        Assert.Equal("Ella", label.QuerySelector("span:not(.avatar)")!.TextContent);

        var away = await RenderAsync<PersonCheck>(P(("Name", "Sam"), ("FieldName", "eaters"), ("Value", "sam"), ("Disabled", true), ("Sub", "Out")));
        var input = away.QuerySelector("label.person-toggle input[type=checkbox]")!;
        Assert.False(input.HasAttribute("checked"));
        Assert.True(input.HasAttribute("disabled"));
        Assert.Equal("Out", away.QuerySelector("label.person-toggle span.t-small.muted")!.TextContent);
    }

    [Fact]
    public async Task Table_has_a_caption_for_screen_readers()
    {
        var root = await RenderAsync<Table>(P(("Caption", "Roast guides"),
            ("Head", Markup("<th>Cut</th><th>Rest</th>")),
            ("Body", Markup("<tr class=\"table__row--selected\"><td>Beef</td><td>15 min</td></tr>"))));
        var table = root.QuerySelector("table.table")!;
        var caption = table.QuerySelector("caption")!;
        Assert.Equal("Roast guides", caption.TextContent);
        Assert.Contains("sr-only", Classes(caption));
        Assert.Equal(2, table.QuerySelectorAll("thead > tr > th").Length);
        Assert.NotNull(table.QuerySelector("tbody > tr.table__row--selected > td"));

        var shown = await RenderAsync<Table>(P(("Caption", "Roast guides"), ("ShowCaption", true),
            ("Head", Markup("<th>Cut</th>")), ("Body", Markup("<tr><td>Beef</td></tr>"))));
        Assert.DoesNotContain("sr-only", Classes(shown.QuerySelector("caption")!));
    }

    [Fact]
    public async Task InputStepper_is_a_labelled_number_input_with_step_buttons()
    {
        var root = await RenderAsync<InputStepper>(P(("Id", "a-servings"), ("Name", "servings"), ("Label", "Servings"),
            ("Value", (int?)4), ("Min", 1), ("Hint", "Leave as is for the recipe's servings"),
            ("DecreaseLabel", "Fewer servings"), ("IncreaseLabel", "More servings")));
        var field = root.QuerySelector("div.field")!;
        Assert.Equal("a-servings", field.QuerySelector("label.field__label")!.GetAttribute("for"));
        Assert.Equal("Servings", field.QuerySelector("label.field__label")!.TextContent);
        Assert.Equal("Leave as is for the recipe's servings", field.QuerySelector(".field__hint")!.TextContent);
        var input = field.QuerySelector(".stepper > input.stepper__value#a-servings[type=number][name=servings]")!;
        Assert.Equal("1", input.GetAttribute("min"));
        Assert.Equal("100", input.GetAttribute("max"));
        Assert.Equal("4", input.GetAttribute("value"));
        var buttons = field.QuerySelectorAll(".stepper > button.btn-icon[type=button][data-step]");
        Assert.Equal(2, buttons.Length);
        Assert.Equal(("-1", "Fewer servings"), (buttons[0].GetAttribute("data-step"), buttons[0].GetAttribute("aria-label")));
        Assert.Equal(("1", "More servings"), (buttons[1].GetAttribute("data-step"), buttons[1].GetAttribute("aria-label")));

        var empty = await RenderAsync<InputStepper>(P(("Id", "x"), ("Name", "extraToFreeze"), ("Label", "Extra to freeze"),
            ("DecreaseLabel", "Fewer to freeze"), ("IncreaseLabel", "More to freeze")));
        var blank = empty.QuerySelector("input[type=number]")!;
        Assert.Equal("", blank.GetAttribute("value") ?? "");
        Assert.Equal("0", blank.GetAttribute("min"));
        Assert.Null(empty.QuerySelector(".field__hint"));
    }
}
