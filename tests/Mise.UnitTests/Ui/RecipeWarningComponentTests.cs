using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Web.Components.Partials;
using Mise.Server.Web.Components.Plan;
using Mise.UnitTests.Web;

namespace Mise.UnitTests.Ui;

/// <summary>The recipe page's warnings (m-recipe-allergy): alerts, the who's eating card and the ingredient chips.</summary>
public class RecipeWarningComponentTests
{
    private static FoodWarning[] Warnings() =>
    [
        WarningTextTests.Allergy("Ella", "peanuts", "peanut butter", "crushed peanuts"),
        WarningTextTests.Dislike("Sam", "mushrooms", "button mushrooms"),
    ];

    [Fact]
    public async Task Food_alerts_show_allergies_as_alerts_and_dislikes_as_notes()
    {
        var root = await UiRenderer.RenderAsync<FoodAlerts>(new Dictionary<string, object?> { ["Warnings"] = Warnings() });

        var alert = root.QuerySelector(".food-alerts .alert.alert--error[role=alert]")!;
        Assert.Equal("Contains peanuts — Ella is allergic", alert.QuerySelector("strong")!.TextContent);
        Assert.Equal("Peanut butter and crushed peanuts are in this recipe.", alert.QuerySelector("span.t-small")!.TextContent);
        Assert.Equal("Sam doesn't like mushrooms", root.QuerySelector(".food-alerts p.t-small.muted")!.TextContent);

        var none = await UiRenderer.RenderAsync<FoodAlerts>(new Dictionary<string, object?> { ["Warnings"] = Array.Empty<FoodWarning>() });
        Assert.Null(none.QuerySelector(".food-alerts"));
    }

    [Fact]
    public async Task Who_is_eating_toggles_each_person_with_a_get_form()
    {
        var root = await UiRenderer.RenderAsync<RecipeEaters>(new Dictionary<string, object?>
        {
            ["RecipeId"] = "satay",
            ["People"] = PeopleTextTests.Household(),
            ["Eating"] = new[] { "mum", "dad", "ella", "sam" },
            ["Warnings"] = Warnings(),
            ["Serves"] = 4,
        });

        var card = root.QuerySelector("section.card[aria-labelledby=eating-heading]")!;
        Assert.Equal("Who's eating", card.QuerySelector("h2#eating-heading")!.TextContent);
        var form = card.QuerySelector("form[method=get][action='/recipes/satay']")!;
        Assert.Equal("Who's eating", form.QuerySelector("[role=group]")!.GetAttribute("aria-label"));
        var buttons = form.QuerySelectorAll("button.person-toggle[name=eaters]");
        Assert.Equal(["Mum is eating", "Dad is eating", "Ella is eating, allergic to peanuts", "Sam is eating"],
            buttons.Select(b => b.GetAttribute("aria-label")));
        Assert.All(buttons, b => Assert.Equal("true", b.GetAttribute("aria-pressed")));
        Assert.Equal("dad,ella,sam", buttons[0].GetAttribute("value"));
        Assert.Equal("mum,dad,sam", buttons[2].GetAttribute("value"));
        Assert.NotNull(buttons[2].QuerySelector(".avatar.avatar--alert"));
        Assert.Null(buttons[0].QuerySelector(".avatar--alert"));
        Assert.Equal("Serves 4", card.QuerySelector(".recipe-eaters__serves .t-h3")!.TextContent);
        Assert.Equal("From 3¼ portions", card.QuerySelector(".recipe-eaters__serves .t-small.muted")!.TextContent);

        var onlyElla = await UiRenderer.RenderAsync<RecipeEaters>(new Dictionary<string, object?>
        {
            ["RecipeId"] = "satay",
            ["People"] = PeopleTextTests.Household(),
            ["Eating"] = new[] { "ella" },
            ["Warnings"] = Warnings(),
            ["Serves"] = 1,
        });
        var ella = onlyElla.QuerySelectorAll("button.person-toggle")[2];
        Assert.Equal("none", ella.GetAttribute("value"));
        var mum = onlyElla.QuerySelectorAll("button.person-toggle")[0];
        Assert.Equal(("false", "Mum isn't eating", "mum,ella"), (mum.GetAttribute("aria-pressed"), mum.GetAttribute("aria-label"), mum.GetAttribute("value")));
        Assert.Equal("From ¾ portion", onlyElla.QuerySelector(".recipe-eaters__serves .t-small.muted")!.TextContent);
    }

    [Fact]
    public async Task Ingredients_that_matched_get_a_chip()
    {
        Ingredient I(string name) => new() { Name = name };
        var root = await UiRenderer.RenderAsync<IngredientList>(new Dictionary<string, object?>
        {
            ["Ingredients"] = new[] { I("chicken thigh"), I("peanut butter"), I("button mushrooms") },
            ["Warnings"] = Warnings(),
        });

        var rows = root.QuerySelectorAll("li.ing");
        Assert.Empty(rows[0].QuerySelectorAll(".chip"));
        var danger = rows[1].QuerySelector(".chip.chip--danger")!;
        Assert.Equal("Peanuts", danger.TextContent.Trim());
        Assert.NotNull(danger.QuerySelector("svg"));
        var dislike = rows[2].QuerySelector(".chip")!;
        Assert.Equal("Mushrooms", dislike.TextContent.Trim());
        Assert.False(dislike.ClassList.Contains("chip--danger"));
    }
}
