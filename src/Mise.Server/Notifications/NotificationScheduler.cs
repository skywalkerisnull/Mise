using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Cooking;
using Mise.Server.Data;
using Mise.Server.Plans;
using Mise.Server.Recipes;
using Mise.Server.Web;

namespace Mise.Server.Notifications;

/// <summary>
/// Works out which timed notifications are due at a moment and sends them (each once, through the log in
/// <see cref="NotificationSender"/>): start-by for today's and tomorrow's planned meals with a serve time, worked back
/// with the same planner the Cook tab uses; thaw reminders for planned freezer meals, by each person's lead; and, for
/// active cook sessions and kitchen timers, timers that are done and heat changes that are due.
/// </summary>
public sealed class NotificationScheduler(MiseDbContext db, NotificationSender sender, MealServings servings, CookSessionStore sessions,
    IConfiguration configuration, ILogger<NotificationScheduler> log)
{
    private const short Planned = (short)MealEntryStatus.Planned;

    /// <summary>Sends whatever is due at <paramref name="now"/>. Returns how many notifications were sent.</summary>
    public async Task<int> RunOnceAsync(DateTimeOffset now, CancellationToken ct)
    {
        // PostgreSQL keeps instants in UTC, and Npgsql takes only UTC offsets.
        now = now.ToUniversalTime();
        // With nobody to send to there's nothing to work out.
        if (!await db.PushSubscriptions.AnyAsync(s => s.Enabled, ct)) return 0;
        var zone = Weeks.Zone(configuration);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var sent = 0;
        sent += await StartByAsync(now, today, zone, ct);
        sent += await ThawAsync(now, today, zone, ct);
        sent += await CookingAsync(now, zone, ct);
        return sent;
    }

    private async Task<int> StartByAsync(DateTimeOffset now, DateOnly today, TimeZoneInfo zone, CancellationToken ct)
    {
        var haveOn = await sender.HaveOnAsync(NotificationKinds.StartBy, ct);
        if (haveOn.Count == 0) return 0;
        var meals = await db.MealEntries.AsNoTracking().Include(m => m.Eaters).Include(m => m.Cooks).Include(m => m.FreezerBatch)
            .Where(m => m.Date >= today && m.Date <= today.AddDays(1) && m.Status == Planned && !m.Cooked && m.WithEntryId == null
                // A freezer meal is started by the recipe that finishes it; with none there's nothing to start.
                && ((m.Kind == (short)MealKind.Recipe && m.RecipeId != null) || (m.Kind == (short)MealKind.Freezer && m.FreezerBatch!.FinishRecipeId != null))
                && m.ServeTime != null
                // Being cooked already: cook mode says what's next.
                && !db.CookSessions.Any(s => s.MealEntryId == m.Id && s.State == CookSessionEntity.Active))
            .AsSplitQuery()
            .ToListAsync(ct);
        if (meals.Count == 0) return 0;
        var eating = await servings.ResolveAsync(meals, ct);
        var sent = 0;
        foreach (var meal in meals)
        {
            var serve = ServeTimes.At(meal.Date, meal.ServeTime!.Value, zone);
            var mealServings = meal.Kind == (short)MealKind.Freezer ? MealServings.FinishServings(meal, eating[meal.Id]) : MealServings.ServingsOf(meal, eating[meal.Id]);
            if (await StartAsync(meal, mealServings, serve, zone, now, ct) is not { } first) continue;
            foreach (var (due, headsUp) in NotificationRules.StartByTimes(first.Start))
            {
                if (!NotificationRules.IsDue(due, now, NotificationRules.Grace(NotificationKinds.StartBy))) continue;
                var title = meal.Title;
                var what = first.Title == "Start" ? first.Sub : first.Title;
                var payload = headsUp
                    ? new PushPayload($"Start {title} in 15 minutes", $"Start by {first.Time}{(what.Length > 0 ? $": {what}" : "")}. Eat at {NotificationRules.Clock(serve, zone)}.", "/cook", $"start-{meal.Id}")
                    : new PushPayload($"Time to start {title}", $"{(what.Length > 0 ? what + ". " : "")}Eat at {NotificationRules.Clock(serve, zone)}.", "/cook", $"start-{meal.Id}");
                foreach (var person in NotificationRules.Recipients([.. meal.Cooks.Select(c => c.PersonId)], haveOn))
                {
                    if (await sender.SendOnceAsync(person, NotificationKinds.StartBy, meal.Id.ToString(), due, payload, ct)) sent++;
                }
            }
        }

        return sent;
    }

    /// <summary>The first thing to do for a meal served at <paramref name="serve"/>, as the Cook tab works it out; null when it can't (a roast with no weight kept).</summary>
    private async Task<TimelineRow?> StartAsync(MealEntryEntity meal, int mealServings, DateTimeOffset serve, TimeZoneInfo zone, DateTimeOffset now, CancellationToken ct)
    {
        if (await CookPlanSource.LoadAsync(db, MealCooking.RecipeToCook(meal)!.Value, ct) is not var (recipe, profile)) return null;
        // A roast is worked back from the weight kept on the meal; without one it waits for the start sheet.
        var grams = 0;
        var doneness = profile is null ? Doneness.Unspecified : RoastCalculator.DefaultDoneness(profile);
        if (CookPlanner.NeedsWeight(recipe))
        {
            if (MealRoasts.Stored(meal.WeightGrams, meal.Doneness, profile) is not { } roast) return null;
            (grams, doneness) = (roast.Grams, roast.Doneness);
        }

        var input = new CookPlanInput(recipe, profile, mealServings + meal.ExtraToFreeze, grams, doneness, serve, null, now, IngredientPicking.Load(meal.Picks));
        if (CookPlanner.Validate(input).Count > 0) return null;
        try
        {
            var (dishes, _) = await CookPlanSource.DishesAsync(db, meal.Id, ct);
            var each = mealServings > 0 ? mealServings : recipe.Servings;
            var plan = CookPlanner.Together(input, [.. dishes.Select(d => CookPlanSource.Input(input, d, each))]);
            return CookPlanText.Rows(plan, profile, zone).FirstOrDefault();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            log.LogWarning(e, "Couldn't work out when to start meal {Meal}", meal.Id);
            return null;
        }
    }

    private async Task<int> ThawAsync(DateTimeOffset now, DateOnly today, TimeZoneInfo zone, CancellationToken ct)
    {
        var haveOn = await sender.HaveOnAsync(NotificationKinds.Thaw, ct);
        if (haveOn.Count == 0) return 0;
        var meals = await db.MealEntries.AsNoTracking().Include(m => m.Cooks).Include(m => m.With).ThenInclude(w => w!.Cooks)
            .Where(m => m.Date >= today && m.Date <= today.AddDays(ThawLeadSetting.MaxDays) && m.Status == Planned && !m.Cooked
                && m.Kind == (short)MealKind.Freezer)
            .AsSplitQuery()
            .ToListAsync(ct);
        if (meals.Count == 0) return 0;
        var leads = (await db.NotificationPreferences.AsNoTracking().Where(p => p.Kind == NotificationKinds.Thaw.Id && haveOn.Contains(p.PersonId)).ToListAsync(ct))
            .ToDictionary(p => p.PersonId, p => new ThawLeadSetting(p.LeadDays ?? ThawLeadSetting.Default.DaysBefore, p.LeadTime ?? ThawLeadSetting.Default.Time));
        var sent = 0;
        foreach (var meal in meals)
        {
            // A dish is cooked by its meal's cooks.
            var cooks = (meal.With?.Cooks ?? meal.Cooks).Select(c => c.PersonId).ToList();
            var mealStart = ServeTimes.At(meal.Date, TimeOnly.MinValue, zone);
            foreach (var person in NotificationRules.Recipients(cooks, haveOn))
            {
                var due = NotificationRules.ThawAt(meal.Date, leads.GetValueOrDefault(person, ThawLeadSetting.Default), zone);
                // Past the meal's own day it's too late to thaw it.
                if (!NotificationRules.IsDue(due, now, NotificationRules.Grace(NotificationKinds.Thaw)) || now >= mealStart.AddDays(1)) continue;
                var payload = new PushPayload($"Move the {NotificationRules.InSentence(meal.Title)} to the fridge",
                    $"It's for {NotificationRules.When(meal.Date, (MealSlot)meal.Slot, today)}, so it has time to thaw.",
                    $"/plan/{Weeks.ToText(Weeks.StartOf(meal.Date))}/day/{Weeks.ToText(meal.Date)}", $"thaw-{meal.Id}");
                if (await sender.SendOnceAsync(person, NotificationKinds.Thaw, meal.Id.ToString(), due, payload, ct)) sent++;
            }
        }

        return sent;
    }

    private async Task<int> CookingAsync(DateTimeOffset now, TimeZoneInfo zone, CancellationToken ct)
    {
        var haveOn = await sender.HaveOnAsync(NotificationKinds.CookTimers, ct);
        if (haveOn.Count == 0) return 0;
        var grace = NotificationRules.Grace(NotificationKinds.CookTimers);
        var since = now - grace;
        var sent = 0;

        var active = await db.CookSessions.AsNoTracking().Include(s => s.Cooks).Include(s => s.Timers)
            .Where(s => s.State == CookSessionEntity.Active)
            .AsSplitQuery()
            .ToListAsync(ct);
        var cooksOf = active.ToDictionary(s => s.Id, s => (IReadOnlyCollection<Guid>)[.. s.Cooks.Select(c => c.PersonId)]);
        foreach (var session in active)
        {
            CookPlan plan;
            try
            {
                plan = await sessions.PlanAsync(session.Id, ct);
            }
            catch (Grpc.Core.RpcException)
            {
                continue; // gone meanwhile
            }

            var url = $"/cook/sessions/{session.Id}";
            var recipients = NotificationRules.Recipients(cooksOf[session.Id], haveOn);
            foreach (var timer in session.Timers.Where(t => t.State == CookSessionTimerEntity.Running && t.EndsAt is { } end && end > since && end <= now))
            {
                var label = timer.Label.Length > 0 ? timer.Label
                    : timer.StepNumber is { } n && n >= 1 && n <= plan.Steps.Count ? $"Step {n}" : "A timer";
                var step = timer.StepNumber is { } s && s >= 1 && s <= plan.Steps.Count ? plan.Steps[s - 1].Text : "";
                var payload = new PushPayload($"{label} is done", step.Length > 0 ? step : RecipeTitle(plan), url, $"timer-{timer.Id}");
                foreach (var person in recipients)
                {
                    if (await sender.SendOnceAsync(person, NotificationKinds.CookTimers, $"timer:{timer.Id}", timer.EndsAt!.Value, payload, ct)) sent++;
                }
            }

            var source = await CookPlanSource.LoadAsync(db, session.RecipeId, ct);
            foreach (var alert in NotificationRules.CookAlerts(plan, source?.Profile).Where(a => NotificationRules.IsDue(a.At, now, grace)))
            {
                var payload = new PushPayload(alert.Title, alert.Body.Length > 0 ? $"{alert.Body}: now ({NotificationRules.Clock(alert.At, zone)})." : $"Now ({NotificationRules.Clock(alert.At, zone)}).",
                    url, $"heat-{session.Id}");
                foreach (var person in recipients)
                {
                    if (await sender.SendOnceAsync(person, NotificationKinds.CookTimers, $"{session.Id}:{alert.Key}", alert.At, payload, ct)) sent++;
                }
            }
        }

        var kitchen = await db.KitchenTimers.AsNoTracking()
            .Where(t => t.State == KitchenTimerEntity.Running && t.EndsAt != null && t.EndsAt > since && t.EndsAt <= now)
            .ToListAsync(ct);
        foreach (var timer in kitchen)
        {
            // A session's timer goes to its cooks; one from the Cook tab to whoever set it, or everyone when that's not known.
            IReadOnlyCollection<Guid> named = timer.CookSessionId is { } sid && cooksOf.TryGetValue(sid, out var c) ? c
                : timer.CreatedBy is { } by ? [by] : [];
            var url = timer.CookSessionId is { } session ? $"/cook/sessions/{session}" : "/cook";
            var payload = new PushPayload($"{(timer.Label.Length > 0 ? timer.Label : "Your timer")} is done", "Kitchen timer.", url, $"timer-{timer.Id}");
            foreach (var person in NotificationRules.Recipients(named, haveOn))
            {
                if (await sender.SendOnceAsync(person, NotificationKinds.CookTimers, $"kitchen:{timer.Id}", timer.EndsAt!.Value, payload, ct)) sent++;
            }
        }

        return sent;
    }

    private static string RecipeTitle(CookPlan plan) => plan.Steps.FirstOrDefault()?.Dish is { Length: > 0 } dish ? dish : "Cook mode";
}
