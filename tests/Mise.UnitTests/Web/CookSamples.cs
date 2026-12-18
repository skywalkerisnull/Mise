using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Recipes.V1;
using Google.Protobuf.WellKnownTypes;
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

    /// <summary>"Now" in the flow-cook-together session: 5:30 pm on Sunday.</summary>
    public static readonly DateTimeOffset FlowNow = At(17, 30);

    /// <summary>The household with Mum signed in (IsMe).</summary>
    public static IReadOnlyList<Person> FlowPeople()
    {
        var people = People().Select(p => p.Clone()).ToList();
        people[0].IsMe = true;
        return people;
    }

    /// <summary>flow-cook-together's bolognese: started by Dad for 5 + 4 to freeze (×2.25), Mum, Dad and Ella cooking.
    /// Steps 1 to 3 done (Mum, Ella, Mum), Dad on 4, Ella on 8; onion, carrots, celery, garlic and oil ticked (5 of 11);
    /// the step 3 vegetables timer running with 2:41 left.</summary>
    public static CookSession FlowSession()
    {
        var plan = CookPlanner.Plan(new CookPlanInput(Bolognese(), null, 9, 0, Doneness.Unspecified, At(18, 30), null, At(14, 0)));
        var session = new CookSession
        {
            Id = "s1", RecipeId = "r1", MealEntryId = "e1", Title = "Spaghetti bolognese", State = CookSessionState.Active, Plan = plan,
            Version = 7, StartedByPersonId = "dad", CreateTime = Timestamp.FromDateTimeOffset(At(17, 0)), Servings = 5, ExtraToFreeze = 4,
        };
        foreach (var id in new[] { "mum", "dad", "ella" }) session.Cooks.Add(new SessionCook { PersonId = id, JoinTime = Timestamp.FromDateTimeOffset(At(17, 0)) });
        Done(plan, 1, "mum");
        Done(plan, 2, "ella");
        Done(plan, 3, "mum");
        plan.Steps[3].ClaimedByPersonId = "dad";
        plan.Steps[7].ClaimedByPersonId = "ella";
        session.TickedIngredients.Add([1, 2, 3, 4, 5]);
        session.Timers.Add(new CookTimer
        {
            Id = "t3", StepNumber = 3, DurationSeconds = 480, State = CookTimerState.Running,
            EndTime = Timestamp.FromDateTimeOffset(FlowNow.AddSeconds(161)), StartedByPersonId = "mum",
        });
        return session;
    }

    /// <summary>m-cook-timer-done: steps 1 to 5 done, Dad on 6 and its 45 minute simmer timer has just finished.</summary>
    public static CookSession AlarmSession()
    {
        var session = FlowSession();
        session.Timers.Clear();
        Done(session.Plan, 4, "dad");
        Done(session.Plan, 5, "mum");
        session.Plan.Steps[5].ClaimedByPersonId = "dad";
        session.Timers.Add(new CookTimer
        {
            Id = "t6", StepNumber = 6, DurationSeconds = 2700, State = CookTimerState.Done,
            EndTime = Timestamp.FromDateTimeOffset(FlowNow.AddSeconds(-5)), StartedByPersonId = "dad",
        });
        return session;
    }

    /// <summary>m-cook-finished: every step done (Mum, Ella, Mum, Dad, Mum, Dad, Ella, Ella, Mum), no claims or timers.</summary>
    public static CookSession AllDoneSession()
    {
        var session = FlowSession();
        session.Timers.Clear();
        var by = new[] { "mum", "ella", "mum", "dad", "mum", "dad", "ella", "ella", "mum" };
        for (var n = 1; n <= 9; n++) Done(session.Plan, n, by[n - 1]);
        return session;
    }

    private static void Done(CookPlan plan, int number, string by)
    {
        var step = plan.Steps[number - 1];
        step.ClaimedByPersonId = "";
        step.DoneByPersonId = by;
        step.DoneTime = Timestamp.FromDateTimeOffset(FlowNow.AddMinutes(-30 + number));
    }
}
