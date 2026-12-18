using System.Globalization;
using System.Text.RegularExpressions;

namespace Mise.UnitTests.Design;

/// <summary>
/// Guards on <c>wwwroot/css/mise.css</c>, the one stylesheet: raw colours live only in its custom properties
/// (ARCH-071), every token pair meets WCAG contrast in both themes, the auto theme mirrors dark, and the
/// fixes from the design review are in place.
/// </summary>
public partial class StylesheetTests
{
    private const string StylesheetPath = "src/Mise.Server/wwwroot/css/mise.css";

    /// <summary>The old stylesheets, still loaded until the last restyle task deletes them.</summary>
    private static readonly HashSet<string> LegacyFiles = new(StringComparer.Ordinal)
    {
        "src/Mise.Server/wwwroot/css/site.css",
        "src/Mise.Server/wwwroot/css/tokens.css",
    };

    private static string Css => StripComments(File.ReadAllText(RepoPaths.Of(StylesheetPath)));

    [Fact]
    public void Raw_colours_appear_only_in_mise_css_custom_properties()
    {
        var server = RepoPaths.Of("src/Mise.Server");
        var files = Directory.EnumerateFiles(Path.Combine(server, "wwwroot"), "*.css", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(server, "wwwroot"), "*.js", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f) != "htmx.min.js"))
            .Concat(Directory.EnumerateFiles(Path.Combine(server, "Web", "Components"), "*.razor", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(RepoPaths.Root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(f => f != StylesheetPath && !LegacyFiles.Contains(f))
            .ToList();

        var offenders = files
            .SelectMany(f => File.ReadLines(RepoPaths.Of(f)).Select((line, i) => (f, line, n: i + 1)))
            .Where(x => RawColour().IsMatch(x.line))
            .Select(x => $"{x.f}:{x.n}: {x.line.Trim()}")
            .ToList();
        Assert.Empty(offenders);

        // In mise.css a raw colour may only sit in the value of a custom property declaration.
        var outsideTokens = Regex.Split(Css, "[{};]")
            .Select(s => s.Trim())
            .Where(s => RawColour().IsMatch(s) && !CustomProperty().IsMatch(s))
            .ToList();
        Assert.Empty(outsideTokens);
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public void Token_pairs_meet_contrast_in_both_themes(string theme)
    {
        var tokens = theme == "light"
            ? Declarations(Block(Css, """(?m)^\.mise, \.mise\[data-theme="light"\] \{"""))
            : Declarations(Block(Css, """(?m)^\.mise\[data-theme="dark"\] \{"""));

        (string Fg, string Bg)[] pairs =
        [
            ("ink", "bg"), ("ink", "surface"), ("ink", "card"),
            ("muted", "bg"), ("muted", "surface"), ("muted", "raised"),
            ("btn-ink", "btn"), ("outline-ink", "outline"), ("outline", "bg"),
            ("block-ink", "rec"), ("block-ink", "left"), ("block-ink", "frz"), ("block-ink", "take"),
            ("block-ink", "p1"), ("block-ink", "p2"), ("block-ink", "p3"), ("block-ink", "p4"), ("block-ink", "p5"),
            ("danger", "danger-bg"), ("success", "success-bg"), ("ink", "warn-bg"), ("bg", "danger"),
        ];

        var failures = pairs
            .Select(p => (p.Fg, p.Bg, Ratio: Contrast(tokens[p.Fg], tokens[p.Bg])))
            .Where(p => p.Ratio < 4.5)
            .Select(p => $"--{p.Fg} on --{p.Bg}: {p.Ratio:F2}")
            .ToList();
        Assert.Empty(failures);
    }

    [Fact]
    public void Auto_theme_repeats_the_dark_tokens_under_prefers_color_scheme()
    {
        var dark = Declarations(Block(Css, """(?m)^\.mise\[data-theme="dark"\] \{"""));
        var auto = Declarations(Block(Css, """@media \(prefers-color-scheme: dark\) \{\s*\.mise\[data-theme="auto"\] \{"""));

        Assert.NotEmpty(dark);
        Assert.Equal(dark.OrderBy(d => d.Key), auto.OrderBy(d => d.Key));
    }

    [Fact]
    public void Review_fixes_are_in_the_stylesheet()
    {
        var css = Css;
        string[] selectors =
        [
            ".mise a:where(:not([class]))", ".sr-only", ".table", ".menu", ".menu__item",
            ".person-toggle", ".check-row", ".actionbar", ".chip--warn", ".chip--tap", ".row--dense", ".row__chev",
            ".btn--danger-secondary", ".input--sm", ".input-unit", ".card--add", ".live__dot", ".avatar-link", ".app",
            ".only-phone", ".only-desktop", "@font-face",
        ];

        Assert.All(selectors, s => Assert.Contains(s, css, StringComparison.Ordinal));
        Assert.DoesNotContain(".mise a {", css, StringComparison.Ordinal);
    }

    /// <summary>Purely visual classes from the old stylesheets: restyled pages use the UI components instead.</summary>
    private static readonly HashSet<string> LegacyClasses = new(StringComparer.Ordinal)
    {
        "button", "primary", "small", "danger", "link", "badge", "page-head", "panel", "card-link", "error", "success",
        "form-error", "visually-hidden", "hint",
    };

    [Fact]
    public void Recipe_pages_use_no_legacy_classes()
    {
        string[] files =
        [
            "Pages/RecipeList.razor", "Pages/RecipeView.razor", "Pages/RecipeEdit.razor", "Pages/RecipePrep.razor",
            "Pages/Roasts.razor", "Pages/RoastEdit.razor", "Partials/RecipeResults.razor", "Partials/IngredientList.razor",
            "Partials/IngredientPreview.razor", "Partials/StartPrepping.razor",
        ];

        AssertNoLegacyClasses(files);
    }

    [Fact]
    public void Plan_and_kitchen_pages_use_no_legacy_classes()
    {
        string[] files =
        [
            "Pages/Plan.razor", "Pages/Shopping.razor", "Pages/Freezer.razor", "Pages/Pantry.razor", "Pages/Cook.razor",
            "Partials/DayCard.razor", "Partials/ShoppingListView.razor", "Partials/FreezerList.razor",
            "Partials/PantryList.razor",
        ];

        AssertNoLegacyClasses(files);
    }

    private static void AssertNoLegacyClasses(IEnumerable<string> files)
    {
        var offenders = new List<string>();
        foreach (var file in files)
        {
            var path = $"src/Mise.Server/Web/Components/{file}";
            var text = File.ReadAllText(RepoPaths.Of(path));
            offenders.AddRange(LiteralClass().Matches(text)
                .SelectMany(m => m.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Where(LegacyClasses.Contains)
                .Distinct()
                .Select(c => $"{path}: class \"{c}\""));
            if (text.Contains("style=", StringComparison.Ordinal))
            {
                offenders.Add($"{path}: inline style=");
            }
        }

        Assert.Empty(offenders);
    }

    /// <summary>The body of the first rule whose opening (up to and including the brace) matches.</summary>
    private static string Block(string css, string opening)
    {
        var match = Regex.Match(css, opening);
        Assert.True(match.Success, $"No rule matching {opening} in {StylesheetPath}.");
        var start = match.Index + match.Length;
        var end = css.IndexOf('}', start);
        return css[start..end];
    }

    /// <summary>Custom property declarations in a rule body, as name (without dashes) → value.</summary>
    private static Dictionary<string, string> Declarations(string body) =>
        body.Split(';')
            .Select(d => d.Trim())
            .Where(d => d.StartsWith("--", StringComparison.Ordinal))
            .Select(d => d.Split(':', 2))
            .ToDictionary(p => p[0].Trim()[2..], p => p[1].Trim());

    private static double Contrast(string a, string b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double Luminance(string hex)
    {
        Assert.Matches("^#[0-9A-Fa-f]{6}$", hex);
        double Channel(int i)
        {
            var c = int.Parse(hex.AsSpan(1 + (i * 2), 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(0)) + (0.7152 * Channel(1)) + (0.0722 * Channel(2));
    }

    private static string StripComments(string css) => Comment().Replace(css, "");

    [GeneratedRegex(@"#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(")]
    private static partial Regex RawColour();

    [GeneratedRegex(@"^--[a-z0-9-]+\s*:")]
    private static partial Regex CustomProperty();

    [GeneratedRegex("class=\"([^\"@]*)\"")]
    private static partial Regex LiteralClass();

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comment();
}
