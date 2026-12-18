using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

/// <summary>The sample week from SCREENS-SPEC, all dinners: roast Sun 20 with its leftovers (rolls) Mon 21,
/// bolognese Tue 22, soup (freezer) Wed 23, tacos and fritters up for a vote Thu 24, Fri 25 empty.</summary>
public sealed class MovePlannerTests
{
    private static DateOnly Dec(int day) => new(2026, 12, day);

    private static readonly DateOnly Saturday19 = Dec(19);
    private static readonly DateOnly Monday21 = Dec(21);

    private static readonly Guid Roast = Guid.NewGuid();
    private static readonly Guid Rolls = Guid.NewGuid();
    private static readonly Guid Bolognese = Guid.NewGuid();
    private static readonly Guid Soup = Guid.NewGuid();
    private static readonly Guid Tacos = Guid.NewGuid();
    private static readonly Guid Fritters = Guid.NewGuid();

    private static PlanItem Planned(Guid id, DateOnly date, MealKind kind = MealKind.Recipe, Guid? leftoversOf = null) =>
        new(id, date, MealSlot.Dinner, kind, MealEntryStatus.Planned, leftoversOf);

    private static PlanItem Option(Guid id, DateOnly date) =>
        new(id, date, MealSlot.Dinner, MealKind.Recipe, MealEntryStatus.Candidate, null);

    private static List<PlanItem> Week() =>
    [
        Planned(Roast, Dec(20)),
        Planned(Rolls, Dec(21), MealKind.Leftovers, Roast),
        Planned(Bolognese, Dec(22)),
        Planned(Soup, Dec(23), MealKind.Freezer),
        Option(Tacos, Dec(24)),
        Option(Fritters, Dec(24)),
    ];

    private static Relocation Dinner(Guid id, DateOnly date) => new(id, date, MealSlot.Dinner);

    [Fact]
    public void A_plain_move_relocates_only_the_entry()
    {
        var plan = MovePlanner.Plan(Bolognese, Dec(25), MealSlot.Dinner, swap: false, Week(), Monday21);

        Assert.Equal([Dinner(Bolognese, Dec(25))], plan.Moves);
        Assert.Empty(plan.ClosedCandidates);
    }

    [Fact]
    public void A_move_to_the_same_place_does_nothing()
    {
        var plan = MovePlanner.Plan(Bolognese, Dec(22), MealSlot.Dinner, swap: true, Week(), Monday21);

        Assert.Empty(plan.Moves);
        Assert.Empty(plan.ClosedCandidates);
    }

    [Fact]
    public void Leftovers_follow_their_source_by_the_same_offset()
    {
        var plan = MovePlanner.Plan(Roast, Dec(24), MealSlot.Dinner, swap: false, Week(), Saturday19);

        Assert.Equal([Dinner(Roast, Dec(24)), Dinner(Rolls, Dec(25))], plan.Moves);
    }

    [Fact]
    public void Leftovers_keep_their_own_slot()
    {
        var items = Week();
        items[1] = items[1] with { Slot = MealSlot.Lunch };

        var plan = MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: false, items, Saturday19);

        Assert.Contains(new Relocation(Rolls, Dec(23), MealSlot.Lunch), plan.Moves);
    }

    [Fact]
    public void Swapping_with_your_own_leftovers_moves_them_along_not_back()
    {
        var plan = MovePlanner.Plan(Roast, Dec(21), MealSlot.Dinner, swap: true, Week(), Saturday19);

        Assert.Equal([Dinner(Roast, Dec(21)), Dinner(Rolls, Dec(22))], plan.Moves);
    }

    [Fact]
    public void Swap_returns_the_others_to_the_old_night_when_it_has_not_passed()
    {
        var plan = MovePlanner.Plan(Bolognese, Dec(23), MealSlot.Dinner, swap: true, Week(), Saturday19);

        Assert.Equal([Dinner(Bolognese, Dec(23)), Dinner(Soup, Dec(22))], plan.Moves);
    }

    [Fact]
    public void Swap_from_a_past_night_sends_the_other_meals_to_the_next_free_night()
    {
        // Sunday has passed; Monday is free once the rolls move off it.
        var plan = MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: true, Week(), Monday21);

        Assert.Equal([Dinner(Roast, Dec(22)), Dinner(Rolls, Dec(23)), Dinner(Bolognese, Dec(21))], plan.Moves);
        Assert.Empty(plan.ClosedCandidates);

        // With Monday taken, Wednesday holds the soup and rolls, so bolognese goes to Thursday and closes its vote.
        var busyMonday = Week();
        busyMonday.Add(Planned(Guid.NewGuid(), Dec(21)));

        plan = MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: true, busyMonday, Monday21);

        Assert.Equal([Dinner(Roast, Dec(22)), Dinner(Rolls, Dec(23)), Dinner(Bolognese, Dec(24))], plan.Moves);
        Assert.Equal(new[] { Tacos, Fritters }.Order(), plan.ClosedCandidates.Order());
    }

    [Fact]
    public void Swap_from_a_past_night_refuses_when_no_night_is_free()
    {
        var items = Week();
        for (var d = Monday21; d < Monday21.AddDays(MovePlanner.FreeNightSearchDays); d = d.AddDays(1))
        {
            items.Add(Planned(Guid.NewGuid(), d));
        }

        var titles = new Dictionary<Guid, string> { [Bolognese] = "Bolognese" };
        var refused = Assert.Throws<MoveRefusedException>(() =>
            MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: true, items, Monday21, titles));

        Assert.StartsWith("There's no free night in the next fortnight for ", refused.Message);
    }

    [Fact]
    public void The_refusal_names_the_meal_when_it_can()
    {
        var items = Week().Where(i => i.Id != Bolognese).ToList();
        var other = Guid.NewGuid();
        items.Add(Planned(other, Dec(22)));
        for (var d = Monday21; d < Monday21.AddDays(MovePlanner.FreeNightSearchDays); d = d.AddDays(1))
        {
            items.Add(Planned(Guid.NewGuid(), d));
        }

        var named = Assert.Throws<MoveRefusedException>(() => MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: true, items, Monday21,
            new Dictionary<Guid, string> { [other] = "Bolognese" }));
        var unnamed = Assert.Throws<MoveRefusedException>(() => MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: true, items, Monday21));

        Assert.Equal("There's no free night in the next fortnight for Bolognese.", named.Message);
        Assert.Equal("There's no free night in the next fortnight for that meal.", unnamed.Message);
    }

    [Fact]
    public void A_planned_meal_closes_the_vote_it_lands_on()
    {
        var plan = MovePlanner.Plan(Bolognese, Dec(24), MealSlot.Dinner, swap: false, Week(), Monday21);

        Assert.Equal(new[] { Tacos, Fritters }.Order(), plan.ClosedCandidates.Order());
    }

    [Fact]
    public void A_moved_option_closes_nothing()
    {
        var items = Week();
        items.Add(Option(Guid.NewGuid(), Dec(25)));

        var plan = MovePlanner.Plan(Tacos, Dec(25), MealSlot.Dinner, swap: false, items, Monday21);

        Assert.Equal([Dinner(Tacos, Dec(25))], plan.Moves);
        Assert.Empty(plan.ClosedCandidates);
    }

    [Fact]
    public void Options_cannot_swap()
    {
        var refused = Assert.Throws<MoveRefusedException>(() =>
            MovePlanner.Plan(Tacos, Dec(25), MealSlot.Dinner, swap: true, Week(), Monday21));

        Assert.Equal("Only planned meals can swap.", refused.Message);
    }

    [Fact]
    public void Moving_leftovers_outside_the_window_is_refused()
    {
        var refused = Assert.Throws<MoveRefusedException>(() =>
            MovePlanner.Plan(Rolls, Dec(25), MealSlot.Dinner, swap: false, Week(), Saturday19));

        Assert.Equal("Leftovers have to stay 1 to 3 days after the meal they come from.", refused.Message);
    }

    [Fact]
    public void Swapped_meals_bring_their_leftovers_along()
    {
        // Bolognese goes back to Sunday through the swap; its Thursday leftovers come back two days with it.
        var items = Week();
        var bologneseLeftovers = Guid.NewGuid();
        items.Add(Planned(bologneseLeftovers, Dec(24), MealKind.Leftovers, Bolognese));

        var plan = MovePlanner.Plan(Roast, Dec(22), MealSlot.Dinner, swap: true, items, Saturday19);

        Assert.Equal(
            [Dinner(Roast, Dec(22)), Dinner(Rolls, Dec(23)), Dinner(Bolognese, Dec(20)), Dinner(bologneseLeftovers, Dec(22))],
            plan.Moves);
    }

    [Fact]
    public void Skipped_or_unknown_entries_cannot_move()
    {
        var items = Week();
        items[2] = items[2] with { Status = MealEntryStatus.Skipped };

        var skipped = Assert.Throws<MoveRefusedException>(() =>
            MovePlanner.Plan(Bolognese, Dec(25), MealSlot.Dinner, swap: false, items, Monday21));
        var unknown = Assert.Throws<MoveRefusedException>(() =>
            MovePlanner.Plan(Guid.NewGuid(), Dec(25), MealSlot.Dinner, swap: false, items, Monday21));

        Assert.Equal("Only planned meals and options can be moved.", skipped.Message);
        Assert.Equal("Only planned meals and options can be moved.", unknown.Message);
    }
}
