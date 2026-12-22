using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web.Components.Pages;
using Mise.Server.Web.Components.Partials;
using Mise.Server.Web.Components.Ui;

namespace Mise.UnitTests.Ui;

/// <summary>Where things sit on the More, Freezer and Pantry pages.</summary>
public class PageLayoutComponentTests
{
    private static async Task<string> IconMarkupAsync(IconName name) =>
        (await UiRenderer.RenderAsync<Icon>(new Dictionary<string, object?> { ["Name"] = name })).QuerySelector("svg")!.InnerHtml;

    [Fact]
    public async Task More_lists_notifications_with_the_rest_under_a_bell()
    {
        var root = await UiRenderer.RenderAsync<More>();

        var lists = root.QuerySelectorAll("section.list").ToList();
        var household = Assert.Single(lists);
        var rows = household.QuerySelectorAll("a.row").ToList();
        var notifications = rows.Single(r => r.GetAttribute("href") == "/notifications");
        Assert.Equal("/notifications", rows[^1].GetAttribute("href"));
        var bell = await IconMarkupAsync(IconName.Bell);
        Assert.Equal(bell, notifications.QuerySelector(".mag svg")!.InnerHtml);
        Assert.NotEqual(await IconMarkupAsync(IconName.Timer), bell);
    }

    [Fact]
    public async Task A_freezer_batchs_edit_sits_with_its_text()
    {
        IReadOnlyList<FreezerBatch> batches = [new() { Id = "b1", Name = "Pumpkin soup", Portions = 6, FrozenOn = "2026-12-06" }];
        var root = await UiRenderer.RenderAsync<FreezerList>(new Dictionary<string, object?> { ["Batches"] = batches, ["IsParent"] = true },
            services => services
                .AddSingleton(TimeProvider.System)
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build()));

        var edit = root.QuerySelector(".freezer-item details.freezer-item__edit")!;
        Assert.NotNull(edit.Closest(".row__body"));
    }

    [Fact]
    public async Task Fridge_items_have_their_own_icon()
    {
        IReadOnlyList<Mise.Contracts.Pantry.V1.PantryItem> items =
        [
            new() { Id = "1", Name = "Rice", Location = Mise.Contracts.Pantry.V1.PantryLocation.Pantry },
            new() { Id = "2", Name = "Milk", Location = Mise.Contracts.Pantry.V1.PantryLocation.Fridge },
        ];
        var root = await UiRenderer.RenderAsync<PantryList>(new Dictionary<string, object?> { ["Items"] = items });

        var icon = (string name) => root.QuerySelectorAll(".pantry-item").Single(li => li.TextContent.Contains(name)).QuerySelector(".mag svg")!.InnerHtml;
        Assert.Equal(await IconMarkupAsync(IconName.Pantry), icon("Rice"));
        Assert.Equal(await IconMarkupAsync(IconName.Fridge), icon("Milk"));
    }

    [Fact]
    public async Task Ready_to_pick_is_offered_only_for_the_garden()
    {
        var root = await UiRenderer.RenderAsync<PantryAddForm>();

        var form = root.QuerySelector("form.pantry-add[action='/pantry']")!;
        // Shown by mise.css only while "Where" is Garden (no script needed); the server ignores it for anywhere else.
        var season = form.QuerySelector(".pantry-add__season")!;
        Assert.NotNull(season.QuerySelector("input[type=checkbox][name=inSeason]"));
        Assert.Equal("3", form.QuerySelectorAll("select[name=location] option").Single(o => o.TextContent == "Garden").GetAttribute("value"));
    }
}
