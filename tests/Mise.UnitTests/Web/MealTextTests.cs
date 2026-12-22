using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.Server.Web.Components.Ui;

namespace Mise.UnitTests.Web;

public class MealTextTests
{
    [Theory]
    [InlineData(0, "Not ordered yet")]
    [InlineData(1, "Ordered once")]
    [InlineData(2, "Ordered twice")]
    [InlineData(6, "Ordered 6 times")]
    public void Ordered_counts(int n, string text) => Assert.Equal(text, MealText.Ordered(n));

    [Fact]
    public void Recipe_detail_counts_leftovers_and_extra()
    {
        var roast = new MealEntry { Kind = MealKind.Recipe, Servings = 6 };
        roast.Leftovers.Add(new LeftoversUse { EntryId = "l1", Date = "2026-12-21", Servings = 4 });
        Assert.Equal("Recipe · serves 6 + 4 for Monday", MealText.Detail(roast));

        var bolognese = new MealEntry { Kind = MealKind.Recipe, Servings = 5, ExtraToFreeze = 4 };
        Assert.Equal("Recipe · serves 5, 4 extra to freeze", MealText.Detail(bolognese));

        var both = new MealEntry { Kind = MealKind.Recipe, Servings = 6, ExtraToFreeze = 2 };
        both.Leftovers.Add(new LeftoversUse { EntryId = "l2", Date = "2026-12-22", Servings = 2 });
        both.Leftovers.Add(new LeftoversUse { EntryId = "l1", Date = "2026-12-21", Servings = 3 });
        Assert.Equal("Recipe · serves 6 + 5 for Monday, 2 extra to freeze", MealText.Detail(both));
    }

    [Fact]
    public void Leftovers_freezer_and_takeaway_details()
    {
        Assert.Equal("Leftovers from Sunday", MealText.Detail(new MealEntry { Kind = MealKind.Leftovers, LeftoversSourceDate = "2026-12-20" }));
        Assert.Equal("Leftovers", MealText.Detail(new MealEntry { Kind = MealKind.Leftovers }));
        Assert.Equal("Freezer · frozen 3 October", MealText.Detail(new MealEntry { Kind = MealKind.Freezer, FrozenOn = "2026-10-03" }));
        Assert.Equal("Freezer", MealText.Detail(new MealEntry { Kind = MealKind.Freezer }));
        Assert.Equal("Takeaway · Two large, one garlic bread", MealText.Detail(new MealEntry { Kind = MealKind.Takeaway, Note = "Two large, one garlic bread" }));
        Assert.Equal("Takeaway", MealText.Detail(new MealEntry { Kind = MealKind.Takeaway }));
    }

    [Fact]
    public void A_freezer_meal_short_of_portions_says_how_many_for_how_many()
    {
        Assert.Equal("Freezer · 3 portions for 4",
            MealText.Detail(new MealEntry { Kind = MealKind.Freezer, FrozenOn = "2026-10-03", Servings = 3, ServingsNeeded = 4 }, people: 4));
        Assert.Equal("Freezer · 1 portion for 3", MealText.Detail(new MealEntry { Kind = MealKind.Freezer, Servings = 1, ServingsNeeded = 3 }, people: 4));
        Assert.Equal("Freezer · frozen 3 October",
            MealText.Detail(new MealEntry { Kind = MealKind.Freezer, FrozenOn = "2026-10-03", Servings = 4, ServingsNeeded = 4 }, people: 4));
    }

    [Fact]
    public void A_freezer_meal_says_which_part_is_frozen()
    {
        var ragu = new MealEntry { Kind = MealKind.Freezer, FrozenOn = "2026-10-03", FrozenPart = "Just the ragu, no pasta" };
        Assert.Equal("Freezer · Just the ragu, no pasta · frozen 3 October", MealText.Detail(ragu));
        ragu.Servings = 3;
        ragu.ServingsNeeded = 4;
        Assert.Equal("Freezer · 3 portions for 4 · Just the ragu, no pasta", MealText.Detail(ragu, people: 4));
    }

    [Fact]
    public void A_meal_nobody_is_home_for_says_so()
    {
        Assert.Equal("Recipe · nobody's home", MealText.Detail(new MealEntry { Kind = MealKind.Recipe, Servings = 0 }, people: 4));
        Assert.Equal("Takeaway · nobody's home", MealText.Detail(new MealEntry { Kind = MealKind.Takeaway, Note = "Two large" }, people: 4));
        Assert.Equal("Freezer · nobody's home", MealText.Detail(new MealEntry { Kind = MealKind.Freezer, FrozenOn = "2026-10-03" }, people: 4));
        // With nobody in the household yet, 0 is just an old entry's servings.
        Assert.Equal("Takeaway", MealText.Detail(new MealEntry { Kind = MealKind.Takeaway }));
    }

    [Fact]
    public void Every_kind_has_a_word_icon_and_tone()
    {
        Assert.Equal(("Recipe", IconName.Recipe, KindTone.Recipe), (MealText.Word(MealKind.Recipe), MealText.Icon(MealKind.Recipe), MealText.Tone(MealKind.Recipe)));
        Assert.Equal(("Freezer", IconName.Freezer, KindTone.Freezer), (MealText.Word(MealKind.Freezer), MealText.Icon(MealKind.Freezer), MealText.Tone(MealKind.Freezer)));
        Assert.Equal(("Leftovers", IconName.Leftovers, KindTone.Leftovers), (MealText.Word(MealKind.Leftovers), MealText.Icon(MealKind.Leftovers), MealText.Tone(MealKind.Leftovers)));
        Assert.Equal(("Takeaway", IconName.Takeaway, KindTone.Takeaway), (MealText.Word(MealKind.Takeaway), MealText.Icon(MealKind.Takeaway), MealText.Tone(MealKind.Takeaway)));
        Assert.Equal("Recipe", MealText.Word(MealKind.Unspecified));
    }

    [Fact]
    public void Days_and_dates()
    {
        var friday = new DateOnly(2026, 12, 25);
        Assert.Equal("Friday", MealText.DayName(friday));
        Assert.Equal("Friday 25", MealText.DayAndDate(friday));
        Assert.Equal("Friday 25 December", MealText.LongDate(friday));
    }

    [Fact]
    public void Plan_button_names_the_choice_and_day_when_it_knows_them()
    {
        var friday = new DateOnly(2026, 12, 25);
        Assert.Equal("Plan Rosso's Pizza for Friday", MealText.PlanButton(MealKind.Takeaway, "Rosso's Pizza", friday));
        Assert.Equal("Plan it", MealText.PlanButton(MealKind.Recipe, null, friday));
        Assert.Equal("Plan it", MealText.PlanButton(MealKind.Recipe, "Zucchini slice", null));
        Assert.Equal("Plan 2 dishes for Friday", MealText.PlanButton(MealKind.Recipe, 2, "Pasta", friday));
        Assert.Equal("Plan Pasta for Friday", MealText.PlanButton(MealKind.Recipe, 1, "Pasta", friday));
        Assert.Equal("Plan it", MealText.PlanButton(MealKind.Recipe, 0, null, friday));
        Assert.Equal("Plan 3 dishes", MealText.PlanButton(MealKind.Freezer, 3, "Korma", null));
    }

    [Fact]
    public void Beside_its_kind_chip_the_detail_does_not_name_the_kind_again()
    {
        var roast = new MealEntry { Kind = MealKind.Recipe, Servings = 4 };
        roast.Leftovers.Add(new LeftoversUse { EntryId = "l1", Date = "2026-12-21", Servings = 4 });
        Assert.Equal("Serves 4 + 4 for Monday", MealText.DetailBesideKind(roast));
        Assert.Equal("No recipe", MealText.DetailBesideKind(new MealEntry { Kind = MealKind.Note }));
        Assert.Equal("8 portions", MealText.DetailBesideKind(new MealEntry { Kind = MealKind.Recipe, FreezerCook = true, ExtraToFreeze = 8 }, people: 4));
        Assert.Equal("Two large", MealText.DetailBesideKind(new MealEntry { Kind = MealKind.Takeaway, Note = "Two large" }));
        // Nothing to say but the kind: the chip says it.
        Assert.Equal("", MealText.DetailBesideKind(new MealEntry { Kind = MealKind.Takeaway }));
        Assert.Equal("Leftovers from Monday", MealText.DetailBesideKind(new MealEntry { Kind = MealKind.Leftovers, LeftoversSourceDate = "2026-12-21" }));
    }

    [Fact]
    public void A_freezer_cook_reads_as_one_in_the_freezer_colour()
    {
        var bulk = new MealEntry { Kind = MealKind.Recipe, RecipeTitle = "Lasagne", FreezerCook = true, ExtraToFreeze = 8, Servings = 0 };

        Assert.Equal(KindTone.Freezer, MealText.Tone(bulk));
        Assert.Equal(IconName.Freezer, MealText.Icon(bulk));
        Assert.Equal("Freezer cook", MealText.Word(bulk));
        Assert.Equal("Freezer cook · 8 portions", MealText.Detail(bulk, people: 4)); // not "nobody's home"
        Assert.Equal(KindTone.Recipe, MealText.Tone(new MealEntry { Kind = MealKind.Recipe }));
    }
}
