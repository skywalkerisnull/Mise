using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Pantry.V1;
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
        new() { Id = "b-bolognese", Name = "Bolognese sauce", RecipeId = "r-bolognese", Portions = 4, PortionsPerContainer = 2, Part = "Just the ragu, no pasta", FrozenOn = "2026-12-02" },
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

    /// <summary>
    /// The start sheet at 2 pm on Sunday with Mum signed in: the bolognese for 5 plus 4 to freeze (m-start-cooking), or
    /// the 2.6 kg rolled rib eye, medium rare, for 6:30 pm (m-start-roast, d-start-cooking).
    /// </summary>
    public static StartCookingModel StartCooking(bool roast)
    {
        var people = People();
        foreach (var person in people) person.IsMe = person.Name == "Mum";
        var recipe = roast ? CookSamples.RibEye() : CookSamples.Bolognese();
        var profile = roast ? CookSamples.RibEyeProfile() : null;
        var query = roast ? new StartCookingQuery { Kg = "2.6" } : new StartCookingQuery { Servings = "5", Extra = "4" };
        var now = CookSamples.At(14, 0);
        var choices = StartCookingModel.Resolve(query, recipe, profile, people, now, CookSamples.Zone);
        var plan = choices.Request is not { } request ? null
            : roast ? CookSamples.RibEyePlan(request.WeightGrams, request.Doneness)
            : CookSamples.BolognesePlan(request.Servings + request.Extra);
        return new StartCookingModel(recipe, profile, people, choices, plan, choices.Errors, now, CookSamples.Zone);
    }

    /// <summary>
    /// Cook mode at 5:30 pm on Sunday (flow-cook-together), as Mum, a parent, sees it. A finished session is dinner.
    /// </summary>
    public static CookSessionModel CookMode(CookSession session, CookView view, int? step = null) =>
        CookSessionModel.Create(session, CookSamples.FlowPeople(), view, step, CookSamples.FlowNow, CookSamples.Zone)
            with { IsParent = true, Slot = MealSlot.Dinner };
    /// <summary>Some of the list ready for the Coles trolley, one with an unknown number of packs.</summary>
    public static ColesTrolley Trolley()
    {
        var trolley = new ColesTrolley { ToCheck = 2 };
        trolley.Lines.Add(new ColesTrolleyLine { Stockcode = "1", Name = "Coles beef mince 500g", Quantity = 2 });
        trolley.Lines.Add(new ColesTrolleyLine { Stockcode = "2", Name = "Coles brown onions", Quantity = 1, QuantityUnknown = true });
        trolley.Sent.Add(new ColesTrolleyLine { Stockcode = "3", Name = "Coles full cream milk 2L", Quantity = 1 });
        trolley.LeftOut.Add(["carrots", "tortillas"]);
        return trolley;
    }

    /// <summary>
    /// The week's shopping list (m-shopping, d-shopping), ordered by name as the API orders it: SCREENS-SPEC's 15 sample
    /// lines to buy, and the 6 haves the pantry ticks for us (olive oil, parmesan, eggs, basil, zucchini, plain flour).
    /// </summary>
    public static IReadOnlyList<ShoppingItem> Shopping()
    {
        const string roast = "Rolled rib eye roast", bolognese = "Spaghetti bolognese", tacos = "Chicken tacos",
            slice = "Zucchini slice", pancakes = "Pancakes", rolls = "Rib eye rolls";
        ShoppingItem[] items =
        [
            Line("beef rolled rib eye", 2.6, "kg", [roast]),
            Line("beef mince", 750, "g", [bolognese]),
            Line("brown onions", 2, "", [bolognese, slice]),
            Line("carrots", 3, "", [bolognese, roast]),
            Line("celery sticks", 2, "", [bolognese]),
            Line("passata", 700, "g", [bolognese]),
            Line("spaghetti", 500, "g", [bolognese]),
            Line("potatoes", 1, "kg", [roast]),
            Line("rosemary", 1, "bunch", [roast]),
            Line("bread rolls", 12, "", [rolls]),
            Line("corn tortillas", 8, "", [tacos]),
            Line("chicken thigh", 500, "g", [tacos]),
            Line("iceberg lettuce", 1, "", [tacos]),
            Line("sour cream", 200, "g", [tacos]),
            Line("limes", 2, "", [tacos]),
            Line("olive oil", 2, "tbsp", [bolognese, roast], "Pantry"),
            Line("parmesan", 40, "g", [bolognese], "Fridge"),
            Line("eggs", 7, "", [pancakes, slice], "Fridge"),
            Line("basil", 1, "bunch", [bolognese], "Garden"),
            Line("zucchini", 2, "", [slice], "Garden"),
            Line("plain flour", 2, "cups", [pancakes, slice], "Pantry"),
        ];
        return [.. items.OrderBy(i => i.Name, StringComparer.Ordinal)];
    }

    /// <summary>A shopping line; one on hand (the pantry matched it) starts ticked.</summary>
    private static ShoppingItem Line(string name, double quantity, string unit, string[] recipes, string onHand = "")
    {
        var item = new ShoppingItem { Key = name, Name = name, Checked = onHand.Length > 0, OnHand = onHand };
        item.Amounts.Add(new Amount { Quantity = quantity, Unit = unit });
        item.RecipeTitles.Add(recipes);
        return item;
    }

    /// <summary>
    /// SCREENS-SPEC's pantry, fridge and garden (m-pantry, d-pantry), plus frozen peas in the freezer, by location then name as the API lists them.
    /// Zucchini, basil and lemons are in season; the tomatoes are still growing.
    /// </summary>
    public static IReadOnlyList<PantryItem> Pantry() =>
    [
        Have("Olive oil", PantryLocation.Pantry),
        Have("Pasta", PantryLocation.Pantry),
        Have("Plain flour", PantryLocation.Pantry),
        Have("Rice", PantryLocation.Pantry),
        Have("Tinned tomatoes", PantryLocation.Pantry),
        Have("Butter", PantryLocation.Fridge),
        Have("Eggs", PantryLocation.Fridge),
        Have("Milk", PantryLocation.Fridge),
        Have("Parmesan", PantryLocation.Fridge),
        Have("Basil", PantryLocation.Garden, inSeason: true),
        Have("Lemons", PantryLocation.Garden, inSeason: true),
        Have("Tomatoes", PantryLocation.Garden, inSeason: false),
        Have("Zucchini", PantryLocation.Garden, inSeason: true),
        Have("Frozen peas", PantryLocation.Freezer),
    ];

    private static PantryItem Have(string name, PantryLocation location, bool inSeason = false) => new()
    {
        Id = "p-" + name.ToLowerInvariant().Replace(' ', '-'), Name = name, Key = name.ToLowerInvariant(), Location = location, InSeason = inSeason,
    };
}
