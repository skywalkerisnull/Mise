using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>Validation for saved takeaway places. Menu links are rendered as links, so only plain web addresses pass.</summary>
public static class TakeawayRules
{
    public const int NameMax = 80, NoteMax = 200, MenuUrlMax = 500;

    /// <summary>Problems with a place, keyed by proto field name; empty when it's fine.</summary>
    public static Dictionary<string, string> Validate(TakeawayPlace place)
    {
        var errors = new Dictionary<string, string>();
        var name = place.Name.Trim();
        if (name.Length == 0) errors["name"] = "Give the place a name.";
        else if (name.Length > NameMax) errors["name"] = "Keep the name under 80 characters.";

        var url = place.MenuUrl.Trim();
        if (url.Length > 0 && !IsWebLink(url)) errors["menu_url"] = "Give a web link starting https:// or http://.";
        if (place.Note.Trim().Length > NoteMax) errors["note"] = "Keep the note under 200 characters.";
        return errors;
    }

    /// <summary>An absolute http or https address with a host, at most 500 characters.</summary>
    public static bool IsWebLink(string url) =>
        url.Length <= MenuUrlMax
        && (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && uri.Host.Length > 0;

    /// <summary>The name as compared for uniqueness: trimmed, lower case, single spaces.</summary>
    public static string NameKey(string name) =>
        string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
