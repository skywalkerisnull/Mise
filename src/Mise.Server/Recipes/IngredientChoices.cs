using System.Text.RegularExpressions;

namespace Mise.Server.Recipes;

/// <summary>
/// Finds "one thing or another" in the ingredients box ("750 g chicken thighs or breast, diced", "400 ml coconut milk (or cream)") and writes
/// it as a "Pick one from" group, the first the usual. English is ambiguous, so it's only ever offered: a person takes it up and can
/// edit what it wrote. "Shredded or grated" is how it's prepared, not a choice of what to buy, and isn't offered. Pure.
/// </summary>
public static partial class IngredientChoices
{
    private const int MostOptions = 4;

    /// <summary>A line of the box that could be a choice, and the lines it would become (the usual first).</summary>
    public sealed record Choice(string Line, IReadOnlyList<string> Options)
    {
        /// <summary>"chicken thighs or chicken breast".</summary>
        public string Reads => string.Join(" or ", Options.Select(o => IngredientParser.Parse(o).Name));
    }

    // In front of a noun these say which kind: "brown or white sugar" is brown sugar or white sugar.
    private static readonly HashSet<string> Kinds = Words("""
        almond any apple baby black brown caster cheddar cooking crystallised crystallized dark dried fresh frozen gouda green grilled icing lemon lime mandarin mozzarella orange
        parmesan peanut plain purple raw red salted self-raising smoked sour spanish sweet tasty unsalted white wholemeal yellow
        """);

    // A second word that swaps with the last word of the first: "chicken thighs or breast", "vanilla extract or essence".
    private static readonly HashSet<string>[] Swaps =
    [
        Words("breast breasts drumstick drumsticks fillet fillets leg legs maryland marylands mince thigh thighs wing wings"),
        Words("essence extract"), Words("juice peel rind zest"), Words("flakes powder"), Words("leaves stalks"), Words("passata paste puree"),
    ];

    // Only preparation, or no other thing at all: "or to taste", "or 6 threads".
    private static readonly HashSet<string> NotThings = Words("""
        beaten blended chopped cooked crumbled crushed cubed cut diced drained finely grated ground halved juiced mashed melted minced peeled quartered
        roughly shredded sifted sliced softened squeezed thickly thinly toasted uncooked whole drops pieces strands threads
        about alternative approx approximately as equivalent less more other similar so substitute taste to until
        """);

    /// <summary>The lines of the box that could be a choice and aren't in a group already.</summary>
    public static IReadOnlyList<Choice> In(string text)
    {
        var found = new List<Choice>();
        var grouped = false;
        foreach (var line in Lines(text))
        {
            if (line.Length == 0) grouped = false;
            else if (IngredientParser.HeadingOf(line) is not null) grouped = true;
            else if (!grouped && Of(line) is { } choice && !found.Exists(c => c.Line == line)) found.Add(choice);
        }

        return found;
    }

    /// <summary>The box with <paramref name="line"/> written as a "Pick one from" group; unchanged when it isn't there or isn't a choice.</summary>
    public static string Apply(string text, string line)
    {
        if (In(text).FirstOrDefault(c => c.Line == line.Trim()) is not { } choice) return text;
        var lines = Lines(text).ToList();
        var at = 0;
        for (var grouped = false; at < lines.Count; at++)
        {
            if (lines[at].Length == 0) grouped = false;
            else if (IngredientParser.HeadingOf(lines[at]) is not null) grouped = true;
            else if (!grouped && lines[at] == choice.Line) break;
        }

        var taken = lines.Select(IngredientParser.HeadingOf).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> group = [$"Pick one from {Name(choice, taken)}:", choice.Options[0], .. choice.Options.Skip(1).Select(o => "? " + o)];
        if (at > 0 && lines[at - 1].Length > 0) group.Insert(0, "");
        if (at + 1 < lines.Count && lines[at + 1].Length > 0) group.Add("");
        lines.RemoveAt(at);
        lines.InsertRange(at, group);
        return string.Join('\n', lines);
    }

    /// <summary>What <paramref name="line"/> would become, or null when it isn't one thing or another.</summary>
    public static Choice? Of(string line)
    {
        line = line.Trim();
        var text = string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var name = IngredientParser.Parse(text).Name;
        var at = text.IndexOf(name, StringComparison.Ordinal);
        if (at < 0) return null;
        var (before, after) = (text[..at], text[(at + name.Length)..]);

        List<string> names = [.. Or().Split(name).Select(p => p.Trim())];
        if (names.Count == 1 && Aside().Match(after) is { Success: true } aside)
        {
            List<string> others = [.. Or().Split(aside.Groups["what"].Value).Select(p => p.Trim())];
            if (aside.Groups["or"].Success) names.AddRange(others); // "coconut milk (or cream)"
            else if (others.Count > 1 && others.TrueForAll(o => Kinds.Contains(o.ToLowerInvariant()))) names = [.. others.Select(o => $"{o} {name}")]; // "sugar (brown or white)"
            after = after.Remove(aside.Index, aside.Length);
        }

        if (names.Count is < 2 or > MostOptions || names.Exists(n => !IsThing(n))) return null;
        Complete(names);
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() < names.Count) return null;
        // "2 lemons or 3 oranges": an option with an amount of its own keeps it.
        return new(line, [.. names.Select((n, i) => (i > 0 && char.IsAsciiDigit(n[0]) ? "" : before) + n + after)]);
    }

    private static bool IsThing(string name)
    {
        var words = Split(name);
        return words.Length > 0 && words[0] is not ("or" or "to" or "as" or "until" or "about" or "approx" or "approximately" or "more" or "less")
            && !words.All(w => NotThings.Contains(w) || w.All(char.IsAsciiDigit));
    }

    /// <summary>Gives each option the words it leaves the others to say: "tasty or parmesan cheese", "chicken thighs or breast".</summary>
    private static void Complete(List<string> names)
    {
        var last = names[^1].Split(' ');
        for (var i = 0; last.Length > 1 && i < names.Count - 1; i++)
        {
            if (Kinds.Contains(Split(names[i])[^1])) names[i] += " " + last[^1];
        }

        var first = names[0].Split(' ');
        for (var i = 1; first.Length > 1 && i < names.Count; i++)
        {
            var other = names[i].ToLowerInvariant();
            var end = first[^1].ToLowerInvariant();
            if (Array.Exists(Swaps, s => s.Contains(other) && s.Contains(end)) || (other is "milk" or "cream" && first[^2].Equals("coconut", StringComparison.OrdinalIgnoreCase)))
                names[i] = string.Join(' ', first[..^1]) + " " + names[i];
        }
    }

    private static string Name(Choice choice, HashSet<string> taken)
    {
        var reads = choice.Reads.Length <= IngredientPicking.MaxGroupLength ? choice.Reads : IngredientParser.Parse(choice.Options[0]).Name;
        reads = char.ToUpperInvariant(reads[0]) + reads[1..Math.Min(reads.Length, IngredientPicking.MaxGroupLength)].TrimEnd();
        var name = reads;
        for (var n = 2; taken.Contains(name); n++) name = $"{reads[..Math.Min(reads.Length, IngredientPicking.MaxGroupLength - 3)]} {n}";
        return name;
    }

    private static IEnumerable<string> Lines(string text) => text.Split('\n', StringSplitOptions.TrimEntries);

    private static string[] Split(string text) => text.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static HashSet<string> Words(string words) => new(words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    [GeneratedRegex(@"(?<!\band)\s+or\s+|(?<=\p{L})\s?/\s?(?=\p{L})(?!or\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Or();

    // "(or cream)", "(brown or white)" or ", or cream".
    [GeneratedRegex(@"\s*\((?<or>or\s+)?(?<what>[^();,]+)\)|\s*,\s*(?<or>or\s+)(?<what>[^();,]+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Aside();
}
