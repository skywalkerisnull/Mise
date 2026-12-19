using Mise.Contracts.Plans.V1;
using Mise.Server.Web;

namespace Mise.UnitTests.Web;

public class AddMealChoicesTests
{
    private static readonly DateOnly Friday = new(2026, 12, 25);

    private static MealEntry Entry(string id, string date, MealKind kind, string title, MealEntryStatus status = MealEntryStatus.Planned) =>
        new() { Id = id, Date = date, Kind = kind, RecipeTitle = title, Status = status, Slot = MealSlot.Dinner };

    [Theory]
    [InlineData(null, null, MealKind.Recipe)]
    [InlineData("freezer", null, MealKind.Freezer)]
    [InlineData("LEFTOVERS", null, MealKind.Leftovers)]
    [InlineData("takeaway", null, MealKind.Takeaway)]
    [InlineData("nonsense", null, MealKind.Recipe)]
    [InlineData(null, "t:p1", MealKind.Takeaway)]
    [InlineData(null, "l:e1", MealKind.Leftovers)]
    [InlineData("recipe", "f:b1", MealKind.Recipe)]
    public void Kind_comes_from_the_query_or_else_the_pick(string? kind, string? pick, MealKind expected) =>
        Assert.Equal(expected, AddMealChoices.Kind(kind, pick));

    [Theory]
    [InlineData(MealKind.Recipe, "recipe")]
    [InlineData(MealKind.Freezer, "freezer")]
    [InlineData(MealKind.Leftovers, "leftovers")]
    [InlineData(MealKind.Takeaway, "takeaway")]
    public void Kind_names_round_trip(MealKind kind, string name)
    {
        Assert.Equal(name, AddMealChoices.KindName(kind));
        Assert.Equal(kind, AddMealChoices.Kind(name, null));
    }

    [Fact]
    public void A_pick_maps_onto_the_entry()
    {
        var entry = new MealEntry();
        Assert.True(AddMealChoices.Apply("t:p1", entry));
        Assert.Equal((MealKind.Takeaway, "p1"), (entry.Kind, entry.TakeawayPlaceId));

        entry = new MealEntry();
        Assert.True(AddMealChoices.Apply("l:e1", entry));
        Assert.Equal((MealKind.Leftovers, "e1"), (entry.Kind, entry.LeftoversOfEntryId));

        entry = new MealEntry();
        Assert.True(AddMealChoices.Apply("f:b1", entry));
        Assert.Equal((MealKind.Freezer, "b1"), (entry.Kind, entry.FreezerBatchId));

        entry = new MealEntry();
        Assert.True(AddMealChoices.Apply("r:r1", entry));
        Assert.Equal((MealKind.Recipe, "r1"), (entry.Kind, entry.RecipeId));

        Assert.False(AddMealChoices.Apply("x:1", new MealEntry()));
        Assert.False(AddMealChoices.Apply("r:", new MealEntry()));
        Assert.False(AddMealChoices.Apply(null, new MealEntry()));
    }

    [Fact]
    public void Leftovers_come_from_planned_recipes_in_the_fridge_window()
    {
        var entries = new[]
        {
            Entry("tue", "2026-12-22", MealKind.Recipe, "Spaghetti bolognese"),
            Entry("thu", "2026-12-24", MealKind.Recipe, "Fish pie"),
            Entry("sun", "2026-12-20", MealKind.Recipe, "Rolled rib eye roast"),
            Entry("mon", "2026-12-21", MealKind.Leftovers, "Leftovers: Rolled rib eye roast"),
            Entry("sat", "2026-12-19", MealKind.Recipe, "Tacos"),
            Entry("vote", "2026-12-23", MealKind.Recipe, "Curry", MealEntryStatus.Candidate),
            Entry("frz", "2026-12-23", MealKind.Freezer, "Lasagne"),
            Entry("fri", "2026-12-25", MealKind.Recipe, "Same day"),
            Entry("old", "2026-12-18", MealKind.Recipe, "A week ago Friday"),
        };

        var (usable, unusable) = AddMealChoices.Leftovers(Friday, entries);

        Assert.Equal(["l:thu", "l:tue", "l:sun", "l:sat"], usable.Select(c => c.Pick));
        Assert.Equal("Thursday 24 · 1 day earlier, within the fridge window", usable[0].Sub);
        Assert.Equal("Tuesday 22 · 3 days earlier, within the fridge window", usable[1].Sub);
        Assert.Equal("Spaghetti bolognese", usable[1].Title);
        Assert.Equal("Tuesday", usable[1].Day);

        // Four to six days on they can still be planned, flagged to freeze some.
        Assert.Equal("Sunday 20 · 5 days earlier: freeze some portions", usable[2].Sub);
        Assert.Equal("Freeze some", usable[2].Warn);
        Assert.Null(usable[0].Warn);

        Assert.Equal(["Monday 21 · already leftovers"], unusable.Select(c => c.Sub));
    }

    [Fact]
    public void Takeaway_places_most_ordered_first_with_their_usual_order()
    {
        var places = new[]
        {
            new TakeawayPlace { Id = "a", Name = "Thai Orchid", OrderCount = 4 },
            new TakeawayPlace { Id = "b", Name = "Rosso's Pizza", OrderCount = 6, Note = "Two large, one garlic bread" },
            new TakeawayPlace { Id = "c", Name = "Fish and chips at the jetty", OrderCount = 4 },
        };
        var choices = AddMealChoices.Takeaway(places);
        Assert.Equal(["t:b", "t:c", "t:a"], choices.Select(c => c.Pick));
        Assert.Equal("Ordered 6 times", choices[0].Sub);
        Assert.Equal("Two large, one garlic bread", choices[0].Note);
    }

    [Fact]
    public void Freezer_batches_oldest_first_and_flag_the_stale()
    {
        var today = new DateOnly(2026, 12, 18);
        var batches = new[]
        {
            new FreezerBatch { Id = "n", Name = "Pumpkin soup", Portions = 2, FrozenOn = "2026-12-01" },
            new FreezerBatch { Id = "o", Name = "Bolognese", Portions = 4, FrozenOn = "2026-08-10", Stale = true },
        };
        var choices = AddMealChoices.Freezer(batches, today);
        Assert.Equal(["f:o", "f:n"], choices.Select(c => c.Pick));
        Assert.Equal("4 portions left · Frozen 10 August", choices[0].Sub);
        Assert.Equal("4 months old", choices[0].Warn);
        Assert.Null(choices[1].Warn);
    }

    [Fact]
    public void Freezer_batches_say_what_part_and_how_it_is_packed()
    {
        var ragu = new FreezerBatch { Id = "r", Name = "Bolognese", Part = "Just the ragu, no pasta", Portions = 6, PortionsPerContainer = 2, FrozenOn = "2026-12-01" };
        Assert.Equal("Just the ragu, no pasta · 6 portions left (3 containers of 2) · Frozen 1 December",
            Assert.Single(AddMealChoices.Freezer([ragu], new DateOnly(2026, 12, 18))).Sub);
    }

    [Fact]
    public void Several_picks_make_one_entry_each_and_only_the_first_takes_the_form()
    {
        var template = new MealEntry
        {
            Date = "2026-12-25", Slot = MealSlot.Dinner, Status = MealEntryStatus.Planned, Servings = 3, ExtraToFreeze = 2, Note = "Kids",
        };
        template.EaterIds.Add("ella");
        template.EaterIds.Add("sam");

        var entries = AddMealChoices.Entries(["r:pasta", " ", "r:curry", "r:pasta", "f:korma", "x:nope"], template);

        Assert.Equal([(MealKind.Recipe, "pasta", ""), (MealKind.Recipe, "curry", ""), (MealKind.Freezer, "", "korma")],
            entries.Select(e => (e.Kind, e.RecipeId, e.FreezerBatchId)));
        Assert.All(entries, e => Assert.Equal(("2026-12-25", MealSlot.Dinner, MealEntryStatus.Planned), (e.Date, e.Slot, e.Status)));
        // The first carries who's eating, servings, extra to freeze and the note; the rest join the slot with nobody named,
        // so the first of them with nobody named takes whoever's left (Eaters.Defaults).
        Assert.Equal((3, 2, "Kids", "ella,sam"), (entries[0].Servings, entries[0].ExtraToFreeze, entries[0].Note, string.Join(',', entries[0].EaterIds)));
        Assert.All(entries.Skip(1), e => Assert.Equal((0, 0, "", 0), (e.Servings, e.ExtraToFreeze, e.Note, e.EaterIds.Count)));
        Assert.Empty(template.RecipeId); // the template is left alone

        Assert.Empty(AddMealChoices.Entries([], template));
        Assert.Empty(AddMealChoices.Entries([null, "r:"], template));
    }
}
