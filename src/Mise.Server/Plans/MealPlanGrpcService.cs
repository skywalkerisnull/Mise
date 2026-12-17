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

    public override async Task<GetWeekResponse> GetWeek(GetWeekRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var end = start.AddDays(6);
        var me = Caller(context).Subject;
        var entries = await db.MealEntries.AsNoTracking()
            .Include(m => m.Recipe)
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
        var entry = request.Entry ?? throw RpcErrors.Invalid("entry", "An entry is required.");
        var errors = new Dictionary<string, string>();
        if (!Weeks.TryParse(entry.Date, out var date)) errors["date"] = "Give the day as YYYY-MM-DD.";
        if (entry.Slot is not (MealSlot.Breakfast or MealSlot.Lunch or MealSlot.Dinner)) errors["slot"] = "Choose breakfast, lunch or dinner.";
        if (entry.Status is not (MealEntryStatus.Unspecified or MealEntryStatus.Planned or MealEntryStatus.Candidate)) errors["status"] = "Unknown status.";
        if (entry.Servings is < 0 or > 100) errors["servings"] = "Servings must be between 1 and 100.";
        if (!Guid.TryParse(entry.RecipeId, out var recipeId)) errors["recipe_id"] = "Choose a recipe.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var recipe = await db.Recipes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == recipeId, context.CancellationToken)
            ?? throw RpcErrors.Invalid("recipe_id", "That recipe doesn't exist.");

        var entity = new MealEntryEntity
        {
            Id = Guid.CreateVersion7(),
            Date = date,
            Slot = (short)entry.Slot,
            RecipeId = recipe.Id,
            Servings = entry.Servings > 0 ? entry.Servings : recipe.Servings,
            Status = entry.Status == MealEntryStatus.Candidate ? Candidate : Planned,
            CreatedBy = Caller(context).Subject,
            CreatedAt = clock.GetUtcNow(),
        };
        db.MealEntries.Add(entity);
        await db.SaveChangesAsync(context.CancellationToken);
        entity.Recipe = recipe;
        return new CreateMealEntryResponse { Entry = ToContract(entity, Caller(context).Subject) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeleteMealEntryResponse> DeleteMealEntry(DeleteMealEntryRequest request, ServerCallContext context)
    {
        var id = ParseId(request.Id);
        if (await db.MealEntries.Where(m => m.Id == id).ExecuteDeleteAsync(context.CancellationToken) == 0)
        {
            throw RpcErrors.NotFound("Meal");
        }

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
        await db.MealEntries
            .Where(m => m.Id != entry.Id && m.Date == entry.Date && m.Slot == entry.Slot && m.Status == Candidate)
            .ExecuteDeleteAsync(context.CancellationToken);
        entry.Status = Planned;
        entry.Votes.Clear();
        await db.SaveChangesAsync(context.CancellationToken);
        await tx.CommitAsync(context.CancellationToken);
        return new ChooseMealEntryResponse { Entry = ToContract(entry, Caller(context).Subject) };
    }

    public override async Task<GetShoppingListResponse> GetShoppingList(GetShoppingListRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var end = start.AddDays(6);
        var planned = await db.MealEntries.AsNoTracking()
            .Where(m => m.Date >= start && m.Date <= end && m.Status == Planned)
            .Include(m => m.Recipe!).ThenInclude(r => r.Ingredients)
            .AsSplitQuery()
            .ToListAsync(context.CancellationToken);
        var checkedKeys = (await db.ShoppingChecks.AsNoTracking()
            .Where(c => c.WeekStart == start)
            .Select(c => c.ItemKey)
            .ToListAsync(context.CancellationToken)).ToHashSet(StringComparer.Ordinal);

        var items = ShoppingListBuilder.Build(planned.Select(m =>
        {
            var recipe = m.Recipe!.ToContract();
            return new ShoppingListBuilder.PlannedRecipe(recipe.Title, recipe.Servings, m.Servings, recipe.Ingredients);
        }));

        var list = new ShoppingList { WeekStart = Weeks.ToText(start) };
        foreach (var item in items)
        {
            item.Checked = checkedKeys.Contains(item.Key);
            list.Items.Add(item);
        }

        return new GetShoppingListResponse { ShoppingList = list };
    }

    public override async Task<SetShoppingItemCheckedResponse> SetShoppingItemChecked(SetShoppingItemCheckedRequest request, ServerCallContext context)
    {
        var start = ParseWeek(request.WeekStart, "week_start");
        var key = request.Key.Trim();
        if (key.Length is 0 or > 200) throw RpcErrors.Invalid("key", "Name the item to tick off.");

        if (request.Checked)
        {
            // Idempotent, and safe if two people tick the same item at once.
            var now = clock.GetUtcNow();
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO shopping_checks (week_start, item_key, checked_at) VALUES ({start}, {key}, {now}) ON CONFLICT DO NOTHING",
                context.CancellationToken);
        }
        else
        {
            await db.ShoppingChecks.Where(c => c.WeekStart == start && c.ItemKey == key).ExecuteDeleteAsync(context.CancellationToken);
        }

        return new SetShoppingItemCheckedResponse();
    }

    private async Task<MealEntryEntity> LoadAsync(Guid id, CancellationToken ct) =>
        await db.MealEntries.Include(m => m.Recipe).Include(m => m.Votes).FirstOrDefaultAsync(m => m.Id == id, ct)
        ?? throw RpcErrors.NotFound("Meal");

    private static MealEntry ToContract(MealEntryEntity e, string me)
    {
        var entry = new MealEntry
        {
            Id = e.Id.ToString(),
            Date = Weeks.ToText(e.Date),
            Slot = (MealSlot)e.Slot,
            RecipeId = e.RecipeId.ToString(),
            RecipeTitle = e.Recipe?.Title ?? "",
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
