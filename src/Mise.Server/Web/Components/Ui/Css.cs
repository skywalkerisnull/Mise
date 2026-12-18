namespace Mise.Server.Web.Components.Ui;

/// <summary>Class-list helpers for the UI components.</summary>
internal static class Css
{
    /// <summary>Joins class names with single spaces, skipping null, empty and whitespace-only entries.</summary>
    public static string Join(params string?[] classes) =>
        string.Join(' ', classes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c!.Trim()));

    /// <summary>
    /// Merges a caller's <c>class</c> into <paramref name="baseClass"/> and returns every other captured attribute
    /// unchanged, ready to splat with <c>@attributes</c>.
    /// </summary>
    public static IReadOnlyDictionary<string, object> Attrs(string baseClass, IReadOnlyDictionary<string, object>? captured)
    {
        var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        string? extra = null;
        if (captured is not null)
        {
            foreach (var (key, value) in captured)
            {
                if (string.Equals(key, "class", StringComparison.OrdinalIgnoreCase))
                {
                    extra = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
                }
                else
                {
                    result[key] = value;
                }
            }
        }
        result["class"] = Join(baseClass, extra);
        return result;
    }
}
