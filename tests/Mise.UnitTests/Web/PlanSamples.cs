using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Plans.V1;

namespace Mise.UnitTests.Web;

/// <summary>The SCREENS-SPEC sample week (Saturday 19 – Friday 25 December 2026), as the API returns it.</summary>
internal static class PlanSamples
{
    public const string WeekStart = "2026-12-19";
    public static readonly DateOnly Saturday = new(2026, 12, 19);

    public static MealEntry Entry(string id, string date, string title, MealKind kind, MealEntryStatus status = MealEntryStatus.Planned,
        MealSlot slot = MealSlot.Dinner, int servings = 4) =>
        new() { Id = id, Date = date, Slot = slot, RecipeTitle = title, Kind = kind, Status = status, Servings = servings };

    public static Week Week()
    {
        var week = new Week { WeekStart = WeekStart };
        var pizza = Entry("pizza", "2026-12-19", "Rosso's Pizza", MealKind.Takeaway);
        pizza.Note = "Two large, one garlic bread";
        pizza.MenuUrl = "https://rossos.example/menu";
        pizza.TakeawayPlaceId = "rossos";

        var roast = Entry("roast", "2026-12-20", "Rolled rib eye roast", MealKind.Recipe, servings: 6);
        roast.RecipeId = "r-roast";
        roast.Leftovers.Add(new LeftoversUse { EntryId = "rolls", Date = "2026-12-21", Servings = 4 });

        var rolls = Entry("rolls", "2026-12-21", "Leftovers: Rolled rib eye roast", MealKind.Leftovers);
        rolls.LeftoversOfEntryId = "roast";
        rolls.LeftoversSourceDate = "2026-12-20";

        var bolognese = Entry("bolognese", "2026-12-22", "Spaghetti bolognese", MealKind.Recipe, servings: 5);
        bolognese.RecipeId = "r-bolognese";
        bolognese.ExtraToFreeze = 4;

        var soup = Entry("soup", "2026-12-23", "Beef and barley soup", MealKind.Freezer);
        soup.FreezerBatchId = "b-soup";
        soup.FrozenOn = "2026-10-03";

        var tacos = Entry("tacos", "2026-12-24", "Chicken tacos", MealKind.Recipe, MealEntryStatus.Candidate);
        tacos.VoterNames.Add("Ella");
        tacos.VoterNames.Add("Sam");
        var fritters = Entry("fritters", "2026-12-24", "Zucchini fritters", MealKind.Recipe, MealEntryStatus.Candidate);
        fritters.VoterNames.Add("Mum");
        fritters.VotedByMe = true;
        tacos.CreateTime = Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        fritters.CreateTime = Timestamp.FromDateTimeOffset(new DateTimeOffset(2026, 12, 18, 9, 5, 0, TimeSpan.Zero));

        week.Entries.Add(fritters); // added out of order: the create time decides
        week.Entries.Add(pizza);
        week.Entries.Add(roast);
        week.Entries.Add(rolls);
        week.Entries.Add(bolognese);
        week.Entries.Add(soup);
        week.Entries.Add(tacos);
        return week;
    }

    /// <summary>The week before: Friday 18's fish tacos, not yet marked as had.</summary>
    public static Week PreviousWeek()
    {
        var week = new Week { WeekStart = "2026-12-12" };
        week.Entries.Add(Entry("fish", "2026-12-18", "Fish tacos", MealKind.Recipe));
        return week;
    }
}
