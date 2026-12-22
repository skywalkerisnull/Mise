using Mise.Contracts.Pantry.V1;
using Mise.Server.Web.Components.Partials;

namespace Mise.UnitTests.Ui;

public class PantryListComponentTests
{
    [Fact]
    public async Task Frozen_ingredients_get_their_own_section_after_the_fridge_and_before_the_garden()
    {
        // The API lists by location number, so the freezer (4) comes after the garden (3).
        IReadOnlyList<PantryItem> items =
        [
            new() { Id = "1", Name = "Rice", Location = PantryLocation.Pantry },
            new() { Id = "2", Name = "Milk", Location = PantryLocation.Fridge },
            new() { Id = "3", Name = "Basil", Location = PantryLocation.Garden, InSeason = true },
            new() { Id = "4", Name = "Frozen peas", Location = PantryLocation.Freezer },
        ];
        var root = await UiRenderer.RenderAsync<PantryList>(new Dictionary<string, object?> { ["Items"] = items });

        var titles = root.QuerySelectorAll("h2.section-title").Select(h => h.TextContent.Split('(')[0].Trim()).ToList();
        Assert.Equal(["Pantry", "Fridge", "Freezer", "Garden"], titles);
        var peas = root.QuerySelectorAll(".pantry-item").Single(li => li.TextContent.Contains("Frozen peas"));
        Assert.Empty(peas.QuerySelectorAll("[role=switch]")); // no "in season" for the freezer
        Assert.Equal("Freezer", PantryList.Where(PantryLocation.Freezer));
    }
}
