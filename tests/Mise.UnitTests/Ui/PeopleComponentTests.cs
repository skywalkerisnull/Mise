using Mise.Contracts.Household.V1;
using Mise.Server.Web.Components.Household;
using Mise.UnitTests.Web;
using static Mise.UnitTests.Ui.UiRenderer;

namespace Mise.UnitTests.Ui;

public class PeopleComponentTests
{
    private static Dictionary<string, object?> P(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value);

    /// <summary>The sample household with colours, Ella's allergy and Sam's dislike; Mum is signed in.</summary>
    private static Person[] Household()
    {
        var people = PeopleTextTests.Household();
        for (var i = 0; i < people.Length; i++) people[i].AvatarColour = i + 1;
        people[0].SignedIn = true;
        people[0].SignInName = "Mum Smith";
        people[0].IsMe = true;
        people[2].Allergies.Add("peanuts");
        people[3].Dislikes.Add("mushrooms");
        foreach (var p in people.Skip(1)) p.ClaimableByName = true;
        return people;
    }

    [Fact]
    public async Task Phone_rows_show_the_role_portion_and_foods()
    {
        var root = await RenderAsync<PeopleView>(P(("People", Household()), ("IsParent", true)));
        Assert.Equal("People", root.QuerySelector("h1")!.TextContent);
        Assert.NotNull(root.QuerySelector("a.btn-icon[href='/more'][aria-label='Back to More']"));
        Assert.Equal(
            "Who's eating sets how much we cook. All four of us is 3¼ portions, so recipes cook for 4.",
            root.QuerySelector("#people p.muted.only-phone")!.TextContent);

        var rows = root.QuerySelectorAll("#people section.list[aria-label='People in the household'] > a.row");
        Assert.Equal(4, rows.Length);
        Assert.Equal("/people/ella/edit", rows[2].GetAttribute("href"));
        Assert.Equal("/people/_edit?id=ella", rows[2].GetAttribute("hx-get"));
        Assert.True(rows[2].HasAttribute("data-panel"));
        Assert.NotNull(rows[2].QuerySelector(".avatar.avatar--lg.pc"));
        Assert.Equal("Ella", rows[2].QuerySelector(".row__title")!.TextContent);
        Assert.Equal("Child, 9, ¾ portion", rows[2].QuerySelector(".row__sub")!.TextContent);
        Assert.Equal("Allergic to peanuts", rows[2].QuerySelector(".chip.chip--danger")!.TextContent);
        Assert.Equal("Doesn't like mushrooms", rows[3].QuerySelector(".chip:not(.chip--danger)")!.TextContent);
        Assert.Equal("Parent, full portion", rows[0].QuerySelector(".row__sub")!.TextContent);
        Assert.Null(rows[0].QuerySelector(".chip"));
        Assert.NotNull(rows[0].QuerySelector(".row__chev"));

        Assert.Equal(
            "Allergies show as warnings on recipes and plans. Dislikes show as a gentle note.",
            root.QuerySelector(".alert.alert--info")!.TextContent.Trim());
        var add = root.QuerySelectorAll("a.btn").Where(a => a.TextContent.Trim() == "Add person").ToList();
        Assert.Equal(2, add.Count);
        Assert.All(add, a => Assert.Equal("/people/new", a.GetAttribute("href")));
        Assert.All(add, a => Assert.Equal("/people/_edit", a.GetAttribute("hx-get")));
    }

    [Fact]
    public async Task The_desktop_table_lists_people_with_edit_buttons_and_the_summary()
    {
        var root = await RenderAsync<PeopleView>(P(("People", Household()), ("IsParent", true), ("EditingId", "ella")));
        var table = root.QuerySelector("#people table.table")!;
        Assert.Equal("People in the household", table.QuerySelector("caption.sr-only")!.TextContent);
        Assert.Equal(["Person", "Role", "Portion", "Allergies", "Dislikes", "Actions"],
            table.QuerySelectorAll("thead th").Select(th => th.TextContent.Trim()));
        var rows = table.QuerySelectorAll("tbody tr");
        Assert.Equal(4, rows.Length);
        var ella = rows[2].QuerySelectorAll("td");
        Assert.Equal("Ella", ella[0].QuerySelector("b")!.TextContent);
        Assert.NotNull(ella[0].QuerySelector(".avatar.pc"));
        Assert.Equal("Child, 9", ella[1].TextContent.Trim());
        Assert.Equal("¾", ella[2].TextContent.Trim());
        Assert.Equal("Allergic to peanuts", ella[3].QuerySelector(".chip.chip--danger")!.TextContent);
        Assert.Equal("None", ella[4].TextContent.Trim());
        var edit = ella[5].QuerySelector("a.btn.btn--ghost[aria-label='Edit Ella']")!;
        Assert.Equal("/people/ella/edit", edit.GetAttribute("href"));
        Assert.Contains("table__row--selected", rows[2].ClassList);
        Assert.Equal("true", rows[2].GetAttribute("aria-current"));
        Assert.Equal("All four of us is 3¼ portions, so recipes cook for 4.", table.QuerySelector("tfoot td")!.TextContent.Trim());
    }

    [Fact]
    public async Task Children_see_the_list_without_add_or_edit()
    {
        var root = await RenderAsync<PeopleView>(P(("People", Household()), ("IsParent", false)));
        Assert.DoesNotContain(root.QuerySelectorAll("a.btn"), a => a.TextContent.Trim() == "Add person");
        Assert.Empty(root.QuerySelectorAll("a[href^='/people/']"));
        var rows = root.QuerySelectorAll("section.list[aria-label='People in the household'] > .row");
        Assert.Equal(4, rows.Length);
        Assert.Equal("Child, 9, ¾ portion", rows[2].QuerySelector(".row__sub")!.TextContent);
        Assert.DoesNotContain(root.QuerySelectorAll("table th"), th => th.TextContent.Trim() == "Actions");
    }

    [Fact]
    public async Task No_people_yet_explains_what_they_are_for()
    {
        var root = await RenderAsync<PeopleView>(P(("People", Array.Empty<Person>()), ("IsParent", true)));
        Assert.Equal("Add who eats here and Mise works out how much to cook.", root.QuerySelector("#people p.muted.only-phone")!.TextContent);
        Assert.Null(root.QuerySelector("#people section.list"));
        Assert.Null(root.QuerySelector("#people table"));
    }

    [Fact]
    public async Task A_new_person_panel_posts_the_form_without_the_sign_in_section()
    {
        var root = await RenderAsync<PersonEditPanel>(P(("Person", new Person()), ("People", Household()), ("IsParent", true)));
        var dialog = root.QuerySelector("dialog#person-panel.panel-dialog")!;
        Assert.False(dialog.HasAttribute("open"));
        Assert.Equal("Add person", dialog.QuerySelector("h2")!.TextContent);
        var form = dialog.QuerySelector("form[action='/people/save']")!;
        Assert.Equal("/people/save", form.GetAttribute("hx-post"));
        Assert.Equal("#people", form.GetAttribute("hx-target"));
        Assert.NotNull(form.QuerySelector("input#p-name[name=name]"));
        Assert.NotNull(form.QuerySelector("input#p-age[name=age][type=number]"));
        Assert.Equal(["2", "1"], form.QuerySelectorAll("input[type=radio][name=role]").Select(i => i.GetAttribute("value")));
        Assert.Equal(["0.5", "0.75", "1", "1.5"], form.QuerySelectorAll("input[type=radio][name=portion]").Select(i => i.GetAttribute("value")));
        Assert.Equal("Separate with commas, e.g. peanuts, sesame", form.QuerySelector("#p-allergies-hint")!.TextContent);
        Assert.NotNull(form.QuerySelector("input#p-dislikes[name=dislikes]"));
        Assert.Equal("Save person", form.QuerySelector("button[type=submit]:not([role])")!.TextContent.Trim());
        Assert.Null(dialog.QuerySelector(".person-sign-in"));
        Assert.Null(dialog.QuerySelector("form[action$='/delete']"));
    }

    [Fact]
    public async Task Editing_shows_the_values_chips_and_sign_in_section()
    {
        var people = Household();
        var root = await RenderAsync<PersonEditPanel>(P(("Person", people[2]), ("People", people), ("IsParent", true), ("Open", true)));
        var dialog = root.QuerySelector("dialog#person-panel[open]")!;
        Assert.Equal("Edit Ella", dialog.QuerySelector("h2")!.TextContent);
        Assert.Equal("Ella", dialog.QuerySelector("#p-name")!.GetAttribute("value"));
        Assert.Equal("9", dialog.QuerySelector("#p-age")!.GetAttribute("value"));
        Assert.True(dialog.QuerySelector("input[name=role][value='2']")!.HasAttribute("checked"));
        Assert.True(dialog.QuerySelector("input[name=portion][value='0.75']")!.HasAttribute("checked"));
        Assert.Equal("About three-quarters of an adult serve.", dialog.QuerySelector("#p-portion-hint")!.TextContent);
        Assert.Equal(
            "Describes them and sets their usual portion. What they can change comes from their sign-in.",
            dialog.QuerySelector("#p-role-hint")!.TextContent);
        Assert.Equal("peanuts", dialog.QuerySelector("#p-allergies")!.GetAttribute("value"));
        Assert.Equal("Allergic to peanuts", dialog.QuerySelector(".chip.chip--danger")!.TextContent);
        Assert.Equal("Save Ella", dialog.QuerySelector("form[action='/people/save'] button.btn--primary")!.TextContent.Trim());
        Assert.NotNull(dialog.QuerySelector("a.btn[href='/people']"));

        var signIn = dialog.QuerySelector(".person-sign-in")!;
        Assert.Contains("Not linked yet. Whoever signs in first with the first name Ella is linked automatically.", signIn.TextContent);
        var link = signIn.QuerySelector("form[action='/people/ella/link']")!;
        Assert.Equal(["mum"], link.QuerySelectorAll("select[name=from] option").Select(o => o.GetAttribute("value")));
        var merge = signIn.QuerySelector("form[action='/people/ella/merge']")!;
        Assert.Equal(["mum", "dad", "sam"], merge.QuerySelectorAll("select[name=other] option").Select(o => o.GetAttribute("value")));
        Assert.Contains("Ella will be removed and their meals, absences and votes moved", merge.TextContent);
        Assert.NotNull(merge.QuerySelector("input[type=checkbox][name=confirm][value=yes]"));
        Assert.NotNull(dialog.QuerySelector("form[action='/people/ella/delete'] button"));
        Assert.Equal("Remove Ella", dialog.QuerySelector("form[action='/people/ella/delete'] button")!.TextContent.Trim());
    }

    [Fact]
    public async Task A_signed_in_person_can_be_unlinked()
    {
        var people = Household();
        var dad = people[1];
        dad.SignedIn = true;
        dad.SignInName = "Dad Smith";
        var root = await RenderAsync<PersonEditPanel>(P(("Person", dad), ("People", people), ("IsParent", true)));
        var signIn = root.QuerySelector(".person-sign-in")!;
        Assert.Contains("Signed in as Dad Smith", signIn.TextContent);
        Assert.Equal("Unlink sign-in", signIn.QuerySelector("form[action='/people/dad/unlink'] button")!.TextContent.Trim());
        Assert.Null(signIn.QuerySelector("form[action='/people/dad/link']"));
    }

    [Fact]
    public async Task An_unlinked_person_is_not_promised_a_name_match()
    {
        var people = Household();
        people[3].ClaimableByName = false;
        var root = await RenderAsync<PersonEditPanel>(P(("Person", people[3]), ("People", people), ("IsParent", true)));
        var text = root.QuerySelector(".person-sign-in")!.TextContent;
        Assert.Contains("Not linked", text);
        Assert.DoesNotContain("linked automatically", text);
    }

    [Fact]
    public async Task You_cannot_remove_or_merge_yourself_away()
    {
        var people = Household();
        var root = await RenderAsync<PersonEditPanel>(P(("Person", people[0]), ("People", people), ("IsParent", true)));
        Assert.NotNull(root.QuerySelector(".person-sign-in"));
        Assert.Null(root.QuerySelector("form[action='/people/mum/merge']"));
        Assert.Null(root.QuerySelector("form[action='/people/mum/delete']"));
    }

    [Fact]
    public async Task The_sign_in_section_is_for_parents_only()
    {
        var people = Household();
        var root = await RenderAsync<PersonEditPanel>(P(("Person", people[2]), ("People", people), ("IsParent", false)));
        Assert.Null(root.QuerySelector(".person-sign-in"));
    }

    [Fact]
    public async Task Field_errors_show_under_their_fields()
    {
        var errors = new Dictionary<string, string> { ["name"] = "Someone in the household is already called Ella.", ["age"] = "Give an age from 0 to 120, or leave it blank." };
        var root = await RenderAsync<PersonEditPanel>(P(("Person", new Person { Name = "Ella" }), ("People", Household()), ("Errors", errors)));
        Assert.Equal("Someone in the household is already called Ella.", root.QuerySelector("#p-name-error")!.TextContent);
        Assert.Equal("Give an age from 0 to 120, or leave it blank.", root.QuerySelector("#p-age-error")!.TextContent);
        Assert.Equal("Ella", root.QuerySelector("#p-name")!.GetAttribute("value"));
    }
}
