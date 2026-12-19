using System.Text;
using System.Text.RegularExpressions;

namespace Mise.EndToEndTests.Stories;

/// <summary>The catalogue's stories as BlazingStory addresses them.</summary>
public static partial class StoryCatalogue
{
    /// <summary>
    /// Every story in <c>ui/Mise.Stories/Stories</c>, read from the stories files: the title from
    /// <c>[Stories("…")]</c> and each <c>&lt;Story Name="…"&gt;</c>. "Phone …" stories are opened at phone size.
    /// </summary>
    public static IEnumerable<StoryRow> All()
    {
        var folder = Path.Combine(RepoRoot(), "ui", "Mise.Stories", "Stories");
        foreach (var file in Directory.EnumerateFiles(folder, "*.stories.razor", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var text = File.ReadAllText(file);
            var title = TitleAttribute().Match(text) is { Success: true } m
                ? m.Groups[1].Value
                : throw new InvalidOperationException($"{file} has no [Stories(\"…\")] attribute.");
            foreach (Match story in StoryName().Matches(text))
            {
                var name = story.Groups[1].Value;
                yield return new StoryRow(title, name, name.StartsWith("Phone ", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>
    /// The story's id in <c>/?path=/story/{slug}</c>: title and name each lower-cased, with space, <c>/</c> and
    /// <c>_</c> as <c>-</c> and other punctuation dropped, joined by <c>--</c>.
    /// </summary>
    public static string Slug(string title, string name) => $"{SlugPart(title)}--{SlugPart(name)}";

    private static string SlugPart(string value)
    {
        var slug = new StringBuilder(value.Length);
        foreach (var ch in value.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) slug.Append(ch);
            else if (ch is ' ' or '/' or '_') slug.Append('-');
        }

        return slug.ToString().Trim('-');
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Mise.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException($"No Mise.slnx above {AppContext.BaseDirectory}.");
    }

    [GeneratedRegex(@"\[Stories\(""([^""]+)""\)\]")]
    private static partial Regex TitleAttribute();

    [GeneratedRegex(@"<Story Name=""([^""]+)""")]
    private static partial Regex StoryName();
}

/// <summary>One story: its catalogue title (<c>Ui/Button</c>), its name, and whether it is a phone screen.</summary>
public sealed record StoryRow(string Title, string Name, bool Phone);
