using System.Text;

namespace Mise.EndToEndTests.Stories;

/// <summary>The catalogue's stories as BlazingStory addresses them.</summary>
public static class StoryCatalogue
{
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
}
