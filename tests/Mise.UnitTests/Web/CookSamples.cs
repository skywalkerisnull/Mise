using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;

namespace Mise.UnitTests.Web;

/// <summary>SCREENS-SPEC's bolognese and rolled rib eye, the household of four, and cook plans worked out from them
/// (Sunday 20 December 2026, Brisbane).</summary>
internal static class CookSamples
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
    public static readonly DateOnly Sunday = new(2026, 12, 20);

    public static DateTimeOffset At(int hour, int minute, int day = 20) => new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(10));

    public static IReadOnlyList<Person> People() =>
    [
        new() { Id = "mum", Name = "Mum", Portion = 1, AvatarColour = 1 },
        new() { Id = "dad", Name = "Dad", Portion = 1, AvatarColour = 2 },
        new() { Id = "ella", Name = "Ella", Portion = 0.75, AvatarColour = 3 },
        new() { Id = "sam", Name = "Sam", Portion = 0.5, AvatarColour = 4 },
    ];

    private static RecipeStep Step(string text, StepTimingKind kind = StepTimingKind.None, int minutes = 0, RoastStage stage = RoastStage.Unspecified) =>
        new() { Text = text, Timing = new StepTiming { Kind = kind, Minutes = minutes, RoastStage = stage } };

    private static Ingredient Line(double? quantity, string unit, string name, string note = "")
    {
        var i = new Ingredient { Unit = unit, Name = name, Note = note, OriginalText = $"{quantity} {unit} {name}".Trim() };
        if (quantity is { } q) i.Quantity = q;
        return i;
    }

    /// <summary>SCREENS-SPEC's bolognese: serves 4, prep 20 + cook 60, its 11 ingredients and 9 steps, fixed 8/8/45/10 on
    /// steps 3/4/6/7.</summary>
    public static Recipe Bolognese()
    {
        var r = new Recipe { Id = "r1", Title = "Spaghetti bolognese", Servings = 4, PrepMinutes = 20, CookMinutes = 60 };
        r.Ingredients.Add(Line(500, "g", "beef mince"));
        r.Ingredients.Add(Line(1, "", "brown onion"));
        r.Ingredients.Add(Line(2, "", "carrots"));
        r.Ingredients.Add(Line(2, "", "celery sticks"));
        r.Ingredients.Add(Line(2, "", "garlic cloves"));
        r.Ingredients.Add(Line(2, "tbsp", "olive oil"));
        r.Ingredients.Add(Line(700, "g", "passata"));
        r.Ingredients.Add(Line(1, "tbsp", "tomato paste"));
        r.Ingredients.Add(Line(1, "cup", "beef stock"));
        r.Ingredients.Add(Line(400, "g", "spaghetti"));
        r.Ingredients.Add(Line(null, "", "parmesan", "to serve"));
        r.Method.Add(Step("Dice the onion, carrots and celery."));
        r.Method.Add(Step("Crush the garlic."));
        r.Method.Add(Step("Heat the oil and soften the vegetables.", StepTimingKind.Fixed, 8));
        r.Method.Add(Step("Add the mince and cook until browned, breaking it up.", StepTimingKind.Fixed, 8));
        r.Method.Add(Step("Stir in tomato paste, passata and stock."));
        r.Method.Add(Step("Simmer, lid ajar, stirring now and then.", StepTimingKind.Fixed, 45));
        r.Method.Add(Step("Cook the spaghetti.", StepTimingKind.Fixed, 10));
        r.Method.Add(Step("Grate the parmesan."));
        r.Method.Add(Step("Serve the sauce over the spaghetti."));
        return r;
    }

    public static RoastProfile RibEyeProfile() => new()
    {
        Id = "rib-eye", Name = "Beef, rolled rib eye", OvenC = 180, BenchMinutes = 60, InitialMinutes = 20, InitialNote = "220°C to brown",
        RestMinutes = 20,
        Timings =
        {
            new RoastTiming { Doneness = Doneness.Rare, MinutesPerKg = 18, TargetCoreC = 50 },
            new RoastTiming { Doneness = Doneness.MediumRare, MinutesPerKg = 22, TargetCoreC = 54 },
            new RoastTiming { Doneness = Doneness.Medium, MinutesPerKg = 26, TargetCoreC = 60 },
            new RoastTiming { Doneness = Doneness.WellDone, MinutesPerKg = 32, TargetCoreC = 70 },
        },
    };

    /// <summary>As m-recipe-roast: bench, two untimed, oven, potatoes 50 min beside the beef, rest, carve.</summary>
    public static Recipe RibEye()
    {
        var r = new Recipe { Id = "r2", Title = "Rolled rib eye roast", Servings = 6, RoastProfileId = "rib-eye" };
        r.Method.Add(Step("Out of the fridge", StepTimingKind.RoastGuide, stage: RoastStage.Bench));
        r.Method.Add(Step("Season it all over."));
        r.Method.Add(Step("Heat the oven to 220 °C."));
        r.Method.Add(Step("Into the oven", StepTimingKind.RoastGuide, stage: RoastStage.Oven));
        r.Method.Add(Step("Roast the potatoes beside the beef.", StepTimingKind.Fixed, 50));
        r.Method.Add(Step("Out to rest", StepTimingKind.RoastGuide, stage: RoastStage.Rest));
        r.Method.Add(Step("Carve and serve"));
        return r;
    }

    public static CookPlan BolognesePlan(int servings = 4, DateTimeOffset? serve = null) =>
        CookPlanner.Plan(new CookPlanInput(Bolognese(), null, servings, 0, Doneness.Unspecified, serve ?? At(18, 30), null, At(14, 0)));

    public static CookPlan RibEyePlan(int grams = 2600, Doneness doneness = Doneness.MediumRare, DateTimeOffset? serve = null) =>
        CookPlanner.Plan(new CookPlanInput(RibEye(), RibEyeProfile(), 6, grams, doneness, serve ?? At(18, 30), null, At(14, 0)));
}
