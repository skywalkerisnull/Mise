using Mise.Contracts.Pantry.V1;
using Mise.Contracts.Plans.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Ui;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Web;

public class ShelfModelTests
{
    private static readonly DateOnly Monday = new(2026, 12, 21);

    private static readonly FreezerBatch Korma = new() { Id = "korma", Name = "Chicken korma", Portions = 3, FrozenOn = "2026-08-15", Stale = true };
    private static readonly FreezerBatch Soup = new() { Id = "soup", Name = "Beef and barley soup", Portions = 5, FrozenOn = "2026-10-03" };
    private static readonly TakeawayPlace Rossos = new() { Id = "rossos", Name = "Rosso's Pizza", OrderCount = 6, Note = "Two large, one garlic bread" };
    private static readonly TakeawayPlace Thai = new() { Id = "thai", Name = "Thai Orchid", OrderCount = 4 };

    private static ShelfModel Build(string? query = null, IReadOnlyList<MealEntry>? recent = null, IReadOnlyList<PantryItem>? garden = null,
        IReadOnlyList<RecipeMatch>? matches = null, IReadOnlyList<Recipe>? search = null) =>
        Shelf.Build(query, Monday, [Korma, Soup], recent ?? [], garden ?? [], matches ?? [], [Thai, Rossos], search ?? []);

    [Fact]
    public void Use_soon_lists_stale_freezer_batches_and_recent_meals_that_could_be_leftovers()
    {
        var week = Week();
        var roast = week.Entries.Single(e => e.Id == "roast");
        roast.Leftovers.Clear(); // Sunday's roast with no leftovers planned yet
        var fed = Entry("fed", "2026-12-19", "Lamb shoulder", MealKind.Recipe);
        fed.Leftovers.Add(new LeftoversUse { EntryId = "x", Date = "2026-12-20", Servings = 4 });
        var old = Entry("old", "2026-12-17", "Four days ago", MealKind.Recipe);
        var option = Entry("option", "2026-12-20", "Just an option", MealKind.Recipe, MealEntryStatus.Candidate);
        var recent = week.Entries.Concat([fed, old, option]).ToList();

        var shelf = Build(recent: recent);

        Assert.Equal(["f:korma", "l:roast"], shelf.UseSoon.Select(i => i.Pick));
        var korma = shelf.UseSoon[0];
        Assert.Equal(("Chicken korma", "3 portions · 4 months old", KindTone.Freezer, IconName.Freezer), (korma.Title, korma.Sub, korma.Kind, korma.Icon));
        var leftovers = shelf.UseSoon[1];
        Assert.Equal(("Rolled rib eye roast leftovers", "From Sunday · until Wednesday", KindTone.Leftovers, IconName.Leftovers),
            (leftovers.Title, leftovers.Sub, leftovers.Kind, leftovers.Icon));
    }

    [Fact]
    public void Garden_heading_names_the_in_season_items()
    {
        PantryItem[] garden =
        [
            new() { Name = "Zucchini", Location = PantryLocation.Garden, InSeason = true },
            new() { Name = "Basil", Location = PantryLocation.Garden, InSeason = true },
            new() { Name = "Tomato", Location = PantryLocation.Garden, InSeason = false },
            new() { Name = "Rice", Location = PantryLocation.Pantry },
        ];
        RecipeMatch[] matches =
        [
            new() { RecipeId = "slice", Title = "Zucchini slice" },
            new() { RecipeId = "fritters", Title = "Zucchini fritters", Missing = { "egg" } },
            new() { RecipeId = "pesto", Title = "Pesto pasta", Missing = { "pine nuts", "parmesan" } },
            new() { RecipeId = "a", Title = "A" },
            new() { RecipeId = "b", Title = "B" },
        ];

        var shelf = Build(garden: garden, matches: matches);

        Assert.Equal("From the garden: zucchini, basil", shelf.GardenHeading);
        Assert.Equal(["r:slice", "r:fritters", "r:pesto", "r:a"], shelf.Garden.Select(i => i.Pick));
        Assert.Equal(["Have everything", "Missing 1 ingredient", "Missing 2 ingredients", "Have everything"], shelf.Garden.Select(i => i.Sub));
        Assert.All(shelf.Garden, i => Assert.Equal(KindTone.Recipe, i.Kind));

        Assert.Null(Build().GardenHeading);
        Assert.Empty(Build().Garden);

        Assert.Equal(["t:rossos", "t:thai"], shelf.Places.Select(p => p.Pick));
        Assert.Equal(["Ordered 6 times", "Ordered 4 times"], shelf.Places.Select(p => p.Sub));
        Assert.Equal("Two large, one garlic bread", shelf.Places[0].Note);
    }

    [Fact]
    public void Searching_filters_recipes_places_and_batches()
    {
        Recipe[] recipes = [new() { Id = "pie", Title = "Pie", Servings = 6 }, new() { Id = "tagged", Title = "Tagged with pi but not named", Servings = 2 }, new() { Id = "roast", Title = "Roast", Servings = 4 }];
        var shelf = Build("pi", recent: Week().Entries.ToList(), search: recipes);

        Assert.Equal("pi", shelf.Query);
        Assert.Equal(["r:pie", "r:tagged", "t:rossos"], shelf.SearchResults.Select(i => i.Pick));
        Assert.Equal("Serves 6", shelf.SearchResults[0].Sub);
        Assert.Empty(shelf.UseSoon);
        Assert.Empty(shelf.Garden);
        Assert.Empty(shelf.Places);

        var korma = Build("KORMA").SearchResults.Single();
        Assert.Equal(("f:korma", "3 portions left", KindTone.Freezer), (korma.Pick, korma.Sub, korma.Kind));

        Assert.Equal(12, Shelf.Build("x", Monday, [], [], [], [], [],
            Enumerable.Range(1, 20).Select(i => new Recipe { Id = $"r{i}", Title = $"Box {i}" }).ToList()).SearchResults.Count);
        Assert.Empty(Build("   ").SearchResults);
        Assert.Null(Build("   ").Query);
    }
}
