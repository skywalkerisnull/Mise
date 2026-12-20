using System.Globalization;
using Google.Protobuf.WellKnownTypes;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Cooking;

/// <summary>What one cook of a recipe is worked out from.</summary>
/// <param name="Servings">0 means the recipe's own.</param>
/// <param name="WeightGrams">Used only when <see cref="CookPlanner.NeedsWeight"/>.</param>
/// <param name="ServeTime">Work back from this. At most one of <paramref name="ServeTime"/> and <paramref name="StartTime"/>.</param>
/// <param name="StartTime">Work forward from this. With neither, the plan starts at <paramref name="Now"/>.</param>
public sealed record CookPlanInput(Recipe Recipe, RoastProfile? Profile, int Servings, int WeightGrams, Doneness Doneness,
    DateTimeOffset? ServeTime, DateTimeOffset? StartTime, DateTimeOffset Now);

/// <summary>
/// Turns a recipe into a cook plan: ingredients scaled to the servings, and every method step timed from its rule
/// (fixed, per kg, or a stage of the roast guide via <see cref="RoastCalculator"/>) and placed on the clock.
/// Roast guide steps are pinned to the roast's clock times; the others are walked back from the serve time, each
/// ending where the next one starts and never later than a pinned step's start. Pure: phase 5's cook sessions reuse it.
/// </summary>
public static class CookPlanner
{
    /// <summary>A weight is asked for when the recipe links a roast guide or has a per-kg step.</summary>
    /// <remarks>Roast guide steps need one only through the guide: without a guide they are untimed.</remarks>
    public static bool NeedsWeight(Recipe recipe) =>
        recipe.RoastProfileId.Length > 0 || recipe.Method.Any(s => s.Timing?.Kind == StepTimingKind.PerKg);

    public static Dictionary<string, string> Validate(CookPlanInput input)
    {
        var errors = new Dictionary<string, string>();
        if (input.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (NeedsWeight(input.Recipe) && input.WeightGrams is < 100 or > 15000) errors["weight_grams"] = "Weigh it between 0.1 and 15 kg.";
        if (input.Profile is { } profile && DonenessError(profile, input.Doneness) is { } doneness) errors["doneness"] = doneness;
        if (input.ServeTime is not null && input.StartTime is not null) errors["serve_time"] = "Give a serve time or a start time, not both.";
        return errors;
    }

    /// <summary>The field error for a doneness the guide has no timing for, or null when it is fine.</summary>
    public static string? DonenessError(RoastProfile profile, Doneness doneness) =>
        doneness != Doneness.Unspecified && profile.Timings.All(t => t.Doneness != doneness)
            ? $"This guide covers {string.Join(", ", profile.Timings.Select(t => RoastCalculator.DonenessName(t.Doneness).ToLowerInvariant()))}."
            : null;

    /// <summary>Works out the plan. Assumes <see cref="Validate"/> found nothing.</summary>
    public static CookPlan Plan(CookPlanInput input)
    {
        var recipe = input.Recipe;
        var servings = input.Servings > 0 ? input.Servings : recipe.Servings;
        var scale = recipe.Servings > 0 && servings > 0 ? (double)servings / recipe.Servings : 1;
        var grams = NeedsWeight(recipe) ? input.WeightGrams : 0;

        // The plan is the same shape whatever the clock says, so lay it out against the serve time; when working
        // forward, lay it out once against the start, measure the lead time, and lay it out again.
        if (input.ServeTime is { } serve) return Build(input, servings, scale, grams, serve);
        var start = input.StartTime ?? input.Now;
        var trial = Build(input, servings, scale, grams, start);
        var lead = trial.ServeTime.ToDateTimeOffset() - trial.StartTime.ToDateTimeOffset();
        return Build(input, servings, scale, grams, start + lead);
    }

    /// <summary>
    /// A meal of several recipes, all ready at the same time: each planned as it would be alone against the one serve time, their steps
    /// taken in clock order (each recipe's own order kept, the earlier dish first on a tie) and renumbered, their ingredients one
    /// recipe after another. Working forward, the longest recipe sets the serve time. The roast, weight, scale and servings are the main's.
    /// </summary>
    public static CookPlan Together(CookPlanInput main, IReadOnlyList<CookPlanInput> dishes)
    {
        if (dishes.Count == 0) return Plan(main);
        List<CookPlanInput> inputs = [main, .. dishes];
        var start = main.StartTime ?? main.Now;
        var serve = main.ServeTime ?? inputs.Select(i => Plan(i with { ServeTime = null, StartTime = start }).ServeTime.ToDateTimeOffset()).Max();
        var plans = inputs.Select(i => Plan(i with { ServeTime = serve, StartTime = null })).ToList();

        var meal = plans[0].Clone();
        meal.Steps.Clear();
        meal.Ingredients.Clear();
        var firstIngredient = new int[plans.Count];
        for (var d = 0; d < plans.Count; d++)
        {
            firstIngredient[d] = meal.Ingredients.Count;
            meal.Ingredients.AddRange(plans[d].Ingredients);
            meal.Dishes.Add(new CookPlanDish
            {
                RecipeId = plans[d].RecipeId, Title = inputs[d].Recipe.Title, Servings = plans[d].Servings, Scale = plans[d].Scale, IngredientCount = plans[d].Ingredients.Count,
            });
        }

        var next = new int[plans.Count];
        while (true)
        {
            var d = -1;
            for (var i = 0; i < plans.Count; i++)
            {
                if (next[i] < plans[i].Steps.Count && (d < 0 || plans[i].Steps[next[i]].StartTime.ToDateTimeOffset() < plans[d].Steps[next[d]].StartTime.ToDateTimeOffset())) d = i;
            }

            if (d < 0) break;
            var step = plans[d].Steps[next[d]++].Clone();
            step.Number = meal.Steps.Count + 1;
            step.Dish = inputs[d].Recipe.Title;
            for (var i = 0; i < step.IngredientIndexes.Count; i++) step.IngredientIndexes[i] += firstIngredient[d];
            meal.Steps.Add(step);
        }

        var begins = plans.Min(p => p.StartTime.ToDateTimeOffset());
        meal.StartTime = Timestamp.FromDateTimeOffset(begins);
        meal.TotalMinutes = (int)Math.Round((serve - begins).TotalMinutes, MidpointRounding.AwayFromZero);
        return meal;
    }

    private static CookPlan Build(CookPlanInput input, int servings, double scale, int grams, DateTimeOffset serve)
    {
        var recipe = input.Recipe;
        var profile = recipe.RoastProfileId.Length > 0 ? input.Profile : null;
        var roast = profile is null ? null : RoastCalculator.Plan(profile, grams, input.Doneness, serve);

        var steps = recipe.Method.Select((s, i) => Time(i + 1, s, profile, roast, grams)).ToList();

        // Walk back from the serve time, last step first.
        var cursor = serve;
        var starts = new DateTimeOffset[steps.Count];
        for (var i = steps.Count - 1; i >= 0; i--)
        {
            if (steps[i].Pinned is { } pinned)
            {
                starts[i] = pinned;
                if (pinned < cursor) cursor = pinned;
            }
            else
            {
                cursor = cursor.AddMinutes(-steps[i].Step.Minutes);
                starts[i] = cursor;
            }
        }

        var timed = steps.Select((s, i) => (s, i)).Where(x => x.s.Pinned is not null || x.s.Step.Minutes > 0).Select(x => x.i).ToList();
        var planStart = serve;
        foreach (var i in timed) if (starts[i] < planStart) planStart = starts[i];
        if (roast is not null)
        {
            foreach (var r in roast.Steps)
            {
                var at = r.StartTime.ToDateTimeOffset();
                if (at < planStart) planStart = at;
            }
        }

        var prepAndCook = Math.Max(0, recipe.PrepMinutes) + Math.Max(0, recipe.CookMinutes);
        if (prepAndCook > (serve - planStart).TotalMinutes) planStart = serve.AddMinutes(-prepAndCook);

        // Untimed steps before the first timed one start with the plan.
        var firstTimed = timed.Count > 0 ? timed[0] : steps.Count;
        for (var i = 0; i < firstTimed; i++) starts[i] = planStart;

        var plan = new CookPlan
        {
            RecipeId = recipe.Id,
            Servings = servings,
            Scale = scale,
            Roast = roast,
            StartTime = Timestamp.FromDateTimeOffset(planStart),
            ServeTime = Timestamp.FromDateTimeOffset(serve),
            TotalMinutes = (int)Math.Round((serve - planStart).TotalMinutes, MidpointRounding.AwayFromZero),
            WeightGrams = grams,
            Doneness = roast?.Doneness ?? Doneness.Unspecified,
        };
        plan.Ingredients.AddRange(recipe.Ingredients.Select(i => Scale(i, scale)));
        var ingredientsByStep = StepIngredients.Assign(recipe.Ingredients, recipe.Method.Select(s => s.Text).ToList());
        for (var i = 0; i < steps.Count; i++)
        {
            steps[i].Step.StartTime = Timestamp.FromDateTimeOffset(starts[i]);
            steps[i].Step.IngredientIndexes.AddRange(ingredientsByStep[i]);
            plan.Steps.Add(steps[i].Step);
        }

        return plan;
    }

    private sealed record Timed(CookStep Step, DateTimeOffset? Pinned);

    private static Timed Time(int number, RecipeStep source, RoastProfile? profile, RoastPlan? roast, int grams)
    {
        var timing = source.Timing ?? new StepTiming { Kind = StepTimingKind.None };
        var step = new CookStep { Number = number, Text = source.Text, Timing = timing };
        switch (timing.Kind)
        {
            case StepTimingKind.Fixed:
                step.Minutes = timing.Minutes;
                break;
            case StepTimingKind.PerKg:
                step.Minutes = (int)Math.Round(timing.MinutesPerKg * grams / 1000.0 + timing.PlusMinutes, MidpointRounding.AwayFromZero);
                step.TimingNote = PerKgNote(timing.MinutesPerKg, grams, timing.PlusMinutes);
                break;
            case StepTimingKind.RoastGuide when profile is not null && roast is not null:
                var stage = timing.RoastStage == RoastStage.Unspecified ? RoastStage.Oven : timing.RoastStage;
                var byKind = roast.Steps.ToDictionary(s => s.Kind);
                RoastStep? pin;
                switch (stage)
                {
                    case RoastStage.Bench:
                        step.Minutes = profile.BenchMinutes;
                        // No bench time: the stage is empty, at the moment it would end (the oven going in).
                        pin = byKind.GetValueOrDefault(RoastStepKind.Bench) ?? byKind.GetValueOrDefault(RoastStepKind.Initial) ?? byKind[RoastStepKind.Roast];
                        break;
                    case RoastStage.Rest:
                        step.Minutes = profile.RestMinutes;
                        pin = byKind[RoastStepKind.Rest];
                        break;
                    default:
                        step.Minutes = roast.OvenMinutes;
                        pin = byKind.GetValueOrDefault(RoastStepKind.Initial) ?? byKind[RoastStepKind.Roast];
                        var perKg = profile.Timings.First(t => t.Doneness == roast.Doneness).MinutesPerKg;
                        step.TimingNote = PerKgNote(perKg, grams, profile.InitialMinutes);
                        break;
                }

                return new Timed(step, pin.StartTime.ToDateTimeOffset());
        }

        // A roast guide step whose recipe no longer links a guide is untimed (minutes stay 0).
        return new Timed(step, null);
    }

    private static string PerKgNote(double minutesPerKg, int grams, int plus)
    {
        var note = $"{minutesPerKg.ToString("0.##", CultureInfo.InvariantCulture)} min per kg × {(grams / 1000.0).ToString("0.###", CultureInfo.InvariantCulture)} kg";
        return plus > 0 ? $"{note} + {plus} min" : note;
    }

    private static Ingredient Scale(Ingredient source, double scale)
    {
        var line = source.Clone();
        if (line.HasQuantity) line.Quantity = Math.Round(line.Quantity * scale, 4, MidpointRounding.AwayFromZero);
        return line;
    }
}
