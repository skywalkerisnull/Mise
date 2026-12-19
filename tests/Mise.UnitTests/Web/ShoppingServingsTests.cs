using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using static Mise.UnitTests.Web.PlanSamples;

namespace Mise.UnitTests.Web;

/// <summary>What the shopping page sends for a meal's servings and extra to freeze.</summary>
public class ShoppingServingsTests
{
    private static MealEntry Curry(int needed, int extra = 0, bool freezerCook = false)
    {
        var entry = Entry("a", "2026-12-21", "Beef curry", MealKind.Recipe, servings: needed);
        entry.ServingsNeeded = needed;
        entry.ExtraToFreeze = extra;
        entry.FreezerCook = freezerCook;
        return entry;
    }

    [Theory]
    [InlineData("6", 6)]
    [InlineData(" 2 ", 2)]
    [InlineData("4", 0)] // what who's eating works out to: keep following it, never an override
    [InlineData("", 0)]
    [InlineData(null, 0)]
    [InlineData("abc", 0)]
    [InlineData("0", 0)]
    [InlineData("250", 100)]
    public void Typed_servings_are_an_override_only_when_they_differ_from_whos_eating(string? typed, int sent) =>
        Assert.Equal(sent, ShoppingServings.Typed(Curry(needed: 4), typed));

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(4, 1, 5)]
    [InlineData(1, -1, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(100, 1, 100)]
    public void Extra_for_the_freezer_steps_within_0_and_100(int extra, int delta, int sent) =>
        Assert.Equal(sent, ShoppingServings.Freezer(Curry(4, extra), delta));

    [Fact]
    public void A_freezer_cook_keeps_at_least_one_portion() =>
        Assert.Equal(1, ShoppingServings.Freezer(Curry(0, 1, freezerCook: true), -1));
}
