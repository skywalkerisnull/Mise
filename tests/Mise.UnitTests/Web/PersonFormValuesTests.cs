using Mise.Contracts.Household.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class PersonFormValuesTests
{
    [Fact]
    public void The_form_text_is_read_onto_the_person()
    {
        var person = new Person();
        PersonFormValues.Apply(person, " Ella ", "2", "0.75", "9", "peanuts, sesame seeds,, ", "mushrooms");
        Assert.Equal("Ella", person.Name);
        Assert.Equal(HouseholdRole.Child, person.Role);
        Assert.Equal(0.75, person.Portion);
        Assert.Equal(9, person.Age);
        Assert.Equal(["peanuts", "sesame seeds"], person.Allergies);
        Assert.Equal(["mushrooms"], person.Dislikes);
    }

    [Fact]
    public void Blank_or_odd_values_are_left_for_the_api_to_explain()
    {
        var person = new Person { Name = "Sam", Age = 6 };
        PersonFormValues.Apply(person, null, "3", "lots", "six", "", null);
        Assert.Equal("Sam", person.Name);
        Assert.Equal(HouseholdRole.Unspecified, person.Role);
        Assert.Equal(0, person.Portion);
        Assert.Equal(-1, person.Age);
        Assert.Empty(person.Allergies);

        PersonFormValues.Apply(person, null, null, null, " ", null, null);
        Assert.Equal(0, person.Age);
    }
}
