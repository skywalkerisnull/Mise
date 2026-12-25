using System.Text.Json;
using System.Text.Json.Nodes;
using Google.Protobuf;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;
using Mise.Server.Cooking;
using Mise.Server.Web;

namespace Mise.EndToEndTests;

/// <summary>The phone's calculators (<c>js/cook-calc.js</c>) against the server's: the same questions, the same answers.</summary>
[Collection(E2eCollection.Name)]
public class CookCalculatorTests(E2eFixture fixture)
{
    private static readonly JsonFormatter Json = new(JsonFormatter.Settings.Default.WithFormatDefaultValues(true));
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Australia/Brisbane");
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 6, 41, 13, TimeSpan.Zero);

    private static RoastProfile Profile(string name, int bench, int initial, string note, int rest) => new()
    {
        Id = name, Name = name, OvenC = 180, BenchMinutes = bench, InitialMinutes = initial, InitialNote = note, RestMinutes = rest,
        Timings =
        {
            new RoastTiming { Doneness = Doneness.Rare, MinutesPerKg = 17.5, TargetCoreC = 52 },
            new RoastTiming { Doneness = Doneness.MediumRare, MinutesPerKg = 22.25, TargetCoreC = 57 },
            new RoastTiming { Doneness = Doneness.WellDone, MinutesPerKg = 35, TargetCoreC = 74 },
        },
    };

    private static RecipeStep Step(string text, StepTimingKind kind = StepTimingKind.None, int minutes = 0, double perKg = 0, int plus = 0, RoastStage stage = RoastStage.Unspecified) =>
        new() { Text = text, Timing = new StepTiming { Kind = kind, Minutes = minutes, MinutesPerKg = perKg, PlusMinutes = plus, RoastStage = stage } };

    private static RecipeStep Heat(RecipeStep step, Appliance appliance, int celsius)
    {
        step.Appliance = appliance;
        step.Celsius = celsius;
        return step;
    }

    private static Ingredient Line(double? quantity, string unit, string name, string note = "")
    {
        var line = new Ingredient { Unit = unit, Name = name, Note = note };
        if (quantity is { } q) line.Quantity = q;
        return line;
    }

    private static Recipe Recipe(string profile, int prep, int cook, params RecipeStep[] method)
    {
        var recipe = new Recipe { Id = "r", Title = "r", Servings = 4, PrepMinutes = prep, CookMinutes = cook, RoastProfileId = profile };
        recipe.Method.AddRange(method);
        recipe.Ingredients.AddRange(
        [
            Line(500, "g", "beef mince"), Line(1.5, "tbsp", "olive oil"), Line(1, "", "onion", "diced"), Line(null, "", "salt and pepper"), Line(1.0 / 3, "cup", "cherry tomatoes"),
            Line(2.125, "kg", "potatoes"), Line(0.1, "tsp", "chilli"), Line(12.5, "ml", "radishes"), Line(400, "ml", "stock"), Line(7, "", "bay leaves"), Line(0.6, "l", "peaches"),
        ]);
        // A pick group: pumpkin and parsnip by default, carrots offered.
        foreach (var (name, picked) in new[] { ("pumpkin", true), ("Carrots", false), ("parsnip", true) })
        {
            var line = Line(300, "g", name);
            line.PickGroup = "Vegetables";
            line.PickedByDefault = picked;
            recipe.Ingredients.Insert(3, line);
        }

        // One or the other: thighs unless the breast is picked.
        foreach (var (name, picked) in new[] { ("chicken thighs", true), ("chicken breast", false) })
        {
            var line = Line(750, "g", name);
            line.PickGroup = "Chicken";
            line.PickOne = true;
            line.PickedByDefault = picked;
            recipe.Ingredients.Add(line);
        }

        return recipe;
    }

    private static IEnumerable<CookPlanInput> Cases()
    {
        var recipes = new (Recipe Recipe, RoastProfile? Profile)[]
        {
            (Recipe("", 15, 30, Step("Brown the minces in oil.", StepTimingKind.Fixed, 8), Step("Add the onions; stir."), Step("Simmer with stock and tomato", StepTimingKind.Fixed, 45)), null),
            (Recipe("", 0, 0, Step("Boil the potato."), Step("Season with pepper.")), null),
            (Recipe("", 5, 0), null),
            (Recipe("", 10, 0, Step("Heat the oven."), Step("Roast it.", StepTimingKind.PerKg, 0, 41.5, 12), Step("Rest.", StepTimingKind.Fixed, 10)), null),
            (Recipe("beef", 20, 0, Step("Take it out.", StepTimingKind.RoastGuide, stage: RoastStage.Bench), Step("Peel the potatoes.", StepTimingKind.Fixed, 15),
                Step("In it goes.", StepTimingKind.RoastGuide, stage: RoastStage.Oven), Step("Rest it.", StepTimingKind.RoastGuide, stage: RoastStage.Rest), Step("Gravy.", StepTimingKind.Fixed, 5)),
                Profile("beef", 60, 20, "220°C to brown", 20)),
            (Recipe("pork", 0, 300, Step("Straight in.", StepTimingKind.RoastGuide), Step("Crackle.")), Profile("pork", 0, 30, "hot for the crackling", 15)),
            (Recipe("lamb", 0, 0, Step("Bench.", StepTimingKind.RoastGuide, stage: RoastStage.Bench), Step("Carve.", StepTimingKind.PerKg, 0, 3, 0)), Profile("lamb", 0, 0, "", 0)),
            (Recipe("", 0, 0, Heat(Step("Bake.", StepTimingKind.Fixed, 40), Appliance.Oven, 180), Heat(Step("Grill.", StepTimingKind.Fixed, 5), Appliance.Oven, 240),
                Heat(Step("Air fry.", StepTimingKind.Fixed, 12), Appliance.AirFryer, 200)), null),
            (Recipe("", 0, 0, Step("A guide that's gone.", StepTimingKind.RoastGuide, stage: RoastStage.Oven), Step("Serve.", StepTimingKind.Fixed, 1)), null),
        };
        foreach (var (recipe, profile) in recipes)
        foreach (var servings in new[] { 0, 1, 3, 5, 7, 18 })
        foreach (var grams in CookPlanner.NeedsWeight(recipe) ? [100, 1250, 2600, 3333] : new[] { 0 })
        foreach (var doneness in profile is null ? [Doneness.Unspecified] : new[] { Doneness.Unspecified, Doneness.Rare, Doneness.WellDone })
        foreach (var serve in new DateTimeOffset?[] { null, Now.AddHours(1), new DateTimeOffset(2026, 12, 21, 8, 30, 0, TimeSpan.Zero) })
        foreach (var picks in servings is 1 or 7 ? new[] { null, Picks(" CARROTS ", "pumpkin", "gone", "Chicken Breast", "chicken thighs"), Picks() } : [null])
        {
            yield return new CookPlanInput(recipe, profile, servings, grams, doneness, serve, serve is null ? Now : null, Now, picks);
        }
    }

    private static IngredientPicks Picks(params string[] names)
    {
        var picks = new IngredientPicks();
        picks.Names.AddRange(names);
        return picks;
    }

    [Fact]
    public async Task The_phone_works_out_what_the_server_does()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/offline-cook.html");
        var cases = Cases().ToList();
        Assert.True(cases.Count > 300);
        var asked = new JsonArray([.. cases.Select(c => new JsonObject
        {
            ["recipe"] = JsonNode.Parse(Json.Format(c.Recipe)), ["profile"] = c.Profile is null ? null : JsonNode.Parse(Json.Format(c.Profile)), ["servings"] = c.Servings,
            ["grams"] = c.WeightGrams, ["doneness"] = JsonNode.Parse(Json.Format(new PlanRoastRequest { Doneness = c.Doneness }))!["doneness"]!.DeepClone(),
            ["serve"] = c.ServeTime?.ToUnixTimeMilliseconds(), ["start"] = c.StartTime?.ToUnixTimeMilliseconds(),
            ["picks"] = c.Picks is null ? null : JsonNode.Parse(Json.Format(c.Picks)),
        })]);
        var answered = JsonDocument.Parse(await page.EvaluateAsync<string>(
            """
            ([asked, now]) => {
              const c = window.miseCalc;
              return JSON.stringify(JSON.parse(asked).map((input) => {
                const p = c.plan(input);
                return { plan: p, rows: c.rows(p, input.profile).map((r) => `${r.time}|${r.title}|${r.sub}|${r.minutes}`), scale: c.scaleText(p), summary: c.summary(p, now),
                  late: c.lateWarning(p, now), amounts: p.ingredients.map((i) => c.amount(i)), from: p.ingredients.map((i) => c.scaledFrom(i, p.scale)) };
              }));
            }
            """, new object[] { asked.ToJsonString(), Now.ToUnixTimeMilliseconds() })).RootElement;

        for (var i = 0; i < cases.Count; i++)
        {
            var c = cases[i];
            var mine = CookPlanner.Plan(c);
            var theirs = answered[i];
            var at = $"case {i}: {c.Recipe.RoastProfileId} {c.Servings} {c.WeightGrams} {c.Doneness} {c.ServeTime}";
            var phone = JsonParser.Default.Parse<CookPlan>(theirs.GetProperty("plan").GetRawText());
            Assert.True(mine.Equals(phone), $"{at}\nserver {mine}\nphone  {phone}");
            Assert.Equal(CookPlanText.Rows(mine, c.Profile, Zone).Select(r => $"{r.Time}|{r.Title}|{r.Sub}|{r.Minutes}"), Texts(theirs, "rows"));
            Assert.Equal(CookPlanText.Scale(mine), theirs.GetProperty("scale").GetString());
            Assert.Equal(CookPlanText.Summary(mine, Zone, new DateOnly(2026, 12, 20)), theirs.GetProperty("summary").GetString());
            Assert.Equal(CookPlanText.LateWarning(mine, Now, Zone), theirs.GetProperty("late").GetString());
            Assert.Equal(mine.Ingredients.Select(CookText.Amount), Texts(theirs, "amounts"));
            Assert.Equal(mine.Ingredients.Select(x => CookText.ScaledFrom(x, mine.Scale)), Texts(theirs, "from"));
        }

        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task The_phone_cooks_a_whole_meal_as_the_server_does()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/offline-cook.html");
        Recipe Named(string title, Recipe recipe) { recipe.Id = recipe.Title = title; return recipe; }
        var sauce = Named("Pepper sauce", Recipe("", 5, 0, Step("Melt the onion."), Step("Simmer the stock.", StepTimingKind.Fixed, 12)));
        var mash = Named("Mash", Recipe("", 0, 40, Step("Boil the potatoes.", StepTimingKind.Fixed, 20), Step("Mash.", StepTimingKind.Fixed, 12)));
        var veg = Named("Vegetables", Recipe("", 0, 0, Heat(Step("In with it.", StepTimingKind.Fixed, 30), Appliance.Oven, 0), Heat(Step("Crisp.", StepTimingKind.Fixed, 30), Appliance.Oven, 200),
            Heat(Step("Zucchini.", StepTimingKind.Fixed, 15), Appliance.AirFryer, 180)));
        var pie = Named("Pie", Recipe("", 0, 0, Heat(Step("Bake.", StepTimingKind.Fixed, 70), Appliance.Oven, 190)));
        var mains = Cases().Where(c => c.Servings is 0 or 7).ToList();
        var asked = new JsonArray([.. mains.Select(c => new JsonObject
        {
            ["recipe"] = JsonNode.Parse(Json.Format(c.Recipe)), ["profile"] = c.Profile is null ? null : JsonNode.Parse(Json.Format(c.Profile)), ["servings"] = c.Servings,
            ["grams"] = c.WeightGrams, ["doneness"] = JsonNode.Parse(Json.Format(new PlanRoastRequest { Doneness = c.Doneness }))!["doneness"]!.DeepClone(),
            ["serve"] = c.ServeTime?.ToUnixTimeMilliseconds(), ["start"] = c.StartTime?.ToUnixTimeMilliseconds(),
            ["picks"] = c.Picks is null ? null : JsonNode.Parse(Json.Format(c.Picks)),
        })]);
        var dishes = new JsonArray([.. new[] { sauce, mash, veg, pie }.Select(r => new JsonObject { ["recipe"] = JsonNode.Parse(Json.Format(r)), ["profile"] = null, ["servings"] = 6 })]);
        var answered = JsonDocument.Parse(await page.EvaluateAsync<string>(
            """
            ([asked, dishes]) => {
              const c = window.miseCalc;
              return JSON.stringify(JSON.parse(asked).map((input) => {
                const p = c.together(input, JSON.parse(dishes));
                return { plan: p, rows: c.rows(p, input.profile).map((r) => `${r.time}|${r.title}|${r.sub}|${r.minutes}`), scale: c.scaleText(p), from: p.ingredients.map((i, n) => c.scaledFrom(i, c.scaleOf(p, n))), clashes: p.clashes.map((x) => c.clashText(x)) };
              }));
            }
            """, new object[] { asked.ToJsonString(), dishes.ToJsonString() })).RootElement;
        for (var i = 0; i < mains.Count; i++)
        {
            var mine = CookPlanner.Together(mains[i], [.. new[] { sauce, mash, veg, pie }.Select(r => mains[i] with { Recipe = r, Profile = null, Servings = 6, WeightGrams = 0, Doneness = Doneness.Unspecified, Picks = null })]);
            var phone = JsonParser.Default.Parse<CookPlan>(answered[i].GetProperty("plan").GetRawText());
            Assert.True(mine.Equals(phone), $"case {i}\nserver {mine}\nphone  {phone}");
            Assert.Equal(CookPlanText.Rows(mine, mains[i].Profile, Zone).Select(r => $"{r.Time}|{r.Title}|{r.Sub}|{r.Minutes}"), Texts(answered[i], "rows"));
            Assert.Equal(mine.Clashes.Select(x => CookPlanText.ClashText(x, Zone)), Texts(answered[i], "clashes"));
            Assert.Equal(CookPlanText.Scale(mine), answered[i].GetProperty("scale").GetString());
            Assert.Equal(mine.Ingredients.Select((x, n) => CookText.ScaledFrom(x, CookText.ScaleOf(mine, n))), Texts(answered[i], "from"));
        }

        await page.Context.CloseAsync();
    }

    [Fact]
    public async Task The_phone_cooks_a_meal_with_a_roast_dish_as_the_server_does()
    {
        var page = await fixture.SignInAsync("ashley");
        await page.GotoAsync(fixture.BaseUrl + "/offline-cook.html");
        Recipe Named(string title, Recipe recipe) { recipe.Id = recipe.Title = title; return recipe; }
        var sauce = Named("Pepper sauce", Recipe("", 5, 0, Step("Melt the onion."), Step("Simmer the stock.", StepTimingKind.Fixed, 12)));
        // A roast of its own beside the main, kept weighed on its planned dish (MealEntry.weight_grams).
        var lamb = Named("Lamb", Recipe("beef", 0, 0, Step("Bench it.", StepTimingKind.RoastGuide, stage: RoastStage.Bench), Heat(Step("In it goes.", StepTimingKind.RoastGuide, stage: RoastStage.Oven), Appliance.Oven, 180),
            Step("Rest.", StepTimingKind.RoastGuide, stage: RoastStage.Rest)));
        var lambProfile = Profile("beef", 30, 15, "230°C to brown", 15);
        var veg = Named("Vegetables", Recipe("", 0, 0, Heat(Step("Crisp.", StepTimingKind.Fixed, 30), Appliance.Oven, 200)));
        var mains = Cases().Where(c => c.Servings is 0 or 7 && c.Picks is null).ToList();
        CookPlanInput[] Dishes(CookPlanInput main) =>
        [
            main with { Recipe = sauce, Profile = null, Servings = 6, WeightGrams = 0, Doneness = Doneness.Unspecified, Picks = null },
            main with { Recipe = lamb, Profile = lambProfile, Servings = 6, WeightGrams = 1800, Doneness = Doneness.Rare, Picks = null },
            main with { Recipe = veg, Profile = null, Servings = 6, WeightGrams = 0, Doneness = Doneness.Unspecified, Picks = null },
        ];
        JsonObject Input(CookPlanInput c) => new()
        {
            ["recipe"] = JsonNode.Parse(Json.Format(c.Recipe)), ["profile"] = c.Profile is null ? null : JsonNode.Parse(Json.Format(c.Profile)), ["servings"] = c.Servings,
            ["grams"] = c.WeightGrams, ["doneness"] = JsonNode.Parse(Json.Format(new PlanRoastRequest { Doneness = c.Doneness }))!["doneness"]!.DeepClone(),
            ["serve"] = c.ServeTime?.ToUnixTimeMilliseconds(), ["start"] = c.StartTime?.ToUnixTimeMilliseconds(), ["picks"] = null,
        };
        var asked = new JsonArray([.. mains.Select(c => new JsonObject { ["main"] = Input(c), ["dishes"] = new JsonArray([.. Dishes(c).Select(Input)]) })]);
        var answered = JsonDocument.Parse(await page.EvaluateAsync<string>(
            """
            (asked) => {
              const c = window.miseCalc;
              return JSON.stringify(JSON.parse(asked).map((x) => {
                const p = c.together(x.main, x.dishes);
                return { plan: p, rows: c.rows(p, x.main.profile).map((r) => `${r.time}|${r.title}|${r.sub}|${r.minutes}`), clashes: p.clashes.map((y) => c.clashText(y)) };
              }));
            }
            """, asked.ToJsonString())).RootElement;
        for (var i = 0; i < mains.Count; i++)
        {
            var mine = CookPlanner.Together(mains[i], Dishes(mains[i]));
            // The lamb's oven is followed: on for it, or already there for the main's roast (or a clash with it).
            if (mains[i].Profile is null) Assert.Contains(mine.Heat, h => h.Dish == "Lamb");
            var phone = JsonParser.Default.Parse<CookPlan>(answered[i].GetProperty("plan").GetRawText());
            Assert.True(mine.Equals(phone), $"case {i}\nserver {mine}\nphone  {phone}");
            Assert.Equal(CookPlanText.Rows(mine, mains[i].Profile, Zone).Select(r => $"{r.Time}|{r.Title}|{r.Sub}|{r.Minutes}"), Texts(answered[i], "rows"));
            Assert.Equal(mine.Clashes.Select(x => CookPlanText.ClashText(x, Zone)), Texts(answered[i], "clashes"));
        }

        await page.Context.CloseAsync();
    }

    private static IEnumerable<string?> Texts(JsonElement element, string name) => element.GetProperty(name).EnumerateArray().Select(x => x.GetString());
}
