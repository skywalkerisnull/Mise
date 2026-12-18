using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

public class ShoppingSourcesTests
{
    private static readonly DateOnly Week = new(2026, 12, 19);
    private static readonly DateOnly NextWeek = Week.AddDays(7);

    private static ShoppingCandidate Recipe(int servings, int extra = 0, MealEntryStatus status = MealEntryStatus.Planned, DateOnly? week = null) =>
        new(Guid.NewGuid(), MealKind.Recipe, status, week ?? Week, null, servings, extra);

    private static ShoppingCandidate Leftovers(Guid of, int servings, MealEntryStatus status = MealEntryStatus.Planned, DateOnly? week = null) =>
        new(Guid.NewGuid(), MealKind.Leftovers, status, week ?? Week, of, servings, 0);

    [Fact]
    public void Planned_leftovers_add_their_servings_to_the_source()
    {
        var roast = Recipe(6);
        var leftovers = Leftovers(roast.Id, 4);

        var result = ShoppingSources.ServingsToBuy(Week, [roast, leftovers]);

        Assert.Equal(new Dictionary<Guid, int> { [roast.Id] = 10 }, result);
    }

    [Fact]
    public void Extra_to_freeze_is_bought_for()
    {
        var bolognese = Recipe(5, extra: 4);

        Assert.Equal(9, ShoppingSources.ServingsToBuy(Week, [bolognese])[bolognese.Id]);
    }

    [Fact]
    public void Candidate_leftovers_add_nothing()
    {
        var roast = Recipe(6);

        var result = ShoppingSources.ServingsToBuy(Week, [roast, Leftovers(roast.Id, 4, MealEntryStatus.Candidate)]);

        Assert.Equal(6, result[roast.Id]);
    }

    [Fact]
    public void Only_planned_recipes_in_the_shopping_week_are_bought()
    {
        var kept = Recipe(4);
        var candidate = Recipe(4, status: MealEntryStatus.Candidate);
        var skipped = Recipe(4, status: (MealEntryStatus)3);
        var freezer = new ShoppingCandidate(Guid.NewGuid(), MealKind.Freezer, MealEntryStatus.Planned, Week, null, 4, 0);
        var takeaway = new ShoppingCandidate(Guid.NewGuid(), MealKind.Takeaway, MealEntryStatus.Planned, Week, null, 4, 0);
        var otherWeek = Recipe(4, week: NextWeek);
        var leftovers = Leftovers(kept.Id, 2);

        var result = ShoppingSources.ServingsToBuy(Week, [kept, candidate, skipped, freezer, takeaway, otherWeek, leftovers]);

        Assert.Equal([kept.Id], result.Keys);
        Assert.Equal(6, result[kept.Id]);
    }

    [Fact]
    public void Leftovers_in_the_next_week_still_count_for_the_source()
    {
        var roast = Recipe(6);

        var result = ShoppingSources.ServingsToBuy(Week, [roast, Leftovers(roast.Id, 4, week: NextWeek)]);

        Assert.Equal(10, result[roast.Id]);
    }

    [Fact]
    public void Skipped_leftovers_add_nothing()
    {
        var roast = Recipe(6);

        var result = ShoppingSources.ServingsToBuy(Week, [roast, Leftovers(roast.Id, 4, (MealEntryStatus)3)]);

        Assert.Equal(6, result[roast.Id]);
    }
}
