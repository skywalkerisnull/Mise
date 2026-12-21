using Mise.Contracts.Recipes.V1;
using Mise.Server.Recipes;
using Mise.Server.Web.Components.Partials;

namespace Mise.UnitTests.Ui;

public class IngredientGroupComponentTests
{
    private static IReadOnlyList<Ingredient> RoastVeg() =>
        IngredientParser.ParseLines(["1 kg lamb leg", "Pick from Vegetables:", "500g pumpkin", "? 2 carrots", "", "salt"]);

    [Fact]
    public async Task The_recipe_page_shows_each_group_under_its_own_heading_with_the_optional_lines_marked()
    {
        var root = await UiRenderer.RenderAsync<IngredientList>(new Dictionary<string, object?>
        {
            ["Ingredients"] = RoastVeg(),
            ["Grouped"] = true,
        });

        var lists = root.QuerySelectorAll("ul.ingredient-list");
        Assert.Equal(3, lists.Length);
        var group = root.QuerySelector(".ing-group")!;
        Assert.Equal("Vegetables · pick some", group.QuerySelector("h3.ing-group__title")!.TextContent.Trim());
        var lines = group.QuerySelectorAll("li.ing");
        Assert.Equal(2, lines.Length);
        Assert.Null(lines[0].QuerySelector(".ing__optional"));
        Assert.Equal("optional", lines[1].QuerySelector(".ing__optional")!.TextContent.Trim());
        Assert.Contains("lamb leg", lists[0].TextContent);
        Assert.Contains("salt", lists[2].TextContent);
        Assert.Equal(4, root.QuerySelectorAll("li.ing").Length);
    }

    [Fact]
    public async Task Without_groups_the_list_is_one_plain_list_as_before()
    {
        var root = await UiRenderer.RenderAsync<IngredientList>(new Dictionary<string, object?>
        {
            ["Ingredients"] = IngredientParser.ParseLines(["2 eggs", "1 cup milk"]),
            ["Grouped"] = true,
        });

        Assert.Single(root.QuerySelectorAll("ul.ingredient-list"));
        Assert.Empty(root.QuerySelectorAll(".ing-group, .ing__optional"));
        Assert.Equal(2, root.QuerySelectorAll("li.ing").Length);
    }

    [Fact]
    public async Task Elsewhere_the_list_ignores_groups()
    {
        var root = await UiRenderer.RenderAsync<IngredientList>(new Dictionary<string, object?> { ["Ingredients"] = RoastVeg() });

        Assert.Single(root.QuerySelectorAll("ul.ingredient-list"));
        Assert.Empty(root.QuerySelectorAll(".ing-group, .ing__optional"));
    }

    [Fact]
    public async Task The_editor_preview_says_which_group_a_line_is_in()
    {
        var root = await UiRenderer.RenderAsync<IngredientPreview>(new Dictionary<string, object?> { ["Ingredients"] = RoastVeg() });

        var rows = root.QuerySelectorAll("tbody tr");
        Assert.Equal(4, rows.Length);
        Assert.Equal("Pick from", root.QuerySelectorAll("thead th")[^1].TextContent);
        Assert.Equal(["", "Vegetables", "Vegetables (optional)", ""], rows.Select(r => r.QuerySelectorAll("td")[^1].TextContent));
    }
}
