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

    private static Absence ValidAbsence(Action<Absence>? change = null)
    {
        var absence = new Absence { PersonId = Guid.NewGuid().ToString(), Date = "2026-12-25", Slot = Mise.Contracts.Plans.V1.MealSlot.Dinner, Note = "At Nan's" };
        change?.Invoke(absence);
        return absence;
    }

    [Fact]
    public void Absence_notes_are_capped_at_80()
    {
        Assert.Empty(PeopleRules.ValidateAbsence(ValidAbsence()));
        Assert.Empty(PeopleRules.ValidateAbsence(ValidAbsence(a => a.Note = new string('a', 80))));
        Assert.Equal("Keep the note to 80 characters.", PeopleRules.ValidateAbsence(ValidAbsence(a => a.Note = new string('a', 81)))["note"]);
    }

    [Fact]
    public void An_absence_needs_a_person_a_date_and_a_slot()
    {
        var errors = PeopleRules.ValidateAbsence(new Absence { PersonId = "nobody", Date = "25/12/2026" });
        Assert.Equal("That person isn't in the household.", errors["person_id"]);
        Assert.Equal("Give the date as YYYY-MM-DD.", errors["date"]);
        Assert.Equal("Choose breakfast, lunch, snacks, dinner or supper.", errors["slot"]);
    }

    [Fact]
    public void Absence_ranges_are_at_most_62_days()
    {
        var start = new DateOnly(2026, 12, 19);
        Assert.Null(PeopleRules.ValidateRange(start, start));
        Assert.Null(PeopleRules.ValidateRange(start, start.AddDays(61)));
        Assert.Equal("Give a range of at most 62 days.", PeopleRules.ValidateRange(start, start.AddDays(62)));
        Assert.Equal("End the range on or after its start.", PeopleRules.ValidateRange(start, start.AddDays(-1)));
    }

    [Fact]
    public void An_age_goes_up_with_the_years()
    {
        var born = PeopleRules.BirthYear(9, 2026);

        Assert.Equal((short)2017, born);
        Assert.Equal([9, 10, 14], new[] { 2026, 2027, 2031 }.Select(year => PeopleRules.Age(born, year)));
        Assert.Equal(born, PeopleRules.BirthYear(PeopleRules.Age(born, 2031), 2031)); // saving the form again changes nothing
        Assert.Equal((null, 0), (PeopleRules.BirthYear(0, 2026), PeopleRules.Age(null, 2026)));
        Assert.Equal(120, PeopleRules.Age(1900, 2026));
    }
}
