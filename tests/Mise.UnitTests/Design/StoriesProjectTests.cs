namespace Mise.UnitTests.Design;

/// <summary>
/// Guards for the dev-only component catalogue, <c>ui/Mise.Stories</c> (ADR-0005): it builds with the solution,
/// never reaches the runtime image or Aspire, and its interactive host never leaks into the app (ADR-0002 D1).
/// </summary>
public class StoriesProjectTests
{
    private const string StoriesProject = "ui/Mise.Stories/Mise.Stories.csproj";

    [Fact]
    public void Stories_project_is_in_the_solution()
    {
        Assert.Contains(StoriesProject, File.ReadAllText(RepoPaths.Of("Mise.slnx")), StringComparison.Ordinal);
    }

    [Fact]
    public void Stories_project_is_dev_only()
    {
        var dockerfile = File.ReadAllText(RepoPaths.Of("Dockerfile"));
        Assert.DoesNotContain("ui/", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("Mise.Stories", dockerfile, StringComparison.Ordinal);

        var appHost = SourceFiles("src/Mise.AppHost", "*.*")
            .Where(f => File.ReadAllText(f).Contains("Mise.Stories", StringComparison.Ordinal))
            .ToList();
        Assert.Empty(appHost);

        var csproj = File.ReadAllText(RepoPaths.Of(StoriesProject));
        Assert.Contains("<IsPublishable>false</IsPublishable>", csproj, StringComparison.Ordinal);
        Assert.Contains("<IsPackable>false</IsPackable>", csproj, StringComparison.Ordinal);
    }

    [Fact]
    public void The_app_never_references_blazingstory()
    {
        var offenders = SourceFiles("src", "*.*")
            .Where(f => File.ReadAllText(f).Contains("BlazingStory", StringComparison.OrdinalIgnoreCase))
            .Select(Relative)
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void The_app_never_renders_interactively()
    {
        string[] banned = ["@rendermode", "AddInteractiveServer", "AddInteractiveWebAssembly", "InteractiveServer"];
        var offenders = SourceFiles("src", "*.razor").Concat(SourceFiles("src", "*.cs"))
            .SelectMany(f => banned
                .Where(b => File.ReadAllText(f).Contains(b, StringComparison.Ordinal))
                .Select(b => $"{Relative(f)}: {b}"))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Story_files_never_set_a_render_mode_or_theme()
    {
        var stories = SourceFiles("ui/Mise.Stories", "*.stories.razor").ToList();
        Assert.NotEmpty(stories);

        var offenders = stories
            .SelectMany(f => new[] { "@rendermode", "data-theme" }
                .Where(b => File.ReadAllText(f).Contains(b, StringComparison.Ordinal))
                .Select(b => $"{Relative(f)}: {b}"))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Claude_md_documents_the_catalogue()
    {
        var claudeMd = File.ReadAllText(RepoPaths.Of("CLAUDE.md"));
        Assert.Contains("dotnet run --project ui/Mise.Stories", claudeMd, StringComparison.Ordinal);
        Assert.Contains("ADR-0005", claudeMd, StringComparison.Ordinal);
        Assert.Contains("ui/Mise.Stories", claudeMd, StringComparison.Ordinal);
    }

    /// <summary>Files below a repository folder, skipping build output.</summary>
    private static IEnumerable<string> SourceFiles(string folder, string pattern)
    {
        var root = RepoPaths.Of(folder);
        if (!Directory.Exists(root)) return [];
        var sep = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{sep}bin{sep}", StringComparison.Ordinal)
                && !f.Contains($"{sep}obj{sep}", StringComparison.Ordinal));
    }

    private static string Relative(string path) =>
        Path.GetRelativePath(RepoPaths.Root, path).Replace(Path.DirectorySeparatorChar, '/');
}
