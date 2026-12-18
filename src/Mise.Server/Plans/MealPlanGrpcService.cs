using System.Security.Claims;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Mise.Server.Recipes;

namespace Mise.Server.Plans;

/// <summary>Hand-written handlers behind the generated <c>MealPlanService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class MealPlanGrpcService(MiseDbContext db, TimeProvider clock) : MealPlanService.MealPlanServiceBase
{
    private const short Planned = (short)MealEntryStatus.Planned;
    private const short Candidate = (short)MealEntryStatus.Candidate;
    private const short RecipeKind = (short)MealKind.Recipe;
    private const int DefaultTakeawayServings = 4;

    public override async Task<GetWeekResponse> GetWeek(GetWeekRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var end = start.AddDays(6);
        var me = Caller(context).Subject;
        var entries = await db.MealEntries.AsNoTracking()
            .Include(m => m.Recipe)
            .Include(m => m.FreezerBatch)
            .Include(m => m.TakeawayPlace)
            .Include(m => m.Votes)
            .Where(m => m.Date >= start && m.Date <= end)
            .OrderBy(m => m.Date).ThenBy(m => m.Slot).ThenBy(m => m.CreatedAt)
            .AsSplitQuery()
            .ToListAsync(context.CancellationToken);

        var week = new Week { WeekStart = Weeks.ToText(start) };
        week.Entries.AddRange(entries.Select(e => ToContract(e, me)));
        return new GetWeekResponse { Week = week };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreateMealEntryResponse> CreateMealEntry(CreateMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var entry = request.Entry ?? throw RpcErrors.Invalid("entry", "An entry is required.");
        var errors = new Dictionary<string, string>();
        if (!Weeks.TryParse(entry.Date, out var date)) errors["date"] = "Give the day as YYYY-MM-DD.";
        if (entry.Slot is not (MealSlot.Breakfast or MealSlot.Lunch or MealSlot.Dinner)) errors["slot"] = "Choose breakfast, lunch or dinner.";
        if (entry.Status is not (MealEntryStatus.Unspecified or MealEntryStatus.Planned or MealEntryStatus.Candidate)) errors["status"] = "Unknown status.";
        if (entry.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (entry.ExtraToFreeze is < 0 or > 100) errors["extra_to_freeze"] = "Extra to freeze must be between 0 and 100.";

        var (kind, kindErrors) = MealKinds.Resolve(entry);
        foreach (var (field, message) in kindErrors) errors.TryAdd(field, message);
        Guid recipeId = default, batchId = default, placeId = default;
        switch (kind)
        {
            case MealKind.Recipe when !Guid.TryParse(entry.RecipeId, out recipeId):
                errors["recipe_id"] = "That recipe doesn't exist.";
                break;
            case MealKind.Freezer when !Guid.TryParse(entry.FreezerBatchId, out batchId):
                errors["freezer_batch_id"] = "That freezer meal doesn't exist.";
                break;
            case MealKind.Leftovers:
                errors["leftovers_of_entry_id"] = "Leftovers aren't available yet.";
                break;
            case MealKind.Takeaway when !Guid.TryParse(entry.TakeawayPlaceId, out placeId):
                errors["takeaway_place_id"] = "That place doesn't exist.";
                break;
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var status = entry.Status == MealEntryStatus.Candidate ? Candidate : Planned;
        var entity = new MealEntryEntity
        {
            Id = Guid.CreateVersion7(),
            Date = date,
            Slot = (short)entry.Slot,
            Status = status,
            Kind = (short)kind,
            Note = entry.Note.Trim(),
            ExtraToFreeze = entry.ExtraToFreeze,
            CreatedBy = Caller(context).Subject,
            CreatedAt = clock.GetUtcNow(),
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (kind == MealKind.Freezer)
        {
            var batch = await db.FreezerBatches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == batchId, ct)
                ?? throw RpcErrors.Invalid("freezer_batch_id", "That freezer meal doesn't exist.");
            entity.FreezerBatchId = batch.Id;
            entity.Title = batch.Name;
            entity.Servings = entry.Servings > 0 ? entry.Servings : Math.Clamp(batch.Portions, 1, 4);
            if (entity.Servings > batch.Portions)
            {
                throw RpcErrors.Invalid("servings", batch.Portions == 0
                    ? $"There's no {batch.Name} left in the freezer."
                    : $"Only {batch.Portions} {Portions(batch.Portions)} of {batch.Name} left in the freezer.");
            }

            if (status == Planned) await TakeFromFreezerAsync(batch.Id, entity.Servings, ct);
        }
        else if (kind == MealKind.Takeaway)
        {
            var place = await db.TakeawayPlaces.AsNoTracking().FirstOrDefaultAsync(p => p.Id == placeId, ct)
                ?? throw RpcErrors.Invalid("takeaway_place_id", "That place doesn't exist.");
            entity.TakeawayPlaceId = place.Id;
            entity.Title = place.Name;
            entity.Servings = entry.Servings > 0 ? entry.Servings : DefaultTakeawayServings;
        }
        else
        {
            var recipe = await db.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == recipeId, ct)
                ?? throw RpcErrors.Invalid("recipe_id", "That recipe doesn't exist.");
            entity.RecipeId = recipe.Id;
            entity.Recipe = null;
            entity.Title = recipe.Title;
            entity.Servings = entry.Servings > 0 ? entry.Servings : recipe.Servings;
        }

        db.MealEntries.Add(entity);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new CreateMealEntryResponse { Entry = ToContract(await LoadAsync(entity.Id, ct), Caller(context).Subject) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteMealEntryResponse> DeleteMealEntry(DeleteMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var id = ParseId(request.Id);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var entry = await db.MealEntries.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct) ?? throw RpcErrors.NotFound("Meal");
        if (await db.MealEntries.Where(m => m.Id == id).ExecuteDeleteAsync(ct) == 0) throw RpcErrors.NotFound("Meal");

        // A planned freezer meal that wasn't eaten goes back in the freezer.
        if (entry is { Status: Planned, Cooked: false, FreezerBatchId: { } batchId })
        {
            await db.FreezerBatches.Where(b => b.Id == batchId)
                .ExecuteUpdateAsync(u => u.SetProperty(b => b.Portions, b => Math.Min(100, b.Portions + entry.Servings)), ct);
        }

        await tx.CommitAsync(ct);
        return new DeleteMealEntryResponse();
    }

    public override async Task<VoteForMealEntryResponse> VoteForMealEntry(VoteForMealEntryRequest request, ServerCallContext context)
    {
        var caller = Caller(context);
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
            entry.Votes.Add(new MealVoteEntity { VoterSubject = caller.Subject, VoterName = caller.Name, CreatedAt = clock.GetUtcNow() });
        }

        await db.SaveChangesAsync(context.CancellationToken);
        return new VoteForMealEntryResponse { Entry = ToContract(entry, caller.Subject) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<ChooseMealEntryResponse> ChooseMealEntry(ChooseMealEntryRequest request, ServerCallContext context)
    {
        var entry = await LoadAsync(ParseId(request.Id), context.CancellationToken);
        if (entry.Status != Candidate) throw RpcErrors.FailedPrecondition("That meal is already planned.");

        await using var tx = await db.Database.BeginTransactionAsync(context.CancellationToken);
        if (entry.FreezerBatchId is { } batchId)
        {
            await TakeFromFreezerAsync(batchId, entry.Servings, context.CancellationToken, entry.Title);
        }

        await db.MealEntries
            .Where(m => m.Id != entry.Id && m.Date == entry.Date && m.Slot == entry.Slot && m.Status == Candidate)
            .ExecuteDeleteAsync(context.CancellationToken);
        entry.Status = Planned;
        entry.Votes.Clear();
        await db.SaveChangesAsync(context.CancellationToken);
        await tx.CommitAsync(context.CancellationToken);
        return new ChooseMealEntryResponse { Entry = ToContract(entry, Caller(context).Subject) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CookMealEntryResponse> CookMealEntry(CookMealEntryRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var entry = await LoadAsync(ParseId(request.Id), ct);
        if (entry.Status != Planned) throw RpcErrors.FailedPrecondition("Pick an option before cooking it.");
        if (entry.Cooked) throw RpcErrors.FailedPrecondition("That meal is already marked cooked.");
        if (entry.FreezerBatchId is not null || entry.RecipeId is null) throw RpcErrors.FailedPrecondition("Freezer meals don't need cooking.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        entry.Cooked = true;
        if (entry.ExtraToFreeze > 0)
        {
            var now = clock.GetUtcNow();
            db.FreezerBatches.Add(new FreezerBatchEntity
            {
                Id = Guid.CreateVersion7(),
                Name = entry.Recipe?.Title ?? entry.Title,
                RecipeId = entry.RecipeId,
                Portions = entry.ExtraToFreeze,
                FrozenOn = entry.Date,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new CookMealEntryResponse { Entry = ToContract(entry, Caller(context).Subject) };
    }

    public override async Task<GetShoppingListResponse> GetShoppingList(GetShoppingListRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var end = start.AddDays(6);
        var planned = await db.MealEntries.AsNoTracking()
            .Where(m => m.Date >= start && m.Date <= end && m.Status == Planned && m.Kind == RecipeKind && m.RecipeId != null)
            .Include(m => m.Recipe!).ThenInclude(r => r.Ingredients)
            .AsSplitQuery()
            .ToListAsync(context.CancellationToken);
        var ticks = await db.ShoppingChecks.AsNoTracking()
            .Where(c => c.WeekStart == start)
            .ToDictionaryAsync(c => c.ItemKey, c => c.Checked, StringComparer.Ordinal, context.CancellationToken);
        var onHand = (await Pantry.PantryGrpcService.OnHand(db).OrderBy(p => p.Location).ToListAsync(context.CancellationToken))
            .Select(p => (Words: Pantry.IngredientMatch.Words(p.Name), Where: Pantry.PantryGrpcService.LocationName(p.Location)))
            .ToList();

        var items = ShoppingListBuilder.Build(planned.Select(m =>
        {
            var recipe = m.Recipe!.ToContract();
            return new ShoppingListBuilder.PlannedRecipe(recipe.Title, recipe.Servings, m.Servings + m.ExtraToFreeze, recipe.Ingredients);
        }));

        var list = new ShoppingList { WeekStart = Weeks.ToText(start) };
        foreach (var item in items)
        {
            var itemWords = Pantry.IngredientMatch.Words(item.Name);
            item.OnHand = onHand.FirstOrDefault(h => Pantry.IngredientMatch.Matches(h.Words, itemWords)).Where ?? "";
            item.Checked = ticks.TryGetValue(item.Key, out var ticked) ? ticked : item.OnHand.Length > 0;
            list.Items.Add(item);
        }

        return new GetShoppingListResponse { ShoppingList = list };
    }

    public override async Task<SetShoppingItemCheckedResponse> SetShoppingItemChecked(SetShoppingItemCheckedRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var key = request.Key.Trim();
        if (key.Length is 0 or > 200) throw RpcErrors.Invalid("key", "Name the item to tick off.");

        // Idempotent, and safe if two people tick the same item at once. Unticking is stored too, so it
        // can override "we have it" when the pantry is running low.
        var now = clock.GetUtcNow();
        var isChecked = request.Checked;
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO shopping_checks (week_start, item_key, checked, checked_at) VALUES ({start}, {key}, {isChecked}, {now}) ON CONFLICT (week_start, item_key) DO UPDATE SET checked = excluded.checked, checked_at = excluded.checked_at",
            context.CancellationToken);

        return new SetShoppingItemCheckedResponse();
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

    private async Task<MealEntryEntity> LoadAsync(Guid id, CancellationToken ct) =>
        await db.MealEntries.Include(m => m.Recipe).Include(m => m.FreezerBatch).Include(m => m.TakeawayPlace).Include(m => m.Votes).FirstOrDefaultAsync(m => m.Id == id, ct)
        ?? throw RpcErrors.NotFound("Meal");

    private static MealEntry ToContract(MealEntryEntity e, string me)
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
            TakeawayPlaceId = e.TakeawayPlaceId?.ToString() ?? "",
            Note = e.Note,
            MenuUrl = e.TakeawayPlace?.MenuUrl ?? "",
            ExtraToFreeze = e.ExtraToFreeze,
            Cooked = e.Cooked,
            Servings = e.Servings,
            Status = (MealEntryStatus)e.Status,
            VotedByMe = e.Votes.Any(v => v.VoterSubject == me),
            CreateTime = Timestamp.FromDateTimeOffset(e.CreatedAt),
        };
        entry.VoterNames.AddRange(e.Votes.OrderBy(v => v.CreatedAt).Select(v => v.VoterName));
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
