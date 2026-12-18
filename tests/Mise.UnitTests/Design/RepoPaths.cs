namespace Mise.UnitTests.Design;

/// <summary>Locates files in the repository from a test's output folder.</summary>
public static class RepoPaths
{
    private static readonly Lazy<string> root = new(() =>
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Mise.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException($"No Mise.slnx above {AppContext.BaseDirectory}.");
    });

    /// <summary>The folder holding <c>Mise.slnx</c>.</summary>
    public static string Root => root.Value;

    /// <summary>A path below the repository root, given as forward-slash segments.</summary>
    public static string Of(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
}
