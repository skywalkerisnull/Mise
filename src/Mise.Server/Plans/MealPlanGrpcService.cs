using System.Security.Claims;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Coles;
using Mise.Server.Data;
using Mise.Server.Household;
using Mise.Server.Infrastructure;
using Mise.Server.Recipes;

namespace Mise.Server.Plans;

/// <summary>Hand-written handlers behind the generated <c>MealPlanService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class MealPlanGrpcService(MiseDbContext db, TimeProvider clock, IConfiguration configuration, IOptions<ColesOptions> coles, PersonDirectory people, MealServings servings, MealCooking cooking,
    Notifications.NotificationQueue notices) : MealPlanService.MealPlanServiceBase
{
    private const short Planned = (short)MealEntryStatus.Planned;
    private const short Candidate = (short)MealEntryStatus.Candidate;
    private const short Skipped = (short)MealEntryStatus.Skipped;
    private const short RecipeKind = (short)MealKind.Recipe;
    private const short LeftoversKind = (short)MealKind.Leftovers;
    private const short FreezerKind = (short)MealKind.Freezer;
    private const int MaxEaters = 20;
    private const long ColesSendLock = 0x4D697365_436F6C65; // "MiseCole"

    public override async Task<GetWeekResponse> GetWeek(GetWeekRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var end = start.AddDays(6);
        var me = Caller(context).Subject;
        var entries = await db.MealEntries.AsNoTracking()
            .Include(m => m.Recipe)
            .Include(m => m.FreezerBatch).ThenInclude(b => b!.FinishRecipe)
            .Include(m => m.TakeawayPlace)
            .Include(m => m.LeftoversOf)
            .Include(m => m.With).ThenInclude(w => w!.Cooks)
            .Include(m => m.Votes).ThenInclude(v => v.Person)
            .Include(m => m.Eaters)
            .Include(m => m.Cooks)
            .Where(m => m.Date >= start && m.Date <= end)
            .OrderBy(m => m.Date).ThenBy(m => m.Slot).ThenBy(m => m.PlacedAt).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .AsSplitQuery()
            .ToListAsync(context.CancellationToken);

        var leftovers = await LeftoversFromAsync(entries.Where(e => e.Kind == RecipeKind).Select(e => e.Id).ToList(), context.CancellationToken);
        var eating = await servings.ResolveAsync(entries, context.CancellationToken);
        var warnings = await servings.WarningsAsync(entries, eating, context.CancellationToken);
        var week = new Week { WeekStart = Weeks.ToText(start) };
        week.Entries.AddRange(entries.Select(e => ToContract(e, me, leftovers, eating[e.Id], warnings[e.Id])));
        var shopped = await db.ShoppedWeeks.AsNoTracking().FirstOrDefaultAsync(w => w.WeekStart == start, context.CancellationToken);
        if (shopped is not null) week.ShoppedTime = Timestamp.FromDateTimeOffset(shopped.ShoppedAt);
        return new GetWeekResponse { Week = week };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateMealEntryResponse> CreateMealEntry(CreateMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var entry = request.Entry ?? throw RpcErrors.Invalid("entry", "An entry is required.");
        var errors = new Dictionary<string, string>();
        Guid? withId = null;
        if (entry.WithEntryId.Length > 0)
        {
            // A dish goes where its meal is, whatever the request says.
            var main = Guid.TryParse(entry.WithEntryId, out var mainId) ? await db.MealEntries.AsNoTracking().FirstOrDefaultAsync(m => m.Id == mainId, ct) : null;
            if (main is null) throw RpcErrors.Invalid("with_entry_id", NoSuchMeal);
            withId = main.Id;
            entry.Date = Weeks.ToText(main.Date);
            entry.Slot = (MealSlot)main.Slot;
            if (entry.Status == MealEntryStatus.Candidate) errors["status"] = "A dish is part of a planned meal, not voted on.";
            if (entry.FreezerCook) errors["freezer_cook"] = "Cook for the freezer as a meal of its own.";
        }

        if (!System.Enum.IsDefined(entry.Course)) errors["course"] = "Choose entrée, main, sauce, side or dessert.";
        if (!Weeks.TryParse(entry.Date, out var date)) errors["date"] = "Give the day as YYYY-MM-DD.";
        if (!MealSlots.IsSlot(entry.Slot)) errors["slot"] = MealSlots.Choose;
        if (entry.Status is not (MealEntryStatus.Unspecified or MealEntryStatus.Planned or MealEntryStatus.Candidate)) errors["status"] = "Unknown status.";
        if (entry.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (entry.ExtraToFreeze is < 0 or > 100) errors["extra_to_freeze"] = "Extra to freeze must be between 0 and 100.";
        var eaterIds = await EaterIdsAsync(entry.EaterIds, errors, ct);
        if (PicksProblem(entry.Picks) is { } picksProblem) errors["picks"] = picksProblem;
        if (entry.WeightGrams != 0 && !MealRoasts.IsWeight(entry.WeightGrams)) errors["weight_grams"] = MealRoasts.WeightProblem;
        if (!System.Enum.IsDefined(entry.Doneness)) errors["doneness"] = "Unknown doneness.";
        if (!ServeTimes.TryParse(entry.ServeTime, out var serveTime)) errors["serve_time"] = ServeTimes.Problem;
        else if (serveTime is not null && withId is not null) errors["serve_time"] = "A dish is served with its meal: set the meal's time.";

        var (kind, kindErrors) = MealKinds.Resolve(entry);
        foreach (var (field, message) in kindErrors) errors.TryAdd(field, message);
        if (entry.Picks is not null && kind != MealKind.Recipe) errors.TryAdd("picks", NotPickable);
        if (entry.WeightGrams != 0 && kind != MealKind.Recipe) errors.TryAdd("weight_grams", MealRoasts.NoWeight);
        Guid recipeId = default, batchId = default, sourceId = default, placeId = default;
        switch (kind)
        {
            case MealKind.Recipe when !Guid.TryParse(entry.RecipeId, out recipeId):
                errors["recipe_id"] = "That recipe doesn't exist.";
                break;
            case MealKind.Freezer when !Guid.TryParse(entry.FreezerBatchId, out batchId):
                errors["freezer_batch_id"] = "That freezer meal doesn't exist.";
                break;
            case MealKind.Leftovers when !Guid.TryParse(entry.LeftoversOfEntryId, out sourceId):
                errors["leftovers_of_entry_id"] = NoSuchMeal;
                break;
            case MealKind.Takeaway when !Guid.TryParse(entry.TakeawayPlaceId, out placeId):
                errors["takeaway_place_id"] = "That place doesn't exist.";
                break;
        }

        if (entry.FreezerCook)
        {
            // Cooked just for the freezer: a planned recipe nobody eats, for its portions to freeze.
            if (kind != MealKind.Recipe) errors.TryAdd("freezer_cook", "Only a recipe can be cooked just for the freezer.");
            if (entry.Status == MealEntryStatus.Candidate) errors.TryAdd("status", "Cooking for the freezer is planned, not voted on.");
            if (entry.ExtraToFreeze < 1) errors.TryAdd("extra_to_freeze", "Say how many portions to freeze.");
            if (entry.EaterIds.Count > 0) errors.TryAdd("eater_ids", "Nobody eats a meal cooked just for the freezer.");
            if (entry.Servings > 0) errors.TryAdd("servings", "A meal cooked just for the freezer serves nobody: set the portions to freeze.");
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var status = entry.Status == MealEntryStatus.Candidate ? Candidate : Planned;
        var entity = new MealEntryEntity
        {
            Id = Guid.CreateVersion7(),
            Date = date,
            Slot = (short)entry.Slot,
            Status = status,
            ShoppingWeek = Weeks.StartOf(date),
            Kind = (short)kind,
            Note = kind == MealKind.Note ? "" : entry.Note.Trim(),
            WithEntryId = withId,
            Course = (short)entry.Course,
            ExtraToFreeze = entry.ExtraToFreeze,
            FreezerCook = entry.FreezerCook,
            ServingsOverride = entry.Servings > 0 ? entry.Servings : null,
            ServeTime = serveTime,
            Eaters = [.. eaterIds.Select(p => new MealEntryEaterEntity { PersonId = p })],
            CreatedBy = Caller(context).Subject,
            CreatedAt = clock.GetUtcNow(),
            PlacedAt = clock.GetUtcNow(),
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (withId is { } servedWith)
        {
            // Locked so the meal can't move or go while a dish is being added to it.
            var main = await LockAsync(servedWith, ct) ?? throw RpcErrors.Invalid("with_entry_id", NoSuchMeal);
            if (main.Status != Planned) throw RpcErrors.FailedPrecondition("Dishes can only be added to a planned meal.");
            if (main.FreezerCook) throw RpcErrors.FailedPrecondition("Nobody eats a meal cooked just for the freezer, so nothing goes with it.");
            if (main.WithEntryId is not null) throw RpcErrors.Invalid("with_entry_id", "That's a dish itself: add this to the meal it goes with.");
            (entity.Date, entity.Slot, entity.ShoppingWeek) = (main.Date, main.Slot, Weeks.StartOf(main.Date));
        }

        FreezerBatchEntity? fromFreezer = null;
        if (kind == MealKind.Freezer)
        {
            var batch = await db.FreezerBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, ct)
                ?? throw RpcErrors.Invalid("freezer_batch_id", "That freezer meal doesn't exist.");
            entity.FreezerBatchId = batch.Id;
            entity.Title = batch.Name;
            if (batch.Portions == 0 || entity.ServingsOverride > batch.Portions) throw ShortOf(batch);
            fromFreezer = batch;
        }
        else if (kind == MealKind.Leftovers)
        {
            // Locked so the meal can't be removed while its leftovers are being added.
            var source = await LockAsync(sourceId, ct) ?? throw RpcErrors.Invalid("leftovers_of_entry_id", NoSuchMeal);
            if (LeftoversRules.CheckSource((MealKind)source.Kind, (MealEntryStatus)source.Status, source.Date, date) is { } problem)
            {
                throw RpcErrors.Invalid("leftovers_of_entry_id", problem);
            }

            var sourceTitle = source.RecipeId is { } id
                ? await db.Recipes.Where(r => r.Id == id).Select(r => r.Title).FirstOrDefaultAsync(ct) ?? source.Title
                : source.Title;
            entity.LeftoversOfEntryId = source.Id;
            entity.Title = LeftoversRules.Title(sourceTitle);
        }
        else if (kind == MealKind.Takeaway)
        {
            var place = await db.TakeawayPlaces.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId, ct)
                ?? throw RpcErrors.Invalid("takeaway_place_id", "That place doesn't exist.");
            entity.TakeawayPlaceId = place.Id;
            entity.Title = place.Name;
        }
        else if (kind == MealKind.Note)
        {
            entity.Title = entry.Note.Trim();
        }
        else
        {
            var recipe = await db.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == recipeId, ct)
                ?? throw RpcErrors.Invalid("recipe_id", "That recipe doesn't exist.");
            entity.RecipeId = recipe.Id;
            entity.Recipe = null;
            entity.Title = recipe.Title;
            entity.Picks = IngredientPicking.Store(entry.Picks);
            if (entry.WeightGrams != 0)
            {
                await CheckRoastAsync(entity, entry.WeightGrams, entry.Doneness, ct);
                (entity.WeightGrams, entity.Doneness) = (entry.WeightGrams, (short)entry.Doneness);
            }
            if (entity.Course == 0) entity.Course = recipe.Course;
            else if (recipe.Course == 0)
            {
                // Said once, it's remembered.
                await db.Recipes.Where(r => r.Id == recipe.Id && r.Course == 0).ExecuteUpdateAsync(u => u.SetProperty(r => r.Course, entity.Course), ct);
            }
        }

        if (withId is not null && entity.Course == 0) entity.Course = (short)Contracts.Recipes.V1.Course.Side;

        db.MealEntries.Add(entity);
        await db.SaveChangesAsync(ct);
        if (fromFreezer is not null && status == Planned)
        {
            // Saved first, so who's eating sees it in its slot. Typed servings were checked above; otherwise
            // it takes what who's eating needs, as far as the batch goes.
            var target = await TargetAsync(entity, ct);
            entity.PortionsTaken = Math.Min(target, fromFreezer.Portions);
            await TakeFromFreezerAsync(fromFreezer.Id, entity.PortionsTaken, ct, fromFreezer.Name);
            await db.SaveChangesAsync(ct);
        }

        // Named eaters leave the other meals in the slot; a freezer meal there gives back what they'd have had.
        await servings.ReconcileFreezerAsync([(entity.Date, entity.Slot)], ct);
        await tx.CommitAsync(ct);
        if (status == Candidate) Notify(Notifications.PlanActivityKind.Suggested, entity.Id, context);
        return new CreateMealEntryResponse { Entry = await ContractAsync(await LoadAsync(entity.Id, ct), Caller(context).Subject, ct) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<PlanMealAcrossDaysResponse> PlanMealAcrossDays(PlanMealAcrossDaysRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var errors = new Dictionary<string, string>();
        var isRecipe = request.RecipeId.Length > 0;
        Guid recipeId = default, batchId = default;
        if (isRecipe == request.FreezerBatchId.Length > 0) errors["recipe_id"] = "Choose one recipe or one freezer meal.";
        else if (isRecipe && !Guid.TryParse(request.RecipeId, out recipeId)) errors["recipe_id"] = "That recipe doesn't exist.";
        else if (!isRecipe && !Guid.TryParse(request.FreezerBatchId, out batchId)) errors["freezer_batch_id"] = "That freezer meal doesn't exist.";

        var days = new List<BatchDay>();
        foreach (var day in request.Days)
        {
            if (!Weeks.TryParse(day.Date, out var date)) errors["days"] = "Give each day as YYYY-MM-DD.";
            else if (!MealSlots.IsSlot(day.Slot)) errors["days"] = MealSlots.Choose;
            else days.Add(new BatchDay(date, day.Slot));
        }

        var ordered = MealBatches.Order(days);
        if (!errors.ContainsKey("days") && MealBatches.CheckDays(ordered) is { } dayProblem) errors["days"] = dayProblem;
        if (request.Cooking is not (BatchCooking.Unspecified or BatchCooking.CookOnce or BatchCooking.EachTime)) errors["cooking"] = "Say whether to cook once or each time.";
        if (request.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (request.ExtraToFreeze is < 0 or > 100) errors["extra_to_freeze"] = "Extra to freeze must be between 0 and 100.";
        if (request.ExtraToFreeze > 0 && !isRecipe) errors["extra_to_freeze"] = "Only a recipe you cook can have extra to freeze.";
        var note = request.Note.Trim();
        if (note.Length > MealKinds.NoteMax) errors["note"] = "Keep the note under 200 characters.";
        if (PicksProblem(request.Picks) is { } picksProblem) errors["picks"] = picksProblem;
        else if (request.Picks is not null && !isRecipe) errors["picks"] = NotPickable;
        var eaterIds = await EaterIdsAsync(request.EaterIds, errors, ct);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var now = clock.GetUtcNow();
        var subject = Caller(context).Subject;
        MealEntryEntity New(BatchDay day, short kind, string title) => new()
        {
            Id = Guid.CreateVersion7(),
            Date = day.Date,
            Slot = (short)day.Slot,
            Status = Planned,
            ShoppingWeek = Weeks.StartOf(day.Date),
            Kind = kind,
            Title = title,
            Note = note,
            ServingsOverride = request.Servings > 0 ? request.Servings : null,
            Eaters = [.. eaterIds.Select(p => new MealEntryEaterEntity { PersonId = p })],
            CreatedBy = subject,
            CreatedAt = now,
            PlacedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var entities = new List<MealEntryEntity>();
        var cooking = BatchCooking.Unspecified;
        if (isRecipe)
        {
            var recipe = await db.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == recipeId, ct)
                ?? throw RpcErrors.Invalid("recipe_id", "That recipe doesn't exist.");
            var cookOnce = request.Cooking == BatchCooking.CookOnce || (request.Cooking == BatchCooking.Unspecified && recipe.Batchable);
            cooking = cookOnce ? BatchCooking.CookOnce : BatchCooking.EachTime;
            if (cookOnce && MealBatches.CookOnceProblem(ordered) is { } problem) throw RpcErrors.Invalid("days", problem);

            MealEntryEntity? cooked = null;
            foreach (var day in MealBatches.Plan(MealKind.Recipe, cookOnce, ordered))
            {
                if (day.Role == BatchRole.Leftovers)
                {
                    var leftovers = New(day.Day, LeftoversKind, LeftoversRules.Title(recipe.Title));
                    leftovers.LeftoversOfEntryId = cooked!.Id;
                    entities.Add(leftovers);
                    continue;
                }

                var meal = New(day.Day, RecipeKind, recipe.Title);
                meal.RecipeId = recipe.Id;
                meal.Picks = IngredientPicking.Store(request.Picks);
                // Extra to freeze goes on the day it's cooked (the first, when cooked each time).
                meal.ExtraToFreeze = cooked is null ? request.ExtraToFreeze : 0;
                cooked ??= meal;
                entities.Add(meal);
            }

            // The cooking day first, so its leftovers have it to point at.
            db.MealEntries.Add(entities[0]);
            await db.SaveChangesAsync(ct);
            db.MealEntries.AddRange(entities.Skip(1));
            await db.SaveChangesAsync(ct);
        }
        else
        {
            var batch = await db.FreezerBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, ct)
                ?? throw RpcErrors.Invalid("freezer_batch_id", "That freezer meal doesn't exist.");
            foreach (var day in ordered)
            {
                var meal = New(day, FreezerKind, batch.Name);
                meal.FreezerBatchId = batch.Id;
                entities.Add(meal);
            }

            // Saved first, so who's eating sees each in its slot; then every day's portions come out together, or none do.
            db.MealEntries.AddRange(entities);
            await db.SaveChangesAsync(ct);
            var eating = await servings.ResolveAsync(entities, ct);
            var needed = entities.Select(e => e.ServingsOverride ?? eating[e.Id].Needed).ToList();
            var left = await db.FreezerBatches.Where(b => b.Id == batch.Id).Select(b => b.Portions).FirstAsync(ct);
            if (MealBatches.FreezerShort(batch.Name, left, needed, ordered.All(d => d.Slot == MealSlot.Dinner)) is { } shortOf)
            {
                throw RpcErrors.FailedPrecondition(shortOf);
            }

            for (var i = 0; i < entities.Count; i++) entities[i].PortionsTaken = needed[i];
            await TakeFromFreezerAsync(batch.Id, needed.Sum(), ct, batch.Name);
            await db.SaveChangesAsync(ct);
        }

        // Named eaters leave the other meals in each slot; a freezer meal there gives back what they'd have had.
        await servings.ReconcileFreezerAsync(entities.Select(e => (e.Date, e.Slot)).Distinct(), ct);
        await tx.CommitAsync(ct);

        var response = new PlanMealAcrossDaysResponse { Cooking = cooking };
        foreach (var entity in entities) response.Entries.Add(await ContractAsync(await LoadAsync(entity.Id, ct), subject, ct));
        if (cooking == BatchCooking.CookOnce)
        {
            response.CookServings = MealBatches.CookServings(response.Entries.Select(e => e.Servings), request.ExtraToFreeze);
        }

        return response;
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<PlanSavedMealResponse> PlanSavedMeal(PlanSavedMealRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var errors = new Dictionary<string, string>();
        if (!Weeks.TryParse(request.Date, out var date)) errors["date"] = "Give the day as YYYY-MM-DD.";
        if (!MealSlots.IsSlot(request.Slot)) errors["slot"] = MealSlots.Choose;
        if (request.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (request.ExtraToFreeze is < 0 or > 100) errors["extra_to_freeze"] = "Extra to freeze must be between 0 and 100.";
        var eaterIds = await EaterIdsAsync(request.EaterIds, errors, ct);
        var saved = Guid.TryParse(request.SavedMealId, out var savedId)
            ? await db.SavedMeals.AsNoTracking().Include(m => m.Dishes).ThenInclude(d => d.Recipe).FirstOrDefaultAsync(m => m.Id == savedId, ct) : null;
        if (saved is null) errors["saved_meal_id"] = "That saved meal doesn't exist.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        static Contracts.Recipes.V1.Course CourseOf(SavedMealDishEntity d) => (Contracts.Recipes.V1.Course)(d.Course != 0 ? d.Course : d.Recipe?.Course ?? 0);
        var dishes = SavedMealRules.MainFirst([.. saved!.Dishes.OrderBy(d => d.Position)], CourseOf);
        if (dishes.Count == 0) throw RpcErrors.FailedPrecondition($"{saved.Name} has nothing in it.");
        if (request.ExtraToFreeze > 0 && dishes[0].RecipeId is null) throw RpcErrors.Invalid("extra_to_freeze", "Only a recipe you cook can have extra to freeze.");

        var now = clock.GetUtcNow();
        var subject = Caller(context).Subject;
        var entities = dishes.Select((d, i) => new MealEntryEntity
        {
            Id = Guid.CreateVersion7(),
            Date = date,
            Slot = (short)request.Slot,
            Status = Planned,
            ShoppingWeek = Weeks.StartOf(date),
            Kind = d.RecipeId is null ? (short)MealKind.Note : RecipeKind,
            RecipeId = d.RecipeId,
            Title = d.Recipe?.Title ?? d.Title,
            Course = CourseOf(d) is var course && course == 0 && i > 0 ? (short)Contracts.Recipes.V1.Course.Side : (short)course,
            ServingsOverride = i == 0 && request.Servings > 0 ? request.Servings : null,
            ExtraToFreeze = i == 0 ? request.ExtraToFreeze : 0,
            Eaters = i == 0 ? [.. eaterIds.Select(p => new MealEntryEaterEntity { PersonId = p })] : [],
            CreatedBy = subject,
            CreatedAt = now,
            PlacedAt = now,
        }).ToList();
        foreach (var dish in entities.Skip(1)) dish.WithEntryId = entities[0].Id;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.MealEntries.Add(entities[0]);
        await db.SaveChangesAsync(ct);
        db.MealEntries.AddRange(entities.Skip(1));
        await db.SaveChangesAsync(ct);
        // Named eaters leave the other meals in the slot; a freezer meal there gives back what they'd have had.
        await servings.ReconcileFreezerAsync([(entities[0].Date, entities[0].Slot)], ct);
        await tx.CommitAsync(ct);

        var response = new PlanSavedMealResponse();
        foreach (var entity in entities) response.Entries.Add(await ContractAsync(await LoadAsync(entity.Id, ct), subject, ct));
        return response;
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteMealEntryResponse> DeleteMealEntry(DeleteMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var entry = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        var dishes = await DishesAsync(id, ct);
        await RefuseIfLeftoversAsync([id, .. dishes.Select(d => d.Id)], ct);
        // The dishes first: they point at the meal.
        await db.MealEntries.Where(m => m.WithEntryId == id).ExecuteDeleteAsync(ct);
        if (await db.MealEntries.Where(m => m.Id == id).ExecuteDeleteAsync(ct) == 0) throw RpcErrors.NotFound("Meal");

        // Planned freezer meals that weren't eaten go back in the freezer.
        await PutBackAsync([entry, .. dishes], ct);

        // Its eaters go back to the others in the slot.
        await servings.ReconcileFreezerAsync([(entry.Date, entry.Slot)], ct);
        await tx.CommitAsync(ct);
        return new DeleteMealEntryResponse();
    }

    public override async Task<VoteForMealEntryResponse> VoteForMealEntry(VoteForMealEntryRequest request, ServerCallContext context)
    {
        var caller = Caller(context);
        // Find (or link) the voter's person first: claiming may reset the change tracker.
        var person = await people.EnsureCallerAsync(context.GetHttpContext().User, context.CancellationToken);
        var entry = await LoadAsync(ParseId(request.Id), context.CancellationToken);
        if (entry.Status != Candidate) throw RpcErrors.FailedPrecondition("Only options up for a vote can be voted on.");

        var existing = entry.Votes.FirstOrDefault(v => v.VoterSubject == caller.Subject);
        if (existing is not null)
        {
            // Voting again for the same option withdraws the vote.
            entry.Votes.Remove(existing);
        }
        else
        {
            // One vote per person per day and slot: move it here from any sibling option.
            await db.MealVotes
                .Where(v => v.VoterSubject == caller.Subject
                    && db.MealEntries.Any(m => m.Id == v.EntryId && m.Id != entry.Id && m.Date == entry.Date && m.Slot == entry.Slot && m.Status == Candidate))
                .ExecuteDeleteAsync(context.CancellationToken);
            entry.Votes.Add(new MealVoteEntity { VoterSubject = caller.Subject, VoterName = caller.Name, PersonId = person.Id, Person = person, CreatedAt = clock.GetUtcNow() });
        }

        await db.SaveChangesAsync(context.CancellationToken);
        // A vote cast is news; one withdrawn isn't.
        if (existing is null) Notify(Notifications.PlanActivityKind.Voted, entry.Id, context);
        return new VoteForMealEntryResponse { Entry = await ContractAsync(entry, caller.Subject, context.CancellationToken) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<ChooseMealEntryResponse> ChooseMealEntry(ChooseMealEntryRequest request, ServerCallContext context)
    {
        var entry = await LoadAsync(ParseId(request.Id), context.CancellationToken);
        if (entry.Status != Candidate) throw RpcErrors.FailedPrecondition("That meal is already planned.");

        await using var tx = await db.Database.BeginTransactionAsync(context.CancellationToken);
        if (entry.Kind == LeftoversKind)
        {
            // The meal they come from may have changed since the leftovers were suggested.
            var source = entry.LeftoversOfEntryId is { } sourceId ? await LockAsync(sourceId, context.CancellationToken) : null;
            var problem = source is null
                ? "The meal these leftovers came from isn't on the plan any more."
                : LeftoversRules.CheckSource((MealKind)source.Kind, (MealEntryStatus)source.Status, source.Date, entry.Date);
            if (problem is not null) throw RpcErrors.FailedPrecondition(problem);
        }

        await db.MealEntries
            .Where(m => m.Id != entry.Id && m.Date == entry.Date && m.Slot == entry.Slot && m.Status == Candidate)
            .ExecuteDeleteAsync(context.CancellationToken);
        entry.Status = Planned;
        // Chosen, it joins the end of the slot's planned meals.
        entry.PlacedAt = clock.GetUtcNow();
        // An option was never bought for: once chosen it's bought in its own week.
        entry.ShoppingWeek = Weeks.StartOf(entry.Date);
        entry.Votes.Clear();
        await db.SaveChangesAsync(context.CancellationToken);
        if (entry.FreezerBatchId is { } batchId)
        {
            // Planned now, so it takes what who's eating needs: typed servings in full, else as far as the batch goes.
            var batch = await db.FreezerBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, context.CancellationToken);
            var target = await TargetAsync(entry, context.CancellationToken);
            if (batch is null || batch.Portions == 0 || entry.ServingsOverride > batch.Portions)
            {
                throw batch is null ? RpcErrors.FailedPrecondition($"{entry.Title} is no longer in the freezer.") : ShortOf(batch, failedPrecondition: true);
            }

            entry.PortionsTaken = Math.Min(target, batch.Portions);
            await TakeFromFreezerAsync(batchId, entry.PortionsTaken, context.CancellationToken, entry.Title);
            await db.SaveChangesAsync(context.CancellationToken);
        }

        // Planned now, its named eaters leave the other meals in the slot.
        await servings.ReconcileFreezerAsync([(entry.Date, entry.Slot)], context.CancellationToken);
        await tx.CommitAsync(context.CancellationToken);
        Notify(Notifications.PlanActivityKind.Chosen, entry.Id, context);
        return new ChooseMealEntryResponse { Entry = await ContractAsync(entry, Caller(context).Subject, context.CancellationToken) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CookMealEntryResponse> CookMealEntry(CookMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var entry = await LoadAsync(ParseId(request.Id), ct);
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.Status != Planned) throw RpcErrors.FailedPrecondition("Pick an option before cooking it.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already marked cooked.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await cooking.MarkCookedAsync(entry, entry.ExtraToFreeze, entry.Date, ct);

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new CookMealEntryResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    public override async Task<GetShoppingListResponse> GetShoppingList(GetShoppingListRequest request, ServerCallContext context) =>
        new() { ShoppingList = await ShoppingListAsync(ParseWeek(request.WeekStart, "week_start"), context) };

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SendToColesResponse> SendToColes(SendToColesRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        if (!coles.Value.Enabled) throw RpcErrors.FailedPrecondition("The Coles integration is turned off.");
        var ct = context.CancellationToken;
        // One send at a time, so two parents pressing at once don't both send the same packs.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({ColesSendLock})", ct);
        if (request.Again) await db.ColesSends.Where(s => s.WeekStart == start).ExecuteDeleteAsync(ct);

        var trolley = (await ShoppingListAsync(start, context)).ColesTrolley;
        if (trolley.Lines.Count == 0)
            throw RpcErrors.FailedPrecondition(trolley.Sent.Count > 0 ? "It's all been sent to Coles already." : "There's nothing to send to Coles yet.");

        var now = clock.GetUtcNow();
        var by = Caller(context).Subject;
        foreach (var line in trolley.Lines)
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO coles_sends (week_start, stockcode, name, quantity, sent_by, sent_at) VALUES ({start}, {line.Stockcode}, {line.Name}, {line.Quantity}, {by}, {now}) ON CONFLICT (week_start, stockcode) DO UPDATE SET quantity = coles_sends.quantity + excluded.quantity, name = excluded.name, sent_by = excluded.sent_by, sent_at = excluded.sent_at",
                ct);
        }

        await tx.CommitAsync(ct);
        return new SendToColesResponse { Url = ColesTrolleyLink.Url(trolley.Lines, coles.Value.PartnerHost), Lines = { trolley.Lines } };
    }

    private async Task<ShoppingList> ShoppingListAsync(DateOnly start, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        // By the week each meal is bought for, not its date: a meal moved out of a shopped week stays here.
        var meals = await db.MealEntries.AsNoTracking()
            .Where(m => m.ShoppingWeek == start && m.Status == Planned)
            .Include(m => m.Recipe!).ThenInclude(r => r.Ingredients)
            // A freezer meal's finishing recipe is bought for.
            .Include(m => m.FreezerBatch).ThenInclude(b => b!.FinishRecipe).ThenInclude(r => r!.Ingredients)
            .Include(m => m.TakeawayPlace)
            .Include(m => m.LeftoversOf)
            .Include(m => m.With).ThenInclude(w => w!.Cooks)
            .Include(m => m.Eaters)
            .Include(m => m.Cooks)
            .OrderBy(m => m.Date).ThenBy(m => m.Slot).ThenBy(m => m.PlacedAt).ThenBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .AsSplitQuery()
            .ToListAsync(ct);
        var planned = meals.Where(m => m.Kind == RecipeKind && m.RecipeId != null).ToList();
        var plannedIds = planned.Select(m => m.Id).ToList();
        // A freezer meal buys only what finishes it, for its servings; never leftovers.
        var finishing = meals.Where(m => m.Kind == FreezerKind && m.FreezerBatch?.FinishRecipe is not null).ToList();
        var leftovers = await db.MealEntries.AsNoTracking()
            .Where(m => m.Status == Planned && m.Kind == LeftoversKind && m.LeftoversOfEntryId != null && plannedIds.Contains(m.LeftoversOfEntryId.Value))
            .OrderBy(m => m.Date).ThenBy(m => m.Slot).ThenBy(m => m.CreatedAt)
            .ToListAsync(ct);
        var eating = await servings.ResolveAsync([.. meals, .. leftovers.Where(l => meals.All(m => m.Id != l.Id))], ct);
        var servingsToBuy = ShoppingSources.ServingsToBuy(start, planned.Concat(finishing).Concat(leftovers).Select(m => new ShoppingCandidate(
            m.Id, (MealKind)m.Kind, (MealEntryStatus)m.Status, m.ShoppingWeek, m.LeftoversOfEntryId, m.Kind == FreezerKind ? MealServings.FinishServings(m, eating[m.Id]) : eating[m.Id].Servings,
            m.ExtraToFreeze, Finished: m.FreezerBatch?.FinishRecipe is not null)));
        var leftoversOf = leftovers.ToLookup(r => r.LeftoversOfEntryId!.Value,
            r => new LeftoversUse { EntryId = r.Id.ToString(), Date = Weeks.ToText(r.Date), Servings = eating[r.Id].Servings });
        var warnings = await servings.WarningsAsync(meals, eating, ct);
        var ticks = await db.ShoppingChecks.AsNoTracking()
            .Where(c => c.WeekStart == start)
            .ToDictionaryAsync(c => c.ItemKey, c => c.Checked, StringComparer.Ordinal, ct);
        var pantry = await db.PantryItems.AsNoTracking().OrderBy(p => p.Location).ToListAsync(ct);
        var garden = (short)Contracts.Pantry.V1.PantryLocation.Garden;
        var checks = new Pantry.ShoppingChecks(
            pantry.Where(p => p.Location != garden || p.InSeason).Select(p => (p.Name, Pantry.PantryGrpcService.LocationName(p.Location))),
            pantry.Where(p => p.Location == garden && !p.InSeason).Select(p => p.Name),
            Pantry.PantryStaples.Default);

        var links = await db.ProductLinks.AsNoTracking().ToListAsync(ct);
        var products = new Products.ProductChooser(links);

        // A meal nobody is home for buys nothing.
        var items = ShoppingListBuilder.Build(meals.Where(m => servingsToBuy.GetValueOrDefault(m.Id) > 0).Select(m =>
        {
            var source = m.Recipe ?? m.FreezerBatch!.FinishRecipe!;
            var recipe = source.ToContract();
            return new ShoppingListBuilder.PlannedRecipe(recipe.Title, recipe.Servings, servingsToBuy[m.Id], recipe.Ingredients, m.Id.ToString(), source.Id,
                m.Recipe is null ? null : IngredientPicking.Load(m.Picks));
        }), products);

        var list = new ShoppingList { WeekStart = Weeks.ToText(start) };
        var me = Caller(context).Subject;
        list.Meals.AddRange(meals.Select(m => new ShoppingMeal
        {
            Entry = ToContract(m, me, m.Kind == RecipeKind ? leftoversOf : null, eating[m.Id], warnings[m.Id]),
            ServingsToBuy = servingsToBuy.GetValueOrDefault(m.Id),
        }));
        var shopped = await db.ShoppedWeeks.AsNoTracking().FirstOrDefaultAsync(w => w.WeekStart == start, ct);
        if (shopped is not null)
        {
            list.ShoppedTime = Timestamp.FromDateTimeOffset(shopped.ShoppedAt);
            list.ShoppedVia = (ShoppedVia)shopped.Via;
        }

        foreach (var item in items)
        {
            (item.Check, item.OnHand) = checks.Classify(item.Name);
            item.Answered = ticks.TryGetValue(item.Key, out var ticked);
            item.Checked = item.Answered ? ticked : item.Check == ShoppingItemCheck.OnHand;
            list.Items.Add(item);
        }

        // Parents push the list to Coles; children only look.
        if (coles.Value.Enabled && context.GetHttpContext().User.HasClaim(MiseRoles.ClaimType, MiseRoles.Parent))
        {
            var sent = await db.ColesSends.AsNoTracking().Where(s => s.WeekStart == start).OrderBy(s => s.Name).ThenBy(s => s.Stockcode)
                .Select(s => new ColesTrolleyLine { Stockcode = s.Stockcode, Name = s.Name, Quantity = s.Quantity }).ToListAsync(ct);
            list.ColesTrolley = ColesTrolleyLink.Build(list.Items, sent);
        }

        return list;
    }

    public override async Task<SetShoppingItemCheckedResponse> SetShoppingItemChecked(SetShoppingItemCheckedRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        // Sorted, so two people answering for the same items at once lock them in the same order.
        string[] keys = [.. request.Keys.Append(request.Key).Select(k => k.Trim()).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (keys.Length == 0 || keys.Any(k => k.Length > 200)) throw RpcErrors.Invalid("key", "Name the item to tick off.");
        if (keys.Length > 500) throw RpcErrors.Invalid("keys", "That's too many items at once.");

        // Idempotent, and safe if two people tick the same item at once. Unticking is stored too, so it
        // can override "we have it" when the pantry is running low.
        var now = clock.GetUtcNow();
        var isChecked = request.Checked;
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO shopping_checks (week_start, item_key, checked, checked_at) SELECT {start}, k, {isChecked}, {now} FROM unnest({keys}) AS k ON CONFLICT (week_start, item_key) DO UPDATE SET checked = excluded.checked, checked_at = excluded.checked_at",
            context.CancellationToken);

        return new SetShoppingItemCheckedResponse();
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SkipMealEntryResponse> SkipMealEntry(SkipMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        var reason = request.Reason.Trim();
        if (reason.Length > 200) throw RpcErrors.Invalid("reason", "Keep the reason to 200 characters.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Locked so leftovers can't be added to it, or it be removed, while it's being skipped.
        var locked = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        if (locked.Status != Planned) throw RpcErrors.FailedPrecondition("Only planned meals can be skipped.");
        var dishes = await DishesAsync(id, ct);
        await RefuseIfLeftoversAsync([id, .. dishes.Select(d => d.Id)], ct);

        // Freezer meals that weren't had go back in the freezer, as they do when removed.
        await PutBackAsync([locked, .. dishes], ct);

        var entry = await LoadAsync(id, ct);
        foreach (var skipped in dishes.Prepend(entry))
        {
            if (skipped is { Cooked: false, FreezerBatchId: not null }) skipped.PortionsTaken = 0;
            skipped.Status = Skipped;
            skipped.Reason = reason;
        }

        await db.SaveChangesAsync(ct);
        // A skipped meal is nobody's dinner: its eaters go back to the others in the slot.
        await servings.ReconcileFreezerAsync([(entry.Date, entry.Slot)], ct);
        await tx.CommitAsync(ct);
        return new SkipMealEntryResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<MoveMealEntryResponse> MoveMealEntry(MoveMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        var errors = new Dictionary<string, string>();
        if (!Weeks.TryParse(request.Date, out var toDate)) errors["date"] = "Give the day as YYYY-MM-DD.";
        if (!MealSlots.IsSlot(request.Slot)) errors["slot"] = MealSlots.Choose;
        var reason = request.Reason.Trim();
        if (reason.Length > 200) errors["reason"] = "Keep the reason to 200 characters.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Locked so leftovers can't be added to it, or it be removed, while it moves.
        var locked = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        if (locked.WithEntryId is not null) throw RpcErrors.FailedPrecondition("It moves with the meal it's part of: move that instead.");
        var today = Weeks.Today(clock, configuration);
        var from = Min(Min(locked.Date, toDate), today).AddDays(-LeftoversRules.MaxDays);
        var until = Max(Max(locked.Date, toDate), today).AddDays(21);
        var rows = await db.MealEntries
            .Where(m => m.Date >= from && m.Date <= until && m.Status != Skipped)
            .ToListAsync(ct);
        // The planner moves whole meals; their dishes go along after.
        var dishes = rows.Where(r => r.WithEntryId is not null).ToLookup(r => r.WithEntryId!.Value);
        var items = rows.Where(r => r.WithEntryId is null).Select(r => new PlanItem(r.Id, r.Date, (MealSlot)r.Slot, (MealKind)r.Kind, (MealEntryStatus)r.Status, r.LeftoversOfEntryId)).ToList();

        MovePlan plan;
        try
        {
            plan = MovePlanner.Plan(id, toDate, request.Slot, request.Swap, items, today, rows.ToDictionary(r => r.Id, r => r.Title));
        }
        catch (MoveRefusedException refused)
        {
            throw RpcErrors.FailedPrecondition(refused.Message);
        }

        plan = plan with { Moves = [.. plan.Moves.SelectMany(m => dishes[m.Id].Select(d => new Relocation(d.Id, m.Date, m.Slot)).Prepend(m))] };
        CheckDishLeftovers(rows, plan.Moves);
        if (plan.Moves.Count > 0)
        {
            var byId = rows.ToDictionary(r => r.Id);
            var moving = plan.Moves.Select(m => m.Id).ToList();
            var oldWeeks = plan.Moves.Select(m => byId[m.Id].ShoppingWeek).Distinct().ToList();
            var shopped = (await db.ShoppedWeeks.Where(w => oldWeeks.Contains(w.WeekStart)).Select(w => w.WeekStart).ToListAsync(ct)).ToHashSet();
            // Who's eating changes in every slot a meal leaves or lands in.
            var touched = plan.Moves.SelectMany(m => new[] { (byId[m.Id].Date, byId[m.Id].Slot), (m.Date, (short)m.Slot) }).ToHashSet();
            var placedAt = clock.GetUtcNow();

            foreach (var move in plan.Moves)
            {
                var row = byId[move.Id];
                if (row.Status == Candidate)
                {
                    // One vote per person per day and slot: a vote already cast on another option there stands.
                    var slot = (short)move.Slot;
                    await db.MealVotes
                        .Where(v => v.EntryId == row.Id && db.MealVotes.Any(o => o.VoterSubject == v.VoterSubject && o.EntryId != row.Id
                            && db.MealEntries.Any(m => m.Id == o.EntryId && m.Date == move.Date && m.Slot == slot && m.Status == Candidate && !moving.Contains(m.Id))))
                        .ExecuteDeleteAsync(ct);
                }

                // A bought meal stays on the list it was bought on; otherwise it's bought for in its new week.
                row.ShoppingWeek = ShoppingWeeks.AfterMove(row.ShoppingWeek, move.Date, shopped.Contains(row.ShoppingWeek),
                    ShoppingWeeks.IsBought((MealKind)row.Kind, (MealEntryStatus)row.Status));
                row.Date = move.Date;
                row.Slot = (short)move.Slot;
                // It joins the end of its new slot (meals moved together keep their order: ties go by when they were added).
                row.PlacedAt = placedAt;
            }

            var entry = byId[id];
            entry.MovedFrom = locked.Date;
            entry.Reason = reason;
            // A planned meal landing on an open vote settles it, as choosing would.
            var closed = plan.ClosedCandidates.ToList();
            if (closed.Count > 0) await db.MealEntries.Where(m => closed.Contains(m.Id)).ExecuteDeleteAsync(ct);
            await db.SaveChangesAsync(ct);
            await servings.ReconcileFreezerAsync(touched, ct);
        }

        await tx.CommitAsync(ct);
        return new MoveMealEntryResponse { Entry = await ContractAsync(await LoadAsync(id, ct), Caller(context).Subject, ct) };
    }

    /// <summary>Refuses a move that would leave a dish's leftovers (or a dish that is leftovers) outside their 1 to 6 days.</summary>
    private static void CheckDishLeftovers(List<MealEntryEntity> rows, IReadOnlyList<Relocation> moves)
    {
        var byId = rows.ToDictionary(r => r.Id);
        var moved = moves.ToDictionary(m => m.Id, m => m.Date);
        foreach (var row in rows)
        {
            if (row.LeftoversOfEntryId is not { } sourceId || !byId.TryGetValue(sourceId, out var source)) continue;
            if (row.WithEntryId is null && source.WithEntryId is null) continue; // the planner's to check
            if (!moved.ContainsKey(row.Id) && !moved.ContainsKey(sourceId)) continue;
            if (LeftoversRules.CheckSource((MealKind)source.Kind, (MealEntryStatus)source.Status, moved.GetValueOrDefault(sourceId, source.Date),
                    moved.GetValueOrDefault(row.Id, row.Date)) is not null)
            {
                throw RpcErrors.FailedPrecondition($"{row.Title}: {char.ToLowerInvariant(MovePlanner.LeftoversWindow[0])}{MovePlanner.LeftoversWindow[1..]}");
            }
        }
    }

    /// <summary>The dishes served with a meal, tracked.</summary>
    private async Task<List<MealEntryEntity>> DishesAsync(Guid id, CancellationToken ct) =>
        await db.MealEntries.Where(m => m.WithEntryId == id).OrderBy(m => m.PlacedAt).ThenBy(m => m.Id).ToListAsync(ct);

    private async Task RefuseIfLeftoversAsync(List<Guid> ids, CancellationToken ct)
    {
        // Leftovers that are themselves part of the meal go with it.
        var leftoversOn = await db.MealEntries.Where(m => m.LeftoversOfEntryId != null && ids.Contains(m.LeftoversOfEntryId.Value) && !ids.Contains(m.Id))
            .OrderBy(m => m.Date).Select(m => (DateOnly?)m.Date).FirstOrDefaultAsync(ct);
        if (leftoversOn is { } day) throw RpcErrors.FailedPrecondition(LeftoversRules.InUseMessage(day));
    }

    /// <summary>Puts back the portions planned, uneaten freezer meals took.</summary>
    private async Task PutBackAsync(IEnumerable<MealEntryEntity> entries, CancellationToken ct)
    {
        foreach (var entry in entries.Where(e => e is { Status: Planned, Cooked: false, PortionsTaken: > 0, FreezerBatchId: not null }).OrderBy(e => e.FreezerBatchId))
        {
            var portions = entry.PortionsTaken;
            await db.FreezerBatches.Where(b => b.Id == entry.FreezerBatchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.Portions, b => Math.Min(100, b.Portions + portions)), ct);
        }
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;

    private static DateOnly Max(DateOnly a, DateOnly b) => a > b ? a : b;

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SetMealEntryEatersResponse> SetMealEntryEaters(SetMealEntryEatersRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        var errors = new Dictionary<string, string>();
        if (request.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        var eaterIds = await EaterIdsAsync(request.EaterIds, errors, ct);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Locked so a planned freezer meal's portions move once, whoever else changes it.
        _ = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        var entry = await LoadAsync(id, ct);
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.FreezerCook) throw RpcErrors.FailedPrecondition("Nobody eats a meal cooked just for the freezer: change its portions instead.");

        // Changed in place: a row kept is the same tracked row.
        entry.Eaters.RemoveAll(x => !eaterIds.Contains(x.PersonId));
        entry.Eaters.AddRange(eaterIds.Where(p => entry.Eaters.All(x => x.PersonId != p)).Select(p => new MealEntryEaterEntity { EntryId = entry.Id, PersonId = p }));
        entry.ServingsOverride = request.Servings > 0 ? request.Servings : null;
        await db.SaveChangesAsync(ct);

        if (entry is { Status: Planned, Cooked: false, FreezerBatchId: { } batchId })
        {
            // Explicit: more portions come out of the batch (refused when it's short), fewer go back.
            var target = await TargetAsync(entry, ct);
            var more = target - entry.PortionsTaken;
            if (more > 0)
            {
                await TakeFromFreezerAsync(batchId, more, ct, entry.FreezerBatch?.Name ?? entry.Title);
            }
            else if (more < 0)
            {
                await db.FreezerBatches.Where(b => b.Id == batchId)
                    .ExecuteUpdateAsync(u => u.SetProperty(b => b.Portions, b => Math.Min(100, b.Portions - more)).SetProperty(b => b.UpdatedAt, clock.GetUtcNow()), ct);
            }

            entry.PortionsTaken = target;
            await db.SaveChangesAsync(ct);
        }

        // The others in the slot gain or lose the people this meal named.
        await servings.ReconcileFreezerAsync([(entry.Date, entry.Slot)], ct);
        await tx.CommitAsync(ct);
        return new SetMealEntryEatersResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    // Anyone in the household may: what's picked is a suggestion like a vote, and the class policy still needs a member.
    public override async Task<SetMealEntryPicksResponse> SetMealEntryPicks(SetMealEntryPicksRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        if (PicksProblem(request.Picks) is { } problem) throw RpcErrors.Invalid("picks", problem);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        _ = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        var entry = await LoadAsync(id, ct);
        if (entry.Kind != RecipeKind || entry.RecipeId is null) throw RpcErrors.Invalid("picks", NotPickable);
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already cooked.");

        entry.Picks = IngredientPicking.Store(request.Picks);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new SetMealEntryPicksResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    // Anyone in the household may, like picks: when dinner's on is the family's to say.
    public override async Task<SetMealEntryServeTimeResponse> SetMealEntryServeTime(SetMealEntryServeTimeRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        if (!ServeTimes.TryParse(request.ServeTime, out var serveTime)) throw RpcErrors.Invalid("serve_time", ServeTimes.Problem);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        // A dish is served with its meal, so its time is the meal's.
        if (locked.WithEntryId is { } mainId)
        {
            id = mainId;
            _ = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        }

        var entry = await LoadAsync(id, ct);
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already cooked.");

        entry.ServeTime = serveTime;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new SetMealEntryServeTimeResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    // Anyone in the household may, like the serve time: whoever weighs the meat says so. A dish's weight is its own.
    public override async Task<SetMealEntryRoastResponse> SetMealEntryRoast(SetMealEntryRoastRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        var clearing = request.WeightGrams == 0;
        if (!clearing && !MealRoasts.IsWeight(request.WeightGrams)) throw RpcErrors.Invalid("weight_grams", MealRoasts.WeightProblem);
        if (!System.Enum.IsDefined(request.Doneness)) throw RpcErrors.Invalid("doneness", "Unknown doneness.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        _ = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        var entry = await LoadAsync(id, ct);
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already cooked.");
        if (!clearing) await CheckRoastAsync(entry, request.WeightGrams, request.Doneness, ct);

        entry.WeightGrams = clearing ? null : request.WeightGrams;
        entry.Doneness = clearing ? null : (short)request.Doneness;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new SetMealEntryRoastResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    /// <summary>Refuses a weight for a meal that isn't a recipe asking for one, and a doneness its guide has no timing for.</summary>
    private async Task CheckRoastAsync(MealEntryEntity entry, int grams, Contracts.Cooking.V1.Doneness doneness, CancellationToken ct)
    {
        if (grams == 0) return;
        if (entry.Kind != RecipeKind || entry.RecipeId is not { } recipeId || await Cooking.CookPlanSource.LoadAsync(db, recipeId, ct) is not var (recipe, profile)
            || !Cooking.CookPlanner.NeedsWeight(recipe))
        {
            throw RpcErrors.Invalid("weight_grams", MealRoasts.NoWeight);
        }

        if (profile is not null && Cooking.CookPlanner.DonenessError(profile, doneness) is { } problem) throw RpcErrors.Invalid("doneness", problem);
    }

    // Anyone in the household may, like the serve time: offering to cook is everyone's to do.
    public override async Task<SetMealEntryCooksResponse> SetMealEntryCooks(SetMealEntryCooksRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        var errors = new Dictionary<string, string>();
        var cookIds = await PeopleIdsAsync(request.PersonIds, "person_ids", errors, ct);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var locked = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        // A dish is cooked with its meal, so its cooks are the meal's.
        if (locked.WithEntryId is { } mainId)
        {
            id = mainId;
            _ = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        }

        var entry = await LoadAsync(id, ct);
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already cooked.");

        // Changed in place: a row kept is the same tracked row.
        entry.Cooks.RemoveAll(x => !cookIds.Contains(x.PersonId));
        entry.Cooks.AddRange(cookIds.Where(p => entry.Cooks.All(x => x.PersonId != p)).Select(p => new MealEntryCookEntity { EntryId = entry.Id, PersonId = p }));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new SetMealEntryCooksResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    /// <summary>Tells the others what the caller did (after the change is committed); never fails the call.</summary>
    private void Notify(Notifications.PlanActivityKind what, Guid entryId, ServerCallContext context)
    {
        var (subject, name) = Caller(context);
        notices.Post(new Notifications.PlanActivity(what, entryId, subject, name, clock.GetUtcNow()));
    }

    private const string NotPickable = "Only a recipe meal has anything to pick from.";

    /// <summary>Why picks can't be taken as given: too many, or a name longer than any line's.</summary>
    private static string? PicksProblem(Contracts.Recipes.V1.IngredientPicks? picks) =>
        picks is null ? null
        : picks.Names.Count > IngredientPicking.MaxPicks ? $"That's a lot: keep it to {IngredientPicking.MaxPicks}."
        : picks.Names.Any(n => n.Trim().Length > 200) ? "Each pick is a line's name, under 200 characters."
        : null;

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SetMealEntryExtraToFreezeResponse> SetMealEntryExtraToFreeze(SetMealEntryExtraToFreezeRequest request,
        ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        if (request.ExtraToFreeze is < 0 or > 100) throw RpcErrors.Invalid("extra_to_freeze", "Extra to freeze must be between 0 and 100.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        _ = await LockAsync(id, ct) ?? throw RpcErrors.NotFound("Meal");
        var entry = await LoadAsync(id, ct);
        if (entry.Kind != RecipeKind) throw RpcErrors.Invalid("extra_to_freeze", "Only a recipe you cook can have extra to freeze.");
        if (entry.FreezerCook && request.ExtraToFreeze < 1) throw RpcErrors.Invalid("extra_to_freeze", "Say how many portions to freeze.");
        if (entry.Status == Skipped) throw RpcErrors.FailedPrecondition("That meal was skipped.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already cooked.");

        entry.ExtraToFreeze = request.ExtraToFreeze;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new SetMealEntryExtraToFreezeResponse { Entry = await ContractAsync(entry, Caller(context).Subject, ct) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<SetShoppingListShoppedResponse> SetShoppingListShopped(SetShoppingListShoppedRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        if (!request.Shopped)
        {
            await db.ShoppedWeeks.Where(w => w.WeekStart == start).ExecuteDeleteAsync(context.CancellationToken);
            return new SetShoppingListShoppedResponse();
        }

        var via = request.Via switch
        {
            ShoppedVia.Unspecified or ShoppedVia.Done => (short)ShoppedVia.Done,
            // The whole Coles integration is behind a feature flag (ADR-0001); refuse its marker when it's off.
            ShoppedVia.Coles when !coles.Value.Enabled => throw RpcErrors.FailedPrecondition("The Coles integration is turned off."),
            ShoppedVia.Coles => (short)ShoppedVia.Coles,
            _ => throw RpcErrors.Invalid("via", "Say how the shopping was done."),
        };
        // Idempotent, and safe if two people press it at once: marking it again keeps when it was first
        // shopped, and only records how (so the Coles extension can mark a week that was done by hand).
        var now = clock.GetUtcNow();
        var by = Caller(context).Subject;
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO shopped_weeks (week_start, via, shopped_by, shopped_at) VALUES ({start}, {via}, {by}, {now}) ON CONFLICT (week_start) DO UPDATE SET via = excluded.via",
            context.CancellationToken);
        return new SetShoppingListShoppedResponse();
    }

    /// <summary>Takes portions out of a batch, refusing (without a race) if there aren't enough left.</summary>
    private async Task TakeFromFreezerAsync(Guid batchId, int portions, CancellationToken ct, string? name = null)
    {
        var taken = await db.FreezerBatches
            .Where(b => b.Id == batchId && b.Portions >= portions)
            .ExecuteUpdateAsync(u => u.SetProperty(b => b.Portions, b => b.Portions - portions).SetProperty(b => b.UpdatedAt, clock.GetUtcNow()), ct);
        if (taken == 0)
        {
            var left = await db.FreezerBatches.Where(b => b.Id == batchId).Select(b => (int?)b.Portions).FirstOrDefaultAsync(ct);
            throw RpcErrors.FailedPrecondition(left is null
                ? $"{name ?? "That meal"} is no longer in the freezer."
                : $"Only {left} {Portions(left.Value)} of {name ?? "that meal"} left in the freezer.");
        }
    }

    private static string Portions(int n) => n == 1 ? "portion" : "portions";

    /// <summary>The refusal for a freezer batch without enough portions left.</summary>
    private static RpcException ShortOf(FreezerBatchEntity batch, bool failedPrecondition = false)
    {
        var message = batch.Portions == 0
            ? $"There's no {batch.Name} left in the freezer."
            : $"Only {batch.Portions} {Portions(batch.Portions)} of {batch.Name} left in the freezer.";
        return failedPrecondition ? RpcErrors.FailedPrecondition(message) : RpcErrors.Invalid("servings", message);
    }

    /// <summary>The portions a planned freezer meal should take: typed servings, else what who's eating needs.</summary>
    private async Task<int> TargetAsync(MealEntryEntity entry, CancellationToken ct)
    {
        var eating = (await servings.ResolveAsync([entry], ct))[entry.Id];
        return entry.ServingsOverride ?? eating.Needed;
    }

    /// <summary>Who's eating as asked for: de-duplicated, at most 20, every one in the household.</summary>
    private Task<IReadOnlyList<Guid>> EaterIdsAsync(IEnumerable<string> ids, Dictionary<string, string> errors, CancellationToken ct) =>
        PeopleIdsAsync(ids, "eater_ids", errors, ct);

    /// <summary>Person ids, each once: refused when one isn't in the household, or there are more than 20.</summary>
    private async Task<IReadOnlyList<Guid>> PeopleIdsAsync(IEnumerable<string> ids, string field, Dictionary<string, string> errors, CancellationToken ct)
    {
        const string NotInHousehold = "Someone on the list isn't in the household any more.";
        var parsed = new List<Guid>();
        foreach (var text in ids)
        {
            if (!Guid.TryParse(text, out var id))
            {
                errors[field] = NotInHousehold;
                return [];
            }

            if (!parsed.Contains(id)) parsed.Add(id);
        }

        if (parsed.Count > MaxEaters)
        {
            errors[field] = $"That's a lot: keep it to {MaxEaters}.";
            return [];
        }

        if (parsed.Count > 0 && await db.People.CountAsync(p => parsed.Contains(p.Id), ct) != parsed.Count)
        {
            errors[field] = NotInHousehold;
            return [];
        }

        return parsed;
    }

    private const string NoSuchMeal = "That meal doesn't exist.";

    private async Task<MealEntryEntity> LoadAsync(Guid id, CancellationToken ct) =>
        await db.MealEntries.Include(m => m.Recipe).Include(m => m.FreezerBatch).ThenInclude(b => b!.FinishRecipe).Include(m => m.TakeawayPlace).Include(m => m.LeftoversOf).Include(m => m.With).ThenInclude(w => w!.Cooks)
            .Include(m => m.Votes).ThenInclude(v => v.Person)
            .Include(m => m.Eaters).Include(m => m.Cooks)
            .AsSplitQuery()
            .FirstOrDefaultAsync(m => m.Id == id, ct)
        ?? throw RpcErrors.NotFound("Meal");

    /// <summary>Reads an entry with a row lock held to the end of the transaction, so leftovers and their meal change one at a time.</summary>
    private async Task<MealEntryEntity?> LockAsync(Guid id, CancellationToken ct) =>
        await db.MealEntries.FromSql($"SELECT * FROM meal_entries WHERE id = {id} FOR UPDATE").AsNoTracking().FirstOrDefaultAsync(ct);

    /// <summary>The planned leftovers made from each of the given meals, by date.</summary>
    private async Task<ILookup<Guid, LeftoversUse>> LeftoversFromAsync(List<Guid> sourceIds, CancellationToken ct)
    {
        if (sourceIds.Count == 0) return Array.Empty<LeftoversUse>().ToLookup(_ => Guid.Empty);
        var rows = await db.MealEntries.AsNoTracking()
            .Where(m => m.Status == Planned && m.Kind == LeftoversKind && m.LeftoversOfEntryId != null && sourceIds.Contains(m.LeftoversOfEntryId.Value))
            .OrderBy(m => m.Date).ThenBy(m => m.Slot).ThenBy(m => m.CreatedAt)
            .ToListAsync(ct);
        var eating = await servings.ResolveAsync(rows, ct);
        return rows.ToLookup(r => r.LeftoversOfEntryId!.Value, r => new LeftoversUse { EntryId = r.Id.ToString(), Date = Weeks.ToText(r.Date), Servings = eating[r.Id].Servings });
    }

    private async Task<MealEntry> ContractAsync(MealEntryEntity e, string me, CancellationToken ct)
    {
        var eating = await servings.ResolveAsync([e], ct);
        var warnings = await servings.WarningsAsync([e], eating, ct);
        return ToContract(e, me, e.Kind == RecipeKind ? await LeftoversFromAsync([e.Id], ct) : null, eating[e.Id], warnings[e.Id]);
    }

    private static MealEntry ToContract(MealEntryEntity e, string me, ILookup<Guid, LeftoversUse>? leftovers, Eating eating, IReadOnlyList<FoodWarning> warnings)
    {
        var entry = new MealEntry
        {
            Id = e.Id.ToString(),
            Date = Weeks.ToText(e.Date),
            Slot = (MealSlot)e.Slot,
            // A freezer meal links to the recipe its batch was made from, when there is one.
            RecipeId = (e.RecipeId ?? e.FreezerBatch?.RecipeId)?.ToString() ?? "",
            // The current name of what it links to; the snapshot once that's gone.
            RecipeTitle = e.Recipe?.Title ?? e.FreezerBatch?.Name ?? e.TakeawayPlace?.Name ?? e.Title,
            FreezerBatchId = e.FreezerBatchId?.ToString() ?? "",
            Kind = (MealKind)e.Kind,
            LeftoversOfEntryId = e.LeftoversOfEntryId?.ToString() ?? "",
            LeftoversSourceDate = e.LeftoversOf is { } source ? Weeks.ToText(source.Date) : "",
            LeftoversPastFridge = e.LeftoversOf is { } from && LeftoversRules.PastFridge(from.Date, e.Date),
            TakeawayPlaceId = e.TakeawayPlaceId?.ToString() ?? "",
            Note = e.Note,
            MenuUrl = e.TakeawayPlace?.MenuUrl ?? "",
            ExtraToFreeze = e.ExtraToFreeze,
            FreezerCook = e.FreezerCook,
            Cooked = e.Cooked,
            Servings = MealServings.ServingsOf(e, eating),
            ServingsFixed = eating.Fixed,
            // A planned freezer meal needs its typed servings, or what who's eating works out to.
            ServingsNeeded = e is { Kind: FreezerKind, Status: Planned } ? e.ServingsOverride ?? eating.Needed : eating.Needed,
            Status = (MealEntryStatus)e.Status,
            ShoppingWeek = Weeks.ToText(e.ShoppingWeek),
            MovedFrom = e.MovedFrom is { } movedFrom ? Weeks.ToText(movedFrom) : "",
            Reason = e.Reason,
            FrozenOn = e.FreezerBatch is { } batch ? Weeks.ToText(batch.FrozenOn) : "",
            FrozenPart = e.FreezerBatch?.Part ?? "",
            FinishRecipeId = e.FreezerBatch?.FinishRecipeId?.ToString() ?? "",
            FinishRecipeTitle = e.FreezerBatch?.FinishRecipe?.Title ?? "",
            WithEntryId = e.WithEntryId?.ToString() ?? "",
            WithTitle = e.With?.Title ?? "",
            Course = (Contracts.Recipes.V1.Course)e.Course,
            Picks = IngredientPicking.Load(e.Picks),
            // A dish is served with its meal.
            ServeTime = ServeTimes.ToText(e.WithEntryId is null ? e.ServeTime : e.With?.ServeTime),
            // A dish's weight is its own: it may be the roast.
            WeightGrams = e.WeightGrams ?? 0,
            Doneness = e.WeightGrams is null ? Contracts.Cooking.V1.Doneness.Unspecified : (Contracts.Cooking.V1.Doneness)(e.Doneness ?? 0),
            VotedByMe = e.Votes.Any(v => v.VoterSubject == me),
            CreateTime = Timestamp.FromDateTimeOffset(e.CreatedAt),
            PlaceTime = Timestamp.FromDateTimeOffset(e.PlacedAt),
        };
        var votes = e.Votes.OrderBy(v => v.CreatedAt).ToList();
        entry.VoterNames.AddRange(votes.Select(v => v.Person?.Name ?? v.VoterName));
        entry.VoterIds.AddRange(votes.Select(v => v.PersonId?.ToString() ?? ""));
        entry.EaterIds.AddRange(e.Eaters.Select(x => x.PersonId.ToString()));
        // A dish is cooked by its meal's cooks.
        entry.CookPersonIds.AddRange((e.WithEntryId is null ? e.Cooks : e.With?.Cooks ?? []).Select(x => x.PersonId.ToString()));
        entry.EatingIds.AddRange(eating.PersonIds.Select(p => p.ToString()));
        entry.Warnings.AddRange(warnings);
        if (leftovers is not null) entry.Leftovers.AddRange(leftovers[e.Id]);
        return entry;
    }

    private static DateOnly ParseWeek(string text, string field) =>
        Weeks.TryParse(text, out var date) ? Weeks.StartOf(date) : throw RpcErrors.Invalid(field, "Give the week as a date, YYYY-MM-DD.");

    private static Guid ParseId(string id) => Guid.TryParse(id, out var guid) ? guid : throw RpcErrors.NotFound("Meal");

    private static (string Subject, string Name) Caller(ServerCallContext context)
    {
        var user = context.GetHttpContext().User;
        var subject = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "";
        var name = user.FindFirstValue("name") ?? user.FindFirstValue("preferred_username") ?? subject;
        return (subject, name.Length > 200 ? name[..200] : name);
    }
}
