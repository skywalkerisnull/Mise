using System.Text.RegularExpressions;

namespace Mise.UnitTests.Design;

/// <summary>
/// The catalogue covers the design system (ADR-0005): every <c>Web/Components/Ui</c> component has one stories file,
/// each file registers exactly one <c>&lt;Stories&gt;</c> block (BlazingStory indexes only the last), and story names
/// and copy follow the renders: sentence case, SCREENS-SPEC sample data.
/// </summary>
public partial class StoriesCatalogueTests
{
    /// <summary>Words that keep their capital after the first word of a story name.</summary>
    private static readonly HashSet<string> ProperWords = new(StringComparer.Ordinal)
    {
        "Mum", "Dad", "Ella", "Sam", "Rosso's", "Coles", "Saturday", "Sunday", "Thursday", "Tuesday",
    };

    private const string UiComponents = "src/Mise.Server/Web/Components/Ui";
    private const string UiStories = "ui/Mise.Stories/Stories/Ui";
    private const string ScreenStories = "ui/Mise.Stories/Stories/Screens";

    /// <summary>The key composite views the catalogue shows, built from the Ui components with SCREENS-SPEC data.</summary>
    private static readonly string[] KeyScreens =
        ["Plan", "Day", "StartCooking", "RoastTimeline", "CookMode", "Shopping", "Pantry", "Freezer", "People", "Method"];

    /// <summary>Key screens not storied yet. Tasks 6 and 7 of the phase 6 plan shrink it, and Task 7 deletes it.</summary>
    private static readonly string[] PendingScreens =
        ["StartCooking", "RoastTimeline", "CookMode", "Shopping", "Pantry", "Freezer", "People", "Method"];

    [Fact]
    public void Every_ui_component_has_a_stories_file()
    {
        var problems = new List<string>();
        foreach (var stem in ComponentStems())
        {
            var path = StoriesPath(stem);
            if (!File.Exists(path))
            {
                problems.Add($"{stem}: no {UiStories}/{stem}.stories.razor");
                continue;
            }

            var text = File.ReadAllText(path);
            if (!text.Contains($"@attribute [Stories(\"Ui/{stem}\")]", StringComparison.Ordinal))
                problems.Add($"{stem}: missing @attribute [Stories(\"Ui/{stem}\")]");
            if (!text.Contains($"TComponent=\"{stem}\"", StringComparison.Ordinal))
                problems.Add($"{stem}: missing TComponent=\"{stem}\"");
            if (!text.Contains("<Story Name=", StringComparison.Ordinal))
                problems.Add($"{stem}: no <Story Name=");
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Key_screens_have_stories()
    {
        var problems = new List<string>();
        foreach (var name in KeyScreens.Except(PendingScreens))
        {
            var path = RepoPaths.Of($"{ScreenStories}/{name}.stories.razor");
            if (!File.Exists(path))
            {
                problems.Add($"{name}: no {ScreenStories}/{name}.stories.razor");
                continue;
            }

            var text = File.ReadAllText(path);
            if (!text.Contains($"@attribute [Stories(\"Screens/{name}\")]", StringComparison.Ordinal))
                problems.Add($"{name}: missing @attribute [Stories(\"Screens/{name}\")]");
            // BlazingStory ignores @layout on a stories file; the Stories block's Layout parameter is what it reads.
            if (!text.Contains("Layout=\"typeof(ThemeStack)\"", StringComparison.Ordinal))
                problems.Add($"{name}: missing Layout=\"typeof(ThemeStack)\" on <Stories>");
            if (!text.Contains("<Story Name=", StringComparison.Ordinal))
                problems.Add($"{name}: no <Story Name=");
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Pending_screens_have_no_stories_yet()
    {
        var stale = PendingScreens.Where(n => File.Exists(RepoPaths.Of($"{ScreenStories}/{n}.stories.razor"))).ToList();
        Assert.Empty(stale);
    }

    [Fact]
    public void Every_stories_file_belongs_to_a_component()
    {
        var stems = ComponentStems().ToHashSet(StringComparer.Ordinal);
        var strays = Directory.EnumerateFiles(RepoPaths.Of(UiStories), "*.stories.razor")
            .Select(f => Path.GetFileName(f)[..^".stories.razor".Length])
            .Where(s => !stems.Contains(s))
            .ToList();
        Assert.Empty(strays);
    }

    [Fact]
    public void Every_stories_file_has_exactly_one_stories_block()
    {
        var files = StoryFiles().ToList();
        Assert.NotEmpty(files);

        var offenders = files
            .Select(f => (File: Relative(f), Count: CountOf(File.ReadAllText(f), "<Stories ")))
            .Where(x => x.Count != 1)
            .Select(x => $"{x.File}: {x.Count} <Stories> blocks")
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Story_names_are_unique_and_sentence_case()
    {
        var problems = new List<string>();
        foreach (var file in StoryFiles())
        {
            var names = StoryName().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value).ToList();
            problems.AddRange(names.GroupBy(n => n, StringComparer.Ordinal).Where(g => g.Count() > 1)
                .Select(g => $"{Relative(file)}: \"{g.Key}\" appears {g.Count()} times"));
            problems.AddRange(names.Where(n => !IsSentenceCase(n)).Select(n => $"{Relative(file)}: \"{n}\" is not sentence case"));
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void Stories_use_sample_data()
    {
        var offenders = StoryFiles()
            .Where(f => Placeholder().IsMatch(File.ReadAllText(f)))
            .Select(f => $"{Relative(f)}: {Placeholder().Match(File.ReadAllText(f)).Value}")
            .ToList();
        Assert.Empty(offenders);
    }

    internal static bool IsSentenceCase(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || !char.IsUpper(words[0][0])) return false;

        // A screen story may lead with its viewport ("Phone parent", "Desktop board"); the next word is then lower.
        return words.Skip(1).All(w => !char.IsUpper(w[0]) || ProperWords.Contains(w));
    }

    private static IEnumerable<string> ComponentStems() =>
        Directory.EnumerateFiles(RepoPaths.Of(UiComponents), "*.razor").Select(Path.GetFileNameWithoutExtension)!;

    private static string StoriesPath(string stem) => RepoPaths.Of($"{UiStories}/{stem}.stories.razor");

    private static IEnumerable<string> StoryFiles() =>
        Directory.EnumerateFiles(RepoPaths.Of("ui/Mise.Stories/Stories"), "*.stories.razor", SearchOption.AllDirectories);

    private static int CountOf(string text, string needle)
    {
        var count = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0; i = text.IndexOf(needle, i + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(RepoPaths.Root, path).Replace(Path.DirectorySeparatorChar, '/');

    [GeneratedRegex("<Story Name=\"([^\"]*)\"")]
    private static partial Regex StoryName();

    [GeneratedRegex(@"lorem|ipsum|\bfoo\b|\btest\b|[0-9a-f]{8}-[0-9a-f]{4}-", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}
