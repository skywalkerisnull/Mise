using Mise.Contracts.Household.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class PeopleTextTests
{
    internal static Person P(string name, HouseholdRole role, double portion, int age = 0) =>
        new() { Id = name.ToLowerInvariant(), Name = name, Role = role, Portion = portion, Age = age };

    /// <summary>The sample household (SCREENS-SPEC): 3¼ portions, so recipes cook for 4.</summary>
    internal static Person[] Household() =>
    [
        P("Mum", HouseholdRole.Parent, 1),
        P("Dad", HouseholdRole.Parent, 1),
        P("Ella", HouseholdRole.Child, 0.75, 9),
        P("Sam", HouseholdRole.Child, 0.5, 6),
    ];

    [Theory]
    [InlineData(0.5, "½")]
    [InlineData(0.75, "¾")]
    [InlineData(1, "1")]
    [InlineData(1.5, "1½")]
    [InlineData(3.25, "3¼")]
    [InlineData(2.5, "2½")]
    [InlineData(4, "4")]
    public void Portions_use_fraction_glyphs(double portion, string text) => Assert.Equal(text, PeopleText.Portion(portion));

    [Fact]
    public void Row_subs_name_the_role_age_and_portion()
    {
        Assert.Equal("Parent, full portion", PeopleText.RowSub(P("Mum", HouseholdRole.Parent, 1)));
        Assert.Equal("Child, 9, ¾ portion", PeopleText.RowSub(P("Ella", HouseholdRole.Child, 0.75, 9)));
        Assert.Equal("Parent, 1½ portions", PeopleText.RowSub(P("Dad", HouseholdRole.Parent, 1.5)));
        Assert.Equal("Child, ½ portion", PeopleText.RowSub(P("Sam", HouseholdRole.Child, 0.5)));
    }

    [Fact]
    public void The_summary_adds_up_the_portions()
    {
        Assert.Equal("Add who eats here and Mise works out how much to cook.", PeopleText.Summary([]));
        Assert.Equal("Just one of us: 1 portion, so recipes cook for 1.", PeopleText.Summary([P("Mum", HouseholdRole.Parent, 1)]));
        Assert.Equal("Just one of us: 1½ portions, so recipes cook for 2.", PeopleText.Summary([P("Dad", HouseholdRole.Parent, 1.5)]));
        Assert.Equal("All four of us is 3¼ portions, so recipes cook for 4.", PeopleText.Summary(Household()));
        var twelve = Enumerable.Range(1, 12).Select(i => P($"P{i}", HouseholdRole.Parent, 1)).ToList();
        Assert.Equal("All 12 of us is 12 portions, so recipes cook for 12.", PeopleText.Summary(twelve));
    }

    [Theory]
    [InlineData(0.5, "About half an adult serve.")]
    [InlineData(0.75, "About three-quarters of an adult serve.")]
    [InlineData(1, "An adult serve.")]
    [InlineData(1.5, "One and a half adult serves.")]
    public void Portion_hints(double portion, string text) => Assert.Equal(text, PeopleText.PortionHint(portion));

    [Fact]
    public void Chips_say_what_the_food_is()
    {
        Assert.Equal("Allergic to peanuts", PeopleText.AllergyChip("peanuts"));
        Assert.Equal("Doesn't like mushrooms", PeopleText.DislikeChip("mushrooms"));
    }
}
