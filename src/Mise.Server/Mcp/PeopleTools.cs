using System.ComponentModel;
using Mise.Contracts.Household.V1;
using Mise.Server.Web;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Mise.Server.Mcp;

/// <summary>Who eats here. Looking is <c>get_household</c>; changing people needs a parent.</summary>
[McpServerToolType]
internal sealed class PeopleTools(MiseApiClient api)
{
    private const string PersonId = "From get_household.";

    [Rpc("CreatePerson")]
    [McpServerTool(Name = "add_person", Title = "Add a person", Destructive = false, OpenWorld = false)]
    [Description("Adds someone who eats here.")]
    public async Task<string> Add(
        string name,
        [Description("A child rather than a grown-up. Describes them; what they may do comes from their sign-in.")] bool isChild = false,
        [Description("How much they eat: 0.5, 0.75, 1 or 1.5 adult portions. Leave out for 1, or 0.75 for a child.")] double? portion = null,
        [Description("Foods they must not eat.")] string[]? allergies = null,
        [Description("Foods they won't eat.")] string[]? dislikes = null,
        [Description("In years; 0 for not given. It goes up by itself each year.")] int age = 0,
        CancellationToken ct = default)
    {
        var person = new Person { Name = name, Role = isChild ? HouseholdRole.Child : HouseholdRole.Parent, Portion = portion ?? (isChild ? 0.75 : 1), Age = age };
        person.Allergies.AddRange(allergies ?? []);
        person.Dislikes.AddRange(dislikes ?? []);
        return McpJson.Of(await api.CreatePersonAsync(person, ct));
    }

    [Rpc("UpdatePerson")]
    [McpServerTool(Name = "update_person", Title = "Change a person", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Changes someone who eats here. Only what's given changes; a given list replaces the whole list, so keep the allergies that still apply.")]
    public async Task<string> Update(
        [Description(PersonId)] string personId,
        string? name = null,
        bool? isChild = null,
        [Description("0.5, 0.75, 1 or 1.5.")] double? portion = null,
        string[]? allergies = null,
        string[]? dislikes = null,
        int? age = null,
        [Description("Their colour, 1 to 5.")] int? colour = null,
        CancellationToken ct = default)
    {
        var person = await api.GetPersonAsync(personId, ct) ?? throw new McpException("Not found: check the id with get_household.");
        if (name is not null) person.Name = name;
        if (isChild is { } child) person.Role = child ? HouseholdRole.Child : HouseholdRole.Parent;
        if (portion is { } p) person.Portion = p;
        if (age is { } a) person.Age = a;
        if (colour is { } c) person.AvatarColour = c;
        if (allergies is not null)
        {
            person.Allergies.Clear();
            person.Allergies.AddRange(allergies);
        }

        if (dislikes is not null)
        {
            person.Dislikes.Clear();
            person.Dislikes.AddRange(dislikes);
        }

        return McpJson.Of(await api.UpdatePersonAsync(person, ct));
    }

    [Rpc("DeletePerson")]
    [McpServerTool(Name = "remove_person", Title = "Remove a person", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Removes someone, with who they're marked as eating and when they're out. Check with the person first.")]
    public async Task<string> Remove([Description(PersonId)] string personId, CancellationToken ct)
    {
        await api.DeletePersonAsync(personId, ct);
        return "Removed.";
    }

    [Rpc("MergePeople")]
    [McpServerTool(Name = "merge_people", Title = "Merge two people", Destructive = true, OpenWorld = false)]
    [Description("For someone who's in the list twice: folds one into the other and removes it. Can't be undone.")]
    public async Task<string> Merge([Description("The one to keep.")] string keepPersonId, [Description("The one folded in and removed.")] string otherPersonId, CancellationToken ct) =>
        McpJson.Of(await api.MergePeopleAsync(keepPersonId, otherPersonId, ct));

    [Rpc("LinkPerson")]
    [McpServerTool(Name = "move_sign_in", Title = "Move a sign-in", Destructive = true, OpenWorld = false)]
    [Description("Moves a sign-in that landed on the wrong person to the right one, who must not have one.")]
    public async Task<string> Link([Description("Who the sign-in belongs to.")] string personId, [Description("Who has it now.")] string fromPersonId, CancellationToken ct) =>
        McpJson.Of(await api.LinkPersonAsync(personId, fromPersonId, ct));

    [Rpc("UnlinkPerson")]
    [McpServerTool(Name = "unlink_sign_in", Title = "Unlink a sign-in", Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Takes the sign-in off a person.")]
    public async Task<string> Unlink([Description(PersonId)] string personId, CancellationToken ct) => McpJson.Of(await api.UnlinkPersonAsync(personId, ct));

    [Rpc("ClaimMyPerson")]
    [McpServerTool(Name = "who_am_i", Title = "Who's signed in", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("The person signed in. The first time, links the sign-in to the person with the same first name, or adds them.")]
    public async Task<string> Me(CancellationToken ct) => McpJson.Of(await api.ClaimMyPersonAsync(ct: ct));

    [Rpc("ListFoodWarnings")]
    [McpServerTool(Name = "check_food_warnings", Title = "Can they eat it?", ReadOnly = true, OpenWorld = false)]
    [Description("The allergies and dislikes that recipes hit. Nothing found isn't a promise that a recipe is safe: it reads ingredient names only.")]
    public async Task<string> Warnings(string[] recipeIds, [Description("Leave out for everyone.")] string[]? personIds = null, CancellationToken ct = default) =>
        recipeIds.Length == 0 ? throw new McpException("Say which recipes.") : McpJson.Of(("warnings", await api.ListFoodWarningsAsync(recipeIds, personIds, ct)));
}
