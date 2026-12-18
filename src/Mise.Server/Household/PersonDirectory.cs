using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Mise.Contracts.Household.V1;
using Mise.Server.Data;
using Mise.Server.Infrastructure;
using Npgsql;

namespace Mise.Server.Household;

/// <summary>
/// Finds the caller's person, linking one first when their sign-in has none: the oldest unlinked
/// person with the same first name, else a new person made from the sign-in (see <see cref="PersonClaims"/>).
/// </summary>
public sealed class PersonDirectory(MiseDbContext db, TimeProvider clock)
{
    // Serialises claiming across requests and instances, so two first sign-ins can't take the same person.
    private const long ClaimLock = 0x4d697365_50656f70; // "MisePeop"

    /// <summary>The OIDC subject of a sign-in, or null when it carries none.</summary>
    public static string? SubjectOf(ClaimsPrincipal user) => PersonClaims.Read(user)?.Subject;

    /// <summary>The caller's person, claimed or created when needed. Idempotent.</summary>
    public async Task<PersonEntity> EnsureCallerAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var signIn = PersonClaims.Read(user) ?? throw RpcErrors.PermissionDenied("Sign in again.");
        if (await db.People.FirstOrDefaultAsync(p => p.Subject == signIn.Subject, ct) is { } linked) return linked;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await ClaimAsync(signIn, ct);
            }
            catch (DbUpdateException ex) when (attempt < 3 && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A parent saved a person with the same name meanwhile, or another instance linked this
                // sign-in: start again from what's stored now.
                db.ChangeTracker.Clear();
                if (await db.People.FirstOrDefaultAsync(p => p.Subject == signIn.Subject, ct) is { } winner) return winner;
            }
        }
    }

    private async Task<PersonEntity> ClaimAsync(SignIn signIn, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({ClaimLock})", ct);

        var people = await db.People.ToListAsync(ct);
        if (people.FirstOrDefault(p => p.Subject == signIn.Subject) is { } linked)
        {
            await transaction.CommitAsync(ct);
            return linked;
        }

        var now = clock.GetUtcNow();
        var pick = PersonClaims.PickToClaim(signIn.FirstName,
            people.Select(p => new ClaimablePerson(p.Id, p.Name, p.Subject is not null, p.ClaimableByName, p.CreatedAt)));
        var person = pick is { } id ? people.Single(p => p.Id == id) : null;
        if (person is null)
        {
            var name = PersonClaims.NewName(signIn.FirstName, people.Select(p => p.NameKey).ToHashSet());
            person = new PersonEntity
            {
                Id = Guid.CreateVersion7(),
                Name = name,
                NameKey = PeopleRules.NameKey(name),
                Role = (short)signIn.Role,
                Portion = PeopleRules.DefaultPortion(signIn.Role),
                AvatarColour = (short)PeopleRules.NextColour(people.Select(p => (int)p.AvatarColour)),
                CreatedAt = now,
            };
            db.People.Add(person);
        }

        person.Subject = signIn.Subject;
        person.SubjectName = signIn.DisplayName.Length > 200 ? signIn.DisplayName[..200] : signIn.DisplayName;
        person.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        // Votes this sign-in cast before it had a person now count as theirs.
        await db.MealVotes.Where(v => v.VoterSubject == signIn.Subject && v.PersonId == null)
            .ExecuteUpdateAsync(u => u.SetProperty(v => v.PersonId, person.Id), ct);
        await transaction.CommitAsync(ct);
        return person;
    }
}
