namespace Mise.Server.Web;

/// <summary>The colour theme a member picked: follow the device, or always light or dark.</summary>
public enum ThemeChoice
{
    Auto,
    Light,
    Dark,
}

/// <summary>
/// The theme preference, kept in the <c>mise-theme</c> cookie and rendered by the server as
/// <c>data-theme</c> on the html element, so the page never flashes the wrong theme.
/// </summary>
public static class Theme
{
    /// <summary>The page background of each theme (--bg in mise.css), for the phone's status bar.</summary>
    public const string LightBackground = "#FFFFFF";
    /// <inheritdoc cref="LightBackground"/>
    public const string DarkBackground = "#0F1220";

    public const string CookieName = "mise-theme";
    private const string Fallback = "/plan";

    /// <summary>"light" or "dark", in any case; anything else (missing, unknown, tampered) is Auto.</summary>
    public static ThemeChoice Parse(string? value) =>
        string.Equals(value, "light", StringComparison.OrdinalIgnoreCase) ? ThemeChoice.Light
        : string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase) ? ThemeChoice.Dark
        : ThemeChoice.Auto;

    public static ThemeChoice FromRequest(HttpRequest request) =>
        Parse(request.Cookies.TryGetValue(CookieName, out var value) ? value : null);

    /// <summary>The value of <c>data-theme</c> (and of the cookie).</summary>
    public static string ToAttribute(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Light => "light",
        ThemeChoice.Dark => "dark",
        _ => "auto",
    };

    /// <summary>The <c>color-scheme</c> meta content, so browser-drawn controls match.</summary>
    public static string ColorScheme(ThemeChoice choice) => choice switch
    {
        ThemeChoice.Light => "light",
        ThemeChoice.Dark => "dark",
        _ => "light dark",
    };

    /// <summary>A year, Lax, whole site. HttpOnly: no script reads it, the server renders it.</summary>
    public static CookieOptions CookieOptions(bool secure, DateTimeOffset now) => new()
    {
        Expires = now.AddDays(365),
        SameSite = SameSiteMode.Lax,
        HttpOnly = true,
        Path = "/",
        IsEssential = true,
        Secure = secure,
    };

    /// <summary>
    /// A local path to go back to after the post, or <c>/plan</c>. Only a single leading slash not followed
    /// by another slash or a backslash, with no control characters, so it can't leave the site.
    /// </summary>
    public static string SafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl[0] != '/') return Fallback;
        if (returnUrl.Length > 1 && returnUrl[1] is '/' or '\\') return Fallback;
        foreach (var c in returnUrl)
        {
            if (char.IsControl(c)) return Fallback;
        }

        return returnUrl;
    }
}
