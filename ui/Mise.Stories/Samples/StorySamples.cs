using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Web;
using Mise.UnitTests.Web;

namespace Mise.Stories.Samples;

/// <summary>
/// SCREENS-SPEC sample data the unit tests' <see cref="PlanSamples"/> and <see cref="CookSamples"/> lack, and the
/// screen models built from them, all at the catalogue's fixed day (Saturday 19 December 2026, Brisbane).
/// </summary>
internal static class StorySamples
{
    /// <summary>The roast guide each planned recipe follows, by entry id, as the day sheet looks them up.</summary>
    public static readonly IReadOnlyDictionary<string, string> RoastGuides = new Dictionary<string, string>
    {
        ["roast"] = "Beef, rolled rib eye",
    };

    /// <summary>Rosso's, the household's usual takeaway (the desktop shelf's "Places").</summary>
    public static TakeawayPlace Rossos() => new()
    {
        Id = "rossos", Name = "Rosso's Pizza", MenuUrl = "https://rossos.example/menu", Note = "Two large, one garlic bread", OrderCount = 6,
    };

    /// <summary>
    /// The week's plan as the plan page builds it: Mum (parent) or Ella (child) signed in, the household of four,
    /// and the freezer. Parents also get the desktop shelf and the shopping count (23, as the nav shows).
    /// </summary>
    public static PlanModel Plan(bool isParent = true, Week? week = null)
    {
        var freezer = Freezer();
        var me = isParent ? "Mum" : "Ella";
        var people = People();
        foreach (var person in people) person.IsMe = person.Name == me;
        var plan = PlanView.Build(week ?? PlanSamples.Week(), PlanSamples.PreviousWeek(), PlanSamples.Saturday, isParent, freezer, null)
            with { MyName = me, People = people };
        return isParent
            ? plan with { ToBuy = 23, Shelf = Shelf.Build(null, PlanSamples.Saturday, freezer, [], [], [], [Rossos()], []) }
            : plan;
    }

    /// <summary>The day sheet for a date in the sample week, with its roast guides.</summary>
    public static DayPanelModel Day(DateOnly date, bool isParent = true) =>
        DayPanelModel.From(Plan(isParent), date, RoastGuides);

    /// <summary>SCREENS-SPEC's freezer. The korma, frozen 14 August, is over three months old (the API marks it stale).</summary>
    public static IReadOnlyList<FreezerBatch> Freezer() =>
    [
        new() { Id = "b-soup", Name = "Beef and barley soup", Portions = 5, FrozenOn = "2026-10-03" },
        new() { Id = "b-korma", Name = "Chicken korma", Portions = 3, FrozenOn = "2026-08-14", Stale = true },
        new() { Id = "b-bolognese", Name = "Bolognese sauce", RecipeId = "r-bolognese", Portions = 4, FrozenOn = "2026-12-02" },
        new() { Id = "b-pumpkin", Name = "Pumpkin soup", Portions = 2, FrozenOn = "2026-11-20" },
    ];

    /// <summary>The household of four, with Ella's peanut allergy, Sam's dislike of mushrooms, roles and ages.</summary>
    public static IReadOnlyList<Person> People()
    {
        var people = CookSamples.People();
        people[0].Role = HouseholdRole.Parent;
        people[1].Role = HouseholdRole.Parent;
        people[2].Role = HouseholdRole.Child;
        people[2].Age = 9;
        people[2].Allergies.Add("peanuts");
        people[3].Role = HouseholdRole.Child;
        people[3].Age = 6;
        people[3].Dislikes.Add("mushrooms");
        return people;
    }
}
