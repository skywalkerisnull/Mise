using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

/// <summary>Who's eating copy and defaults, with the sample household (Mum, Dad, Ella ¾, Sam ½).</summary>
public class EatersTextTests
{
    private static readonly DateOnly Friday = new(2026, 12, 25);

    private static Person[] People() => PeopleTextTests.Household();

    private static Person[] Named(params string[] ids) => People().Where(p => ids.Contains(p.Id)).ToArray();

    [Fact]
    public void Everyone_home_eating_says_so() =>
        Assert.Equal("Everyone's eating", EatersText.Line(People(), People()));

    [Fact]
    public void Some_eating_are_named() =>
        Assert.Equal("Mum, Dad and Sam", EatersText.Line(Named("mum", "dad", "sam"), People()));

    [Fact]
    public void Nobody_eating() =>
        Assert.Equal(("Nobody's home", "Nobody's eating"), (EatersText.Line([], []), EatersText.Line([], People())));

    [Fact]
    public void A_meal_with_nobody_named_and_nobody_defaulted_is_no_one_yet() =>
        Assert.Equal(("No one yet", "Nobody's home"), (EatersText.Line([], People(), noneNamed: true), EatersText.Line([], [], noneNamed: true)));

    [Fact]
    public void A_stacked_meal_names_its_eaters()
    {
        Assert.Equal("Pasta · Ella, Sam", EatersText.StackLine("Pasta", Named("ella", "sam")));
        Assert.Equal("Curry · Mum, Dad", EatersText.StackLine("Curry", Named("mum", "dad")));
        Assert.Equal("Curry · No one yet", EatersText.StackLine("Curry", []));
    }

    [Fact]
    public void Eating_ids_become_people_in_household_order()
    {
        var entry = new MealEntry();
        entry.EatingIds.Add("sam");
        entry.EatingIds.Add("mum");
        entry.EatingIds.Add("gone");
        Assert.Equal(["Mum", "Sam"], Eaters.Of(entry, People()).Select(p => p.Name));
    }

    [Fact]
    public void Defaults_are_everyone_home_not_named_on_another_planned_meal()
    {
        var curry = new MealEntry { Id = "curry", Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Planned };
        curry.EaterIds.Add("mum");
        curry.EaterIds.Add("dad");
        var vote = new MealEntry { Id = "vote", Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Candidate };
        vote.EaterIds.Add("ella");
        var lunch = new MealEntry { Id = "lunch", Date = "2026-12-25", Slot = MealSlot.Lunch, Status = MealEntryStatus.Planned };
        lunch.EaterIds.Add("sam");
        var away = new[] { HomeTextTests.Out("sam", "Sam") };

        Assert.Equal(["mum", "dad", "ella", "sam"], Eaters.Defaults(People(), [], [], Friday, MealSlot.Dinner));
        Assert.Equal(["ella", "sam"], Eaters.Defaults(People(), [], [curry, vote, lunch], Friday, MealSlot.Dinner));
        Assert.Equal(["ella"], Eaters.Defaults(People(), away, [curry, vote, lunch], Friday, MealSlot.Dinner));
        // The meal being changed doesn't take people off itself.
        Assert.Equal(["mum", "dad", "ella", "sam"], Eaters.Defaults(People(), [], [curry], Friday, MealSlot.Dinner, except: "curry"));
    }

    [Fact]
    public void Only_the_first_planned_meal_without_named_eaters_defaults_to_the_rest()
    {
        var pasta = new MealEntry { Id = "pasta", Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Planned };
        var curry = new MealEntry { Id = "curry", Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Planned };
        var named = new MealEntry { Id = "named", Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Planned };
        named.EaterIds.Add("sam");

        // Pasta, first and with nobody named, takes everyone not on another meal; curry, after it, defaults to nobody.
        Assert.Equal(["mum", "dad", "ella"], Eaters.Defaults(People(), [], [pasta, curry, named], Friday, MealSlot.Dinner, except: "pasta"));
        Assert.Empty(Eaters.Defaults(People(), [], [pasta, curry, named], Friday, MealSlot.Dinner, except: "curry"));
        // A new meal joins the end of the slot.
        Assert.Empty(Eaters.Defaults(People(), [], [pasta], Friday, MealSlot.Dinner));
        Assert.Equal(["mum", "dad", "ella"], Eaters.Defaults(People(), [], [named], Friday, MealSlot.Dinner));
    }

    [Fact]
    public void Posted_eaters_are_sent_empty_when_they_are_the_default()
    {
        Assert.Empty(Eaters.ToSend(["dad", "mum"], "mum,dad"));
        Assert.Equal(["mum"], Eaters.ToSend(["mum", "mum"], "mum,dad"));
        Assert.Equal(["mum", "dad"], Eaters.ToSend(["mum", "dad"], null));
        Assert.Empty(Eaters.ToSend([], ""));
    }
}
