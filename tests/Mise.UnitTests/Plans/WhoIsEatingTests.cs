using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.UnitTests.Plans;

/// <summary>The sample household: Mum 1, Dad 1, Ella ¾, Sam ½ (3¼ portions, serves 4).</summary>
public class WhoIsEatingTests
{
    private static readonly Guid Mum = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Dad = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Ella = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly Guid Sam = Guid.Parse("00000000-0000-0000-0000-000000000004");
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private static readonly IReadOnlyList<Diner> Household = [new(Mum, 1m), new(Dad, 1m), new(Ella, 0.75m), new(Sam, 0.5m)];
    private static readonly IReadOnlySet<Guid> NobodyOut = new HashSet<Guid>();

    private static SlotMeal Planned(Guid id, params Guid[] eaters) => new(id, MealEntryStatus.Planned, eaters, null, 6);

    [Fact]
    public void Everyone_home_eats_and_portions_round_up()
    {
        var eating = WhoIsEating.Resolve([Planned(A)], Household, NobodyOut)[A];

        Assert.Equal([Mum, Dad, Ella, Sam], eating.PersonIds);
        Assert.Equal(4, eating.Needed);
        Assert.Equal(4, eating.Servings);
        Assert.False(eating.Fixed);
    }

    [Fact]
    public void People_out_are_left_out()
    {
        var eating = WhoIsEating.Resolve([Planned(A)], Household, new HashSet<Guid> { Ella })[A];

        Assert.Equal([Mum, Dad, Sam], eating.PersonIds);
        Assert.Equal(3, eating.Needed);
    }

    [Fact]
    public void Named_eaters_eat_and_the_rest_default_onto_the_other_meal()
    {
        var result = WhoIsEating.Resolve([Planned(A), Planned(B, Sam, Ella)], Household, NobodyOut);

        Assert.Equal([Mum, Dad], result[A].PersonIds);
        Assert.Equal(2, result[A].Servings);
        Assert.Equal([Ella, Sam], result[B].PersonIds); // household order
        Assert.Equal(2, result[B].Servings);
    }

    [Fact]
    public void Only_the_first_meal_without_named_eaters_takes_everyone_else()
    {
        var c = Guid.Parse("00000000-0000-0000-0000-0000000000c3");
        var result = WhoIsEating.Resolve([Planned(A, Ella), Planned(B), Planned(c)], Household, NobodyOut);

        Assert.Equal([Ella], result[A].PersonIds);
        Assert.Equal([Mum, Dad, Sam], result[B].PersonIds);
        Assert.Empty(result[c].PersonIds); // a later meal with nobody named gets nobody: nothing bought twice
        Assert.Equal(0, result[c].Needed);
        Assert.Equal(0, result[c].Servings);
    }

    [Fact]
    public void A_second_meal_with_nobody_named_serves_nobody_unless_servings_are_typed()
    {
        var typed = Guid.Parse("00000000-0000-0000-0000-0000000000c3");
        var result = WhoIsEating.Resolve([Planned(A), Planned(B), new SlotMeal(typed, MealEntryStatus.Planned, [], 3, 4)], Household, NobodyOut);

        Assert.Equal([Mum, Dad, Ella, Sam], result[A].PersonIds);
        Assert.Equal(4, result[A].Servings);
        Assert.Empty(result[B].PersonIds);
        Assert.Equal(0, result[B].Servings);
        Assert.Empty(result[typed].PersonIds);
        Assert.Equal(3, result[typed].Servings);
        Assert.True(result[typed].Fixed);
    }

    [Fact]
    public void An_option_beside_a_planned_meal_that_takes_everyone_gets_nobody()
    {
        var candidate = new SlotMeal(B, MealEntryStatus.Candidate, [], null, 4);
        var result = WhoIsEating.Resolve([Planned(A), candidate], Household, NobodyOut);

        Assert.Equal([Mum, Dad, Ella, Sam], result[A].PersonIds);
        Assert.Empty(result[B].PersonIds);
    }

    [Fact]
    public void Explicit_eaters_who_are_out_are_dropped()
    {
        var result = WhoIsEating.Resolve([Planned(A), Planned(B, Ella, Sam)], Household, new HashSet<Guid> { Sam });

        Assert.Equal([Ella], result[B].PersonIds);
        Assert.Equal(1, result[B].Servings);
    }

    [Fact]
    public void Typed_servings_win()
    {
        var eating = WhoIsEating.Resolve([new SlotMeal(A, MealEntryStatus.Planned, [], 6, 4)], Household, NobodyOut)[A];

        Assert.Equal(6, eating.Servings);
        Assert.True(eating.Fixed);
        Assert.Equal(4, eating.Needed);
    }

    [Fact]
    public void Candidates_default_to_everyone_not_on_a_planned_meal()
    {
        var candidate = new SlotMeal(B, MealEntryStatus.Candidate, [], null, 4);
        var result = WhoIsEating.Resolve([Planned(A, Ella), candidate], Household, NobodyOut);

        Assert.Equal([Mum, Dad, Sam], result[B].PersonIds);
    }

    [Fact]
    public void A_candidates_eaters_do_not_take_people_off_a_planned_meal()
    {
        var candidate = new SlotMeal(B, MealEntryStatus.Candidate, [Ella], null, 4);
        var result = WhoIsEating.Resolve([Planned(A), candidate], Household, NobodyOut);

        Assert.Equal([Mum, Dad, Ella, Sam], result[A].PersonIds);
    }

    [Fact]
    public void Nobody_home_serves_nobody()
    {
        var eating = WhoIsEating.Resolve([Planned(A)], Household, new HashSet<Guid> { Mum, Dad, Ella, Sam })[A];

        Assert.Empty(eating.PersonIds);
        Assert.Equal(0, eating.Needed);
        Assert.Equal(0, eating.Servings);
    }

    [Fact]
    public void An_empty_household_uses_the_fallback()
    {
        var eating = WhoIsEating.Resolve([Planned(A)], [], NobodyOut)[A];

        Assert.Empty(eating.PersonIds);
        Assert.Equal(6, eating.Needed);
        Assert.Equal(6, eating.Servings);
    }

    [Theory]
    [InlineData(new double[0], 0)]
    [InlineData(new[] { 1.0, 1.0, 0.75, 0.5 }, 4)]
    [InlineData(new[] { 0.5, 0.5 }, 1)]
    [InlineData(new[] { 0.75 }, 1)]
    public void Servings_are_portions_added_up_and_rounded_up(double[] portions, int servings)
    {
        Assert.Equal(servings, WhoIsEating.ServingsFor(portions.Select(p => (decimal)p)));
    }
    [Fact]
    public void A_meal_cooked_just_for_the_freezer_feeds_nobody_and_leaves_everyone_to_the_slots_meal()
    {
        var freezerCook = new SlotMeal(A, MealEntryStatus.Planned, [], 3, 6, FreezerCook: true);

        var eating = WhoIsEating.Resolve([freezerCook, Planned(B)], Household, NobodyOut);

        Assert.Empty(eating[A].PersonIds);
        Assert.Equal(0, eating[A].Needed);
        Assert.Equal(0, eating[A].Servings);
        Assert.False(eating[A].Fixed);
        Assert.Equal([Mum, Dad, Ella, Sam], eating[B].PersonIds);
    }

    [Fact]
    public void A_freezer_cook_feeds_nobody_even_with_nobody_in_the_household()
    {
        var eating = WhoIsEating.Resolve([new SlotMeal(A, MealEntryStatus.Planned, [], null, 6, FreezerCook: true)], [], NobodyOut)[A];

        Assert.Equal(0, eating.Servings);
    }
}
