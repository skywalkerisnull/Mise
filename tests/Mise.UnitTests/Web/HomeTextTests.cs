using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;


namespace Mise.UnitTests.Web;

/// <summary>Who's home copy, with the sample household (Mum, Dad, Ella ¾, Sam ½) and Ella at Nan's for Friday dinner.</summary>
public class HomeTextTests
{
    private static readonly DateOnly Friday = new(2026, 12, 25);

    private static Person[] People() => PeopleTextTests.Household();

    internal static Absence Out(string personId, string name, MealSlot slot = MealSlot.Dinner, string note = "", string date = "2026-12-25") =>
        new() { PersonId = personId, PersonName = name, Date = date, Slot = slot, Note = note };

    private static readonly Absence EllaAtNans = Out("ella", "Ella", note: "At Nan's");

    [Fact]
    public void Nobody_out_has_no_home_line() =>
        Assert.Null(HomeText.HomeLine(People(), [Out("ella", "Ella", MealSlot.Lunch)], Friday, MealSlot.Dinner));

    [Fact]
    public void One_person_out_with_a_note_is_named_with_it() =>
        Assert.Equal("3 of 4 home · Ella at Nan's", HomeText.HomeLine(People(), [EllaAtNans], Friday, MealSlot.Dinner));

    [Fact]
    public void One_person_out_without_a_note_is_out() =>
        Assert.Equal("3 of 4 home · Ella's out", HomeText.HomeLine(People(), [Out("ella", "Ella")], Friday, MealSlot.Dinner));

    [Fact]
    public void Two_people_out_are_out_together() =>
        Assert.Equal("2 of 4 home · Ella and Sam are out",
            HomeText.HomeLine(People(), [EllaAtNans, Out("sam", "Sam")], Friday, MealSlot.Dinner));

    [Fact]
    public void Other_days_and_people_no_longer_here_do_not_count() =>
        Assert.Null(HomeText.HomeLine(People(), [Out("ella", "Ella", date: "2026-12-24"), Out("gone", "Gone")], Friday, MealSlot.Dinner));

    [Fact]
    public void The_board_says_who_is_out_and_where()
    {
        Assert.Equal("Ella out, at Nan's", HomeText.BoardOut(EllaAtNans));
        Assert.Equal("Ella out", HomeText.BoardOut(Out("ella", "Ella")));
    }

    [Fact]
    public void Portions_line_adds_up_who_is_home()
    {
        var home = People().Where(p => p.Name != "Ella").ToList();
        Assert.Equal("Mum, Dad and Sam: 2½ portions, rounded up to 3.", HomeText.PortionsLine(home));
        Assert.Equal("Mum, Dad and Ella: 2¾ portions, rounded up to 3.", HomeText.PortionsLine(People().Where(p => p.Name != "Sam").ToList()));
        Assert.Equal("Mum and Dad: 2 portions.", HomeText.PortionsLine(People().Take(2).ToList()));
        Assert.Equal("Mum: 1 portion.", HomeText.PortionsLine(People().Take(1).ToList()));
        Assert.Equal("Nobody's home.", HomeText.PortionsLine([]));
    }

    [Fact]
    public void Other_slots_hint_says_everyone_is_home()
    {
        Assert.Equal("Breakfast and lunch: everyone's home.", HomeText.OtherSlotsHint(People(), [EllaAtNans], Friday, MealSlot.Dinner));
        Assert.Equal("Lunch and dinner: everyone's home.", HomeText.OtherSlotsHint(People(), [], Friday, MealSlot.Breakfast));
    }

    [Fact]
    public void Other_slots_hint_names_who_is_out()
    {
        Assert.Equal("Breakfast: Sam's out.",
            HomeText.OtherSlotsHint(People(), [EllaAtNans, Out("sam", "Sam", MealSlot.Breakfast)], Friday, MealSlot.Dinner));
        Assert.Equal("Breakfast: Ella and Sam are out. Lunch: Sam's out.",
            HomeText.OtherSlotsHint(People(),
                [Out("ella", "Ella", MealSlot.Breakfast), Out("sam", "Sam", MealSlot.Breakfast), Out("sam", "Sam", MealSlot.Lunch)], Friday, MealSlot.Dinner));
    }

    [Fact]
    public void Mark_out_button_names_who_and_which_meals()
    {
        Assert.Equal("Mark Ella out for dinner", HomeText.MarkOutButton(["Ella"], [MealSlot.Dinner]));
        Assert.Equal("Mark Ella and Sam out for lunch and dinner", HomeText.MarkOutButton(["Ella", "Sam"], [MealSlot.Lunch, MealSlot.Dinner]));
        Assert.Equal("Mark Mum, Ella and Sam out for breakfast, lunch and dinner",
            HomeText.MarkOutButton(["Mum", "Ella", "Sam"], [MealSlot.Breakfast, MealSlot.Lunch, MealSlot.Dinner]));
        Assert.Equal("Everyone's home", HomeText.MarkOutButton([], [MealSlot.Dinner]));
    }

    [Fact]
    public void Toggle_labels_say_what_pressing_does()
    {
        var people = People();
        Assert.Equal("Ella, out for dinner at Nan's. Mark home", HomeText.ToggleLabel(people[2], EllaAtNans, MealSlot.Dinner));
        Assert.Equal("Ella, out for dinner. Mark home", HomeText.ToggleLabel(people[2], Out("ella", "Ella"), MealSlot.Dinner));
        Assert.Equal("Mum, home for dinner. Mark out", HomeText.ToggleLabel(people[0], null, MealSlot.Dinner));
        Assert.Equal("Out, at Nan's", HomeText.ToggleSub(EllaAtNans));
        Assert.Equal("Out", HomeText.ToggleSub(Out("ella", "Ella")));
        Assert.Equal("Home", HomeText.ToggleSub(null));
    }

    [Fact]
    public void Serves_alert_follows_who_is_home()
    {
        var home = People().Where(p => p.Name != "Ella").ToList();
        Assert.Equal("Friday dinner: 3 home, so it serves 3 and the shopping list buys for 3. If a meal is already planned, its servings change too.",
            HomeText.ServesAlert(Friday, MealSlot.Dinner, home));
        Assert.Equal("Friday lunch: nobody's home, so nothing is bought for it.", HomeText.ServesAlert(Friday, MealSlot.Lunch, []));
    }

    [Fact]
    public void Board_label_reads_the_whole_cell()
    {
        Assert.Equal("Who's home Friday dinner: 3 of 4. Ella is out, at Nan's. Change",
            HomeText.BoardLabel(People(), [EllaAtNans], Friday, MealSlot.Dinner));
        Assert.Equal("Who's home Friday dinner: 2 of 4. Ella is out, at Nan's. Sam is out. Change",
            HomeText.BoardLabel(People(), [EllaAtNans, Out("sam", "Sam")], Friday, MealSlot.Dinner));
    }

    [Fact]
    public void Mark_out_rows_show_home_or_out_and_the_portion()
    {
        var people = People();
        Assert.Equal("Home · portion 1", HomeText.RowSub(people[0], false));
        Assert.Equal("Out · portion ¾", HomeText.RowSub(people[2], true));
    }
}
