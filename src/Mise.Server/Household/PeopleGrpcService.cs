using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Household.V1;
using Mise.Server.Auth;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Npgsql;

namespace Mise.Server.Household;

/// <summary>Hand-written handlers behind the generated <c>PeopleService</c> base.</summary>
[Authorize(Policy = MisePolicies.Member)]
public sealed class PeopleGrpcService(MiseDbContext db, PersonDirectory directory, TimeProvider clock) : PeopleService.PeopleServiceBase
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
        await ApplyAsync(entity, input, ct);
        await SaveAsync(entity.Name, ct);
        return new UpdatePersonResponse { Person = ToContract(entity, Me(context)) };
    }

    [Authorize(Policy = MisePolicies.Parent)]
    public override async Task<DeletePersonResponse> DeletePerson(DeletePersonRequest request, ServerCallContext context)
    {
        var ct = context.CancellationToken;
        var entity = await FindAsync(request.Id, ct);
        RefuseSelf(entity, context);
        await db.People.Where(p => p.Id == entity.Id).ExecuteDeleteAsync(ct);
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
        await transaction.CommitAsync(ct);
        return new MergePeopleResponse { Person = ToContract(target, Me(context)) };
    }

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
        entity.Age = input.Age == 0 ? null : (short)input.Age;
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

    private static Person ToContract(PersonEntity p, string? me)
    {
        var person = new Person
        {
            Id = p.Id.ToString(),
            Name = p.Name,
            Role = (HouseholdRole)p.Role,
            Portion = (double)p.Portion,
            AvatarColour = p.AvatarColour,
            Age = p.Age ?? 0,
            SignedIn = p.Subject is not null,
            SignInName = p.SubjectName,
            IsMe = p.Subject is not null && p.Subject == me,
            CreateTime = Timestamp.FromDateTimeOffset(p.CreatedAt),
        };
        person.Allergies.AddRange(p.Allergies);
        person.Dislikes.AddRange(p.Dislikes);
        return person;
    }
}
