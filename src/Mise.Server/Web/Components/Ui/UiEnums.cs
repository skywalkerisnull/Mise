namespace Mise.Server.Web.Components.Ui;

/// <summary>The SCREENS-SPEC icon set, plus Minus and Info.</summary>
public enum IconName
{
    Recipe, Freezer, Leftovers, Takeaway, Vote, Plus, Minus, Close, Check, ChevronLeft, ChevronRight, Menu,
    Calendar, Book, Search, Cart, Pantry, Flame, Timer, People, Leaf, Settings, Play, Pause, List, Edit, Trash,
    Warning, Info, Link, Grip, Sun, Moon,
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
