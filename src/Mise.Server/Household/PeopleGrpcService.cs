using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Mise.Server.Plans;
using Npgsql;

namespace Mise.Server.Household;

/// <summary>Hand-written handlers behind the generated <c>PeopleService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class PeopleGrpcService(MiseDbContext db, PersonDirectory directory, MealServings servings, TimeProvider clock) : PeopleService.PeopleServiceBase
{
    public override async Task<ListPeopleResponse> ListPeople(ListPeopleRequest request, ServerCallContext context)
    {
        var me = Me(context);
        var people = await db.People.AsNoTracking()
            .OrderBy(p => p.Role).ThenBy(p => p.CreatedAt).ThenBy(p => p.Id)
            .ToListAsync(context.CancellationToken);
        var response = new ListPeopleResponse();
        response.People.AddRange(people.Select(p => ToContract(p, me)));
        return response;
    }

    public override async Task<GetPersonResponse> GetPerson(GetPersonRequest request, ServerCallContext context) =>
        new() { Person = ToContract(await FindAsync(request.Id, context.CancellationToken), Me(context)) };

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<CreatePersonResponse> CreatePerson(CreatePersonRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var input = request.Person ?? throw RpcErrors.Invalid("person", "A person is required.");
        var now = clock.GetUtcNow();
        var entity = new PersonEntity { Id = Guid.CreateVersion7(), Name = "", NameKey = "", CreatedAt = now };
        await ApplyAsync(entity, input, ct);
        if (entity.AvatarColour == 0)
        {
            entity.AvatarColour = (short)PeopleRules.NextColour(await db.People.Select(p => (int)p.AvatarColour).ToListAsync(ct));
        }

        db.People.Add(entity);
        await SaveAsync(entity.Name, ct);
        return new CreatePersonResponse { Person = ToContract(entity, Me(context)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UpdatePersonResponse> UpdatePerson(UpdatePersonRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var input = request.Person ?? throw RpcErrors.Invalid("person", "A person is required.");
        var entity = await FindAsync(input.Id, ct, track: true);
        var portion = entity.Portion;
        await ApplyAsync(entity, input, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SaveAsync(entity.Name, ct);
        // Freezer meals they're eating hold more or fewer portions.
        if (entity.Portion != portion) await servings.ReconcileFreezerFromTodayAsync(ct);
        await transaction.CommitAsync(ct);
        return new UpdatePersonResponse { Person = ToContract(entity, Me(context)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeletePersonResponse> DeletePerson(DeletePersonRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var entity = await FindAsync(request.Id, ct);
        RefuseSelf(entity, context);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.People.Where(p => p.Id == entity.Id).ExecuteDeleteAsync(ct);
        // The freezer meals they were eating give their portions back.
        await servings.ReconcileFreezerFromTodayAsync(ct);
        await transaction.CommitAsync(ct);
        return new DeletePersonResponse();
    }

    public override async Task<ClaimMyPersonResponse> ClaimMyPerson(ClaimMyPersonRequest request, ServerCallContext context)
    {
        var person = await directory.EnsureCallerAsync(context.GetHttpContext().User, context.CancellationToken);
        return new ClaimMyPersonResponse { Person = ToContract(person, person.Subject) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<UnlinkPersonResponse> UnlinkPerson(UnlinkPersonRequest request, ServerCallContext context)
    {
        var entity = await FindAsync(request.Id, context.CancellationToken, track: true);
        entity.Subject = null;
        entity.SubjectName = "";
        entity.ClaimableByName = false;
        entity.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(context.CancellationToken);
        return new UnlinkPersonResponse { Person = ToContract(entity, Me(context)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<LinkPersonResponse> LinkPerson(LinkPersonRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var target = await FindAsync(request.Id, ct, track: true);
        var from = await FindAsync(request.FromPersonId, ct, track: true);
        if (target.Id == from.Id) throw RpcErrors.FailedPrecondition("Choose a different person to move the sign-in from.");
        if (target.Subject is not null) throw RpcErrors.FailedPrecondition($"{target.Name} already has a sign-in. Unlink it first.");
        if (from.Subject is null) throw RpcErrors.FailedPrecondition($"{from.Name} has no sign-in to move.");

        var now = clock.GetUtcNow();
        var (subject, subjectName) = (from.Subject, from.SubjectName);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Two saves: the subject is unique, so it leaves one person before it reaches the other.
        from.Subject = null;
        from.SubjectName = "";
        from.ClaimableByName = false;
        from.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        target.Subject = subject;
        target.SubjectName = subjectName;
        target.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        // The sign-in's votes go with it.
        await db.MealVotes.Where(v => v.VoterSubject == subject).ExecuteUpdateAsync(u => u.SetProperty(v => v.PersonId, target.Id), ct);
        await transaction.CommitAsync(ct);
        return new LinkPersonResponse { Person = ToContract(target, Me(context)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<MergePeopleResponse> MergePeople(MergePeopleRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var target = await FindAsync(request.Id, ct, track: true);
        var other = await FindAsync(request.OtherId, ct, track: true);
        if (target.Id == other.Id) throw RpcErrors.FailedPrecondition("Choose two different people.");
        RefuseSelf(other, context);
        if (target.Subject is not null && other.Subject is not null) throw RpcErrors.FailedPrecondition("Both have a sign-in. Unlink one first.");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (subject, subjectName) = (other.Subject, other.SubjectName);
        // Their absences move across, except meals the kept person is already out for (those go with the other).
        await db.Database.ExecuteSqlAsync(
            $"""
            UPDATE absences AS a SET person_id = {target.Id}
            WHERE a.person_id = {other.Id}
              AND NOT EXISTS (SELECT 1 FROM absences t WHERE t.person_id = {target.Id} AND t.date = a.date AND t.slot = a.slot)
            """, ct);
        await db.MealVotes.Where(v => v.PersonId == other.Id).ExecuteUpdateAsync(u => u.SetProperty(v => v.PersonId, target.Id), ct);
        // The meals they were named on are the kept person's now (once each); the rest go with the other.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO meal_entry_eaters (entry_id, person_id)
            SELECT entry_id, {target.Id} FROM meal_entry_eaters WHERE person_id = {other.Id}
            ON CONFLICT DO NOTHING
            """, ct);
        // Remove the other first: its sign-in and name are unique, and may be about to move.
        db.People.Remove(other);
        await db.SaveChangesAsync(ct);
        if (subject is not null)
        {
            target.Subject = subject;
            target.SubjectName = subjectName;
        }

        // Every allergy is kept, even past the usual 20: dropping one would be the worse failure.
        target.Allergies = [.. PeopleRules.CleanFoods(target.Allergies.Concat(other.Allergies))];
        target.Dislikes = [.. PeopleRules.CleanFoods(target.Dislikes.Concat(other.Dislikes))];
        target.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        // One person eating where two were (and with the kept person's portion) needs fewer from the freezer.
        await servings.ReconcileFreezerFromTodayAsync(ct);
        await transaction.CommitAsync(ct);
        return new MergePeopleResponse { Person = ToContract(target, Me(context)) };
    }

    public override async Task<SetAbsenceResponse> SetAbsence(SetAbsenceRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var input = request.Absence ?? throw RpcErrors.Invalid("absence", "An absence is required.");
        var errors = PeopleRules.ValidateAbsence(input);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var (personId, date, slot) = (Guid.Parse(input.PersonId), Day(input.Date), (short)input.Slot);
        await CheckMayMarkAsync(personId, context);
        var note = input.Note.Trim();
        var by = Me(context) ?? "";
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Marking someone out again for the same meal replaces the note and keeps when they were first marked out.
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO absences (person_id, date, slot, note, created_by, created_at) VALUES ({personId}, {date}, {slot}, {note}, {by}, {now})
            ON CONFLICT (person_id, date, slot) DO UPDATE SET note = excluded.note
            """, ct);
        // Freezer meals that day put back what they'd have had.
        await servings.ReconcileFreezerAsync([(date, slot)], ct);
        await transaction.CommitAsync(ct);
        var stored = await db.Absences.AsNoTracking().Include(a => a.Person)
            .FirstAsync(a => a.PersonId == personId && a.Date == date && a.Slot == slot, ct);
        return new SetAbsenceResponse { Absence = ToContract(stored) };
    }

    public override async Task<ClearAbsenceResponse> ClearAbsence(ClearAbsenceRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var errors = PeopleRules.AbsenceKeyErrors(request.PersonId, request.Date, request.Slot);
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var (personId, date, slot) = (Guid.Parse(request.PersonId), Day(request.Date), (short)request.Slot);
        await CheckMayMarkAsync(personId, context);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Absences.Where(a => a.PersonId == personId && a.Date == date && a.Slot == slot).ExecuteDeleteAsync(ct);
        // Home again: freezer meals that day take their portion, as far as the batch goes.
        await servings.ReconcileFreezerAsync([(date, slot)], ct);
        await transaction.CommitAsync(ct);
        return new ClearAbsenceResponse();
    }

    public override async Task<ListAbsencesResponse> ListAbsences(ListAbsencesRequest request, ServerCallContext context)
    {
        var errors = new Dictionary<string, string>();
        if (!Weeks.TryParse(request.StartDate, out var start)) errors["start_date"] = "Give the date as YYYY-MM-DD.";
        if (!Weeks.TryParse(request.EndDate, out var end)) errors["end_date"] = "Give the date as YYYY-MM-DD.";
        else if (errors.Count == 0 && PeopleRules.ValidateRange(start, end) is { } range) errors["end_date"] = range;
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var absences = await db.Absences.AsNoTracking().Include(a => a.Person)
            .Where(a => a.Date >= start && a.Date <= end)
            .OrderBy(a => a.Date).ThenBy(a => a.Slot).ThenBy(a => a.Person!.Role).ThenBy(a => a.Person!.CreatedAt).ThenBy(a => a.PersonId)
            .ToListAsync(context.CancellationToken);
        var response = new ListAbsencesResponse();
        response.Absences.AddRange(absences.Select(ToContract));
        return response;
    }

    public override async Task<ListFoodWarningsResponse> ListFoodWarnings(ListFoodWarningsRequest request, ServerCallContext context)
    {
        var errors = new Dictionary<string, string>();
        var recipeIds = Ids(request.RecipeIds);
        if (request.RecipeIds.Count == 0) errors["recipe_ids"] = "Name at least one recipe.";
        else if (recipeIds is null) errors["recipe_ids"] = "Give recipes by their ids.";
        else if (recipeIds.Count > MaxWarningRecipes) errors["recipe_ids"] = $"That's a lot: keep it to {MaxWarningRecipes}.";
        var personIds = Ids(request.PersonIds);
        if (personIds is null) errors["person_ids"] = "Give people by their ids.";
        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        var warnings = await servings.FoodWarningsAsync(recipeIds!, personIds!.Count == 0 ? null : personIds, context.CancellationToken);
        var response = new ListFoodWarningsResponse();
        response.Warnings.AddRange(recipeIds!.SelectMany(id => warnings[id]));
        return response;

        // De-duplicated in the order given; null when one isn't a UUID.
        static List<Guid>? Ids(IEnumerable<string> ids)
        {
            var parsed = new List<Guid>();
            foreach (var id in ids)
            {
                if (!Guid.TryParse(id, out var guid)) return null;
                if (!parsed.Contains(guid)) parsed.Add(guid);
            }

            return parsed;
        }
    }

    private const int MaxWarningRecipes = 200;

    /// <summary>
    /// A parent may mark anyone out or back in; anyone else only their own person. The person must be in the household.
    /// </summary>
    private async Task CheckMayMarkAsync(Guid personId, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var user = context.GetHttpContext().User;
        if (!user.HasClaim(MiseRoles.ClaimType, MiseRoles.Parent))
        {
            var me = await directory.EnsureCallerAsync(user, ct);
            if (me.Id != personId) throw RpcErrors.PermissionDenied("You can only mark yourself out.");
            return;
        }

        if (!await db.People.AnyAsync(p => p.Id == personId, ct)) throw RpcErrors.Invalid("person_id", PeopleRules.NotInHousehold);
    }

    /// <summary>A date already validated as YYYY-MM-DD.</summary>
    private static DateOnly Day(string text) => Weeks.TryParse(text, out var date) ? date : throw RpcErrors.Invalid("date", "Give the date as YYYY-MM-DD.");

    private static Absence ToContract(AbsenceEntity a) => new()
    {
        PersonId = a.PersonId.ToString(),
        Date = Weeks.ToText(a.Date),
        Slot = (MealSlot)a.Slot,
        Note = a.Note,
        PersonName = a.Person?.Name ?? "",
        CreateTime = Timestamp.FromDateTimeOffset(a.CreatedAt),
    };

    private async Task ApplyAsync(PersonEntity entity, Person input, CancellationToken ct)
    {
        var errors = PeopleRules.Validate(input);
        var name = string.Join(' ', input.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var key = PeopleRules.NameKey(name);
        if (!errors.ContainsKey("name") && await db.People.AnyAsync(p => p.NameKey == key && p.Id != entity.Id, ct))
        {
            errors["name"] = Duplicate(name);
        }

        if (errors.Count > 0) throw RpcErrors.Invalid(errors);

        entity.Name = name;
        entity.NameKey = key;
        entity.Role = (short)input.Role;
        entity.Portion = PeopleRules.ToPortion(input.Portion)!.Value;
        entity.Allergies = [.. PeopleRules.CleanFoods(input.Allergies)];
        entity.Dislikes = [.. PeopleRules.CleanFoods(input.Dislikes)];
        if (input.AvatarColour != 0) entity.AvatarColour = (short)input.AvatarColour;
        entity.BirthYear = PeopleRules.BirthYear(input.Age, servings.Today.Year);
        entity.UpdatedAt = clock.GetUtcNow();
    }

    /// <summary>Saves, turning a lost race on the unique name into the same error as the check before it.</summary>
    private async Task SaveAsync(string name, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw RpcErrors.Invalid("name", Duplicate(name));
        }
    }

    private async Task<PersonEntity> FindAsync(string id, CancellationToken ct, bool track = false)
    {
        if (!Guid.TryParse(id, out var guid)) throw RpcErrors.NotFound("Person");
        var query = track ? db.People : db.People.AsNoTracking();
        return await query.FirstOrDefaultAsync(p => p.Id == guid, ct) ?? throw RpcErrors.NotFound("Person");
    }

    private static void RefuseSelf(PersonEntity person, ServerCallContext context)
    {
        if (person.Subject is not null && person.Subject == Me(context)) throw RpcErrors.FailedPrecondition("You can't remove yourself.");
    }

    private static string Duplicate(string name) => $"Someone in the household is already called {name}.";

    /// <summary>The caller's subject. Reading never claims a person.</summary>
    private static string? Me(ServerCallContext context) => PersonDirectory.SubjectOf(context.GetHttpContext().User);

    private Person ToContract(PersonEntity p, string? me)
    {
        var person = new Person
        {
            Id = p.Id.ToString(),
            Name = p.Name,
            Role = (HouseholdRole)p.Role,
            Portion = (double)p.Portion,
            AvatarColour = p.AvatarColour,
            Age = PeopleRules.Age(p.BirthYear, servings.Today.Year),
            SignedIn = p.Subject is not null,
            SignInName = p.SubjectName,
            IsMe = p.Subject is not null && p.Subject == me,
            CreateTime = Timestamp.FromDateTimeOffset(p.CreatedAt),
            ClaimableByName = p.ClaimableByName,
        };
        person.Allergies.AddRange(p.Allergies);
        person.Dislikes.AddRange(p.Dislikes);
        return person;
    }
}
