using System.Text.Json;

namespace Mise.Server.Pantry;

/// <summary>
/// What a kitchen usually has without it being on the pantry list (salt, olive oil, rice...), from the data file
/// <c>pantry-staples.json</c>. Entries match whole words anywhere in an ingredient, plurals folded (<see cref="IngredientMatch"/>);
/// a look-alike that is bought (<c>notStaples</c>: red pepper, peanut butter) wins.
/// </summary>
public sealed class PantryStaples
{
    private readonly IReadOnlyList<string[]> staples;
    private readonly IReadOnlyList<string[]> notStaples;

    public PantryStaples(IEnumerable<string> staples, IEnumerable<string> notStaples)
    {
        this.staples = [.. staples.Select(IngredientMatch.Words).Where(w => w.Length > 0)];
        this.notStaples = [.. notStaples.Select(IngredientMatch.Words).Where(w => w.Length > 0)];
    }

    /// <summary>The household's list, read once from the embedded data file.</summary>
    public static PantryStaples Default { get; } = Load();

    /// <summary>Whether <paramref name="ingredient"/> is usually in the pantry.</summary>
    public bool Covers(string ingredient) => Covers(IngredientMatch.Words(ingredient));

    public bool Covers(string[] ingredient) =>
        staples.Any(s => IngredientMatch.Matches(s, ingredient)) && !notStaples.Any(n => IngredientMatch.Matches(n, ingredient));

    private static PantryStaples Load()
    {
        using var stream = typeof(PantryStaples).Assembly.GetManifestResourceStream("Mise.Server.Pantry.pantry-staples.json")
            ?? throw new InvalidOperationException("pantry-staples.json isn't embedded.");
        var data = JsonSerializer.Deserialize<Data>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("pantry-staples.json is empty.");
        return new PantryStaples(data.Staples ?? [], data.NotStaples ?? []);
    }

    private sealed record Data(string[]? Staples, string[]? NotStaples);
}
