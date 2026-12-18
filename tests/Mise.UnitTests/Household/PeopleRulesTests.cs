using Mise.Contracts.Household.V1;
using Mise.Server.Household;

namespace Mise.UnitTests.Household;

public class PeopleRulesTests
{
    private static Person Valid(Action<Person>? change = null)
    {
        var person = new Person { Name = "Ella", Role = HouseholdRole.Child, Portion = 0.75 };
        change?.Invoke(person);
        return person;
    }

    [Fact]
    public void A_valid_person_has_no_errors() => Assert.Empty(PeopleRules.Validate(Valid()));

    [Fact]
    public void A_person_needs_a_name_of_at_most_40()
    {
        Assert.Equal("Give the person a name.", PeopleRules.Validate(Valid(p => p.Name = "  "))["name"]);
        Assert.Equal("Keep the name to 40 characters.", PeopleRules.Validate(Valid(p => p.Name = new string('a', 41)))["name"]);
        Assert.Empty(PeopleRules.Validate(Valid(p => p.Name = new string('a', 40))));
    }

    [Fact]
    public void A_person_needs_a_role() =>
        Assert.Equal("Choose parent or child.", PeopleRules.Validate(Valid(p => p.Role = HouseholdRole.Unspecified))["role"]);

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(0.75, true)]
    [InlineData(1, true)]
    [InlineData(1.5, true)]
    [InlineData(0.6, false)]
    [InlineData(2, false)]
    public void Portions_are_a_half_three_quarters_one_or_one_and_a_half(double portion, bool ok)
    {
        var errors = PeopleRules.Validate(Valid(p => p.Portion = portion));

        Assert.Equal(ok, !errors.ContainsKey("portion"));
        if (!ok) Assert.Equal("Choose a portion: ½, ¾, 1 or 1½.", errors["portion"]);
    }

    [Fact]
    public void Foods_are_trimmed_and_deduplicated_ignoring_case() =>
        Assert.Equal(["Peanuts", "sesame seeds"], PeopleRules.CleanFoods([" Peanuts ", "peanuts", "", "sesame  seeds"]));

    [Fact]
    public void Foods_are_capped()
    {
        Assert.Equal("Keep each one to 40 characters.", PeopleRules.Validate(Valid(p => p.Allergies.Add(new string('a', 41))))["allergies"]);
        Assert.Equal("That's a lot: keep it to 20.",
            PeopleRules.Validate(Valid(p => p.Dislikes.AddRange(Enumerable.Range(1, 21).Select(i => $"food {i}"))))["dislikes"]);
        Assert.Empty(PeopleRules.Validate(Valid(p => p.Dislikes.AddRange(Enumerable.Range(1, 20).Select(i => $"food {i}")))));
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(9, true)]
    [InlineData(120, true)]
    [InlineData(121, false)]
    public void Ages_are_0_to_120(int age, bool ok)
    {
        var errors = PeopleRules.Validate(Valid(p => p.Age = age));

        Assert.Equal(ok, !errors.ContainsKey("age"));
        if (!ok) Assert.Equal("Give an age from 0 to 120, or leave it blank.", errors["age"]);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void Colours_are_1_to_5_or_0_for_the_default(int colour, bool ok) =>
        Assert.Equal(ok, !PeopleRules.Validate(Valid(p => p.AvatarColour = colour)).ContainsKey("avatar_colour"));

    [Fact]
    public void New_people_get_the_least_used_colour()
    {
        Assert.Equal(2, PeopleRules.NextColour([1, 2, 3, 4, 5, 1]));
        Assert.Equal(1, PeopleRules.NextColour([]));
        Assert.Equal(3, PeopleRules.NextColour([1, 2]));
    }

    [Fact]
    public void Parents_default_to_a_full_portion_children_to_three_quarters()
    {
        Assert.Equal(1m, PeopleRules.DefaultPortion(HouseholdRole.Parent));
        Assert.Equal(0.75m, PeopleRules.DefaultPortion(HouseholdRole.Child));
    }

    [Fact]
    public void Name_keys_ignore_case_and_spacing() => Assert.Equal("ella mae", PeopleRules.NameKey("  Ella   MAE "));
}
