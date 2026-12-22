namespace Mise.Server.Web.Components.Ui;

/// <summary>
/// SVG body markup for each icon, copied from docs/design/SCREENS-SPEC.md ("Icon set"), plus Minus, Info, Bell and Fridge.
/// Constants only: rendered as raw markup, so never build these from user input.
/// </summary>
internal static class Icons
{
    public static string Markup(IconName name) => name switch
    {
        IconName.Recipe => """<path d="M4 10h16v6a4 4 0 0 1-4 4H8a4 4 0 0 1-4-4v-6zM2 10h20"/>""",
        IconName.Freezer => """<path d="M12 3v18M4.2 7.5l15.6 9M4.2 16.5l15.6-9"/>""",
        IconName.Leftovers => """<path d="M4 9h16v9a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V9zM3 6h18v3H3z"/>""",
        IconName.Takeaway => """<path d="M5 8h14l-1 12H6L5 8zM9 8V6a3 3 0 0 1 6 0v2"/>""",
        IconName.Vote => """<path d="M9 12l2 2 4-4M4 5h16v14H4z"/>""",
        IconName.Plus => """<path d="M12 5v14M5 12h14"/>""",
        IconName.Minus => """<path d="M5 12h14"/>""",
        IconName.Close => """<path d="M6 6l12 12M18 6L6 18"/>""",
        IconName.Check => """<path d="M5 12l5 5 9-10"/>""",
        IconName.ChevronLeft => """<path d="M15 6l-6 6 6 6"/>""",
        IconName.ChevronRight => """<path d="M9 6l6 6-6 6"/>""",
        IconName.Menu => """<path d="M4 7h16M4 12h16M4 17h16"/>""",
        IconName.Calendar => """<rect x="3" y="5" width="18" height="16" rx="2"/><path d="M3 10h18M8 3v4M16 3v4"/>""",
        IconName.Book => """<path d="M5 4h11a3 3 0 0 1 3 3v13H8a3 3 0 0 1-3-3z"/><path d="M5 17a3 3 0 0 1 3-3h11"/>""",
        IconName.Search => """<circle cx="11" cy="11" r="7"/><path d="M20 20l-4-4"/>""",
        IconName.Cart => """<path d="M3 4h2l2 12h12l2-8H6"/><circle cx="9" cy="20" r="1.5"/><circle cx="18" cy="20" r="1.5"/>""",
        IconName.Pantry => """<path d="M4 21V8l8-5 8 5v13zM9 21v-6h6v6"/>""",
        IconName.Flame => """<path d="M12 3c1 4 6 6 6 11a6 6 0 0 1-12 0c0-3 2-4 2-7 2 1 3 3 3 5 1-2 1-6 1-9z"/>""",
        IconName.Timer => """<circle cx="12" cy="13" r="8"/><path d="M12 9v4l2.5 2M9 2h6"/>""",
        IconName.People => """<circle cx="9" cy="8" r="3.5"/><path d="M2.5 20a6.5 6.5 0 0 1 13 0M16 4.5a3.5 3.5 0 0 1 0 7M21.5 20a6.5 6.5 0 0 0-4-6"/>""",
        IconName.Leaf => """<path d="M5 19c0-9 6-14 15-14 0 9-5 15-14 15zM5 19l8-8"/>""",
        IconName.Settings => """<path d="M4 6h10M18 6h2M4 12h4M12 12h8M4 18h12M20 18h0"/><circle cx="16" cy="6" r="2"/><circle cx="10" cy="12" r="2"/><circle cx="18" cy="18" r="2"/>""",
        IconName.Play => """<path d="M7 5l12 7-12 7z"/>""",
        IconName.Pause => """<path d="M8 5v14M16 5v14"/>""",
        IconName.List => """<path d="M8 6h12M8 12h12M8 18h12M4 6h0M4 12h0M4 18h0"/>""",
        IconName.Edit => """<path d="M4 20h4L19 9l-4-4L4 16z"/>""",
        IconName.Trash => """<path d="M4 7h16M9 7V4h6v3M6 7l1 13h10l1-13"/>""",
        IconName.Warning => """<path d="M12 3l10 18H2zM12 10v5M12 18h0"/>""",
        IconName.Info => """<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h0"/>""",
        IconName.Link => """<path d="M14 4h6v6M20 4l-9 9M18 14v6H4V6h6"/>""",
        IconName.Grip => """<circle cx="3" cy="3" r="1.5"/><circle cx="9" cy="3" r="1.5"/><circle cx="3" cy="9" r="1.5"/><circle cx="9" cy="9" r="1.5"/><circle cx="3" cy="15" r="1.5"/><circle cx="9" cy="15" r="1.5"/>""",
        IconName.Sun => """<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M2 12h2M20 12h2M5 5l1.5 1.5M17.5 17.5L19 19M5 19l1.5-1.5M17.5 6.5L19 5"/>""",
        IconName.Moon => """<path d="M20 14A8 8 0 1 1 10 4a6 6 0 0 0 10 10z"/>""",
        IconName.ChevronUp => """<path d="M6 15l6-6 6 6"/>""",
        IconName.ChevronDown => """<path d="M6 9l6 6 6-6"/>""",
        IconName.Bell => """<path d="M6 16V10a6 6 0 0 1 12 0v6l2 2H4zM10 21h4"/>""",
        IconName.Fridge => """<rect x="5" y="2" width="14" height="20" rx="2"/><path d="M5 10h14M9 5v2M9 13v3"/>""",
        _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
    };
}
