namespace Mise.Server.Web.Components.Ui;

/// <summary>The SCREENS-SPEC icon set, plus Minus, Info, Bell (notifications) and Fridge.</summary>
public enum IconName
{
    Recipe, Freezer, Leftovers, Takeaway, Vote, Plus, Minus, Close, Check, ChevronLeft, ChevronRight, Menu,
    Calendar, Book, Search, Cart, Pantry, Flame, Timer, People, Leaf, Settings, Play, Pause, List, Edit, Trash,
    Warning, Info, Link, Grip, Sun, Moon, ChevronUp, ChevronDown, Bell, Fridge,
}

/// <summary>Meal kind colour: maps to <c>k-recipe</c>, <c>k-freezer</c>, <c>k-leftovers</c>, <c>k-takeaway</c>.</summary>
public enum KindTone { Recipe, Freezer, Leftovers, Takeaway }

public enum ButtonVariant { Primary, Secondary, Ghost, Danger, DangerSecondary, Accent }

public enum UiSize { Sm, Md, Lg }

public enum ChipVariant { Default, Kind, Accent, Outline, Selected, Danger, Success, Warn }

public enum ChipElement { Span, Link, Button, Label }

public enum DayBlockState { Filled, Empty, Vote }

public enum CardVariant { Surface, Outline, Plain, Add }

public enum AlertTone { Info, Success, Warn, Error }

/// <summary>Class names shared by several components.</summary>
public static class Ui
{
    public static string KindClass(KindTone kind) => kind switch
    {
        KindTone.Recipe => "k-recipe",
        KindTone.Freezer => "k-freezer",
        KindTone.Leftovers => "k-leftovers",
        KindTone.Takeaway => "k-takeaway",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    internal static string? KindClass(KindTone? kind) => kind is { } k ? KindClass(k) : null;
}

/// <summary>One choice in a <c>Segmented</c> control: the submitted value, its label and an optional icon.</summary>
public sealed record SegmentedOption(string Value, string Text, IconName? Icon = null);

/// <summary>One link in a <c>Tabs</c> strip. Active marks the current page.</summary>
public sealed record TabItem(string Text, string Href, bool Active);

/// <summary>One option in a <c>SelectField</c>.</summary>
public sealed record SelectOption(string Value, string Text);

/// <summary>
/// Which overlay an <c>Overlay</c> renders: bottom sheet (phone), side drawer (desktop), centred dialog, or a Panel:
/// one markup that is a bottom sheet below 64rem and a right-hand drawer from 64rem (opened by <c>panel.js</c>).
/// </summary>
public enum OverlayKind { Sheet, Drawer, Dialog, Panel }
