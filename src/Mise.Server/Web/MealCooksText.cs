using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Web;

/// <summary>Who's cooking a planned meal, in words (the day sheet's "Cooking: Mum and Ella"). Pure.</summary>
public static class MealCooksText
{
    /// <summary>The meal's cooks, in the household's order; anyone no longer in it is left out.</summary>
    public static IReadOnlyList<Person> Of(MealEntry entry, IReadOnlyList<Person> people) =>
        [.. people.Where(p => entry.CookPersonIds.Contains(p.Id))];

    /// <summary>"Cooking: Mum and Ella", or "Who's cooking?" when nobody has said.</summary>
    public static string Summary(MealEntry entry, IReadOnlyList<Person> people) =>
        Of(entry, people) is { Count: > 0 } cooks ? $"Cooking: {CookText.Names([.. cooks.Select(c => c.Name)])}" : "Who's cooking?";
}
