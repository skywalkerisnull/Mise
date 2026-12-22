using System.Security.Claims;
using Mise.Server.Auth;
using Mise.Server.Web.Components.Ui;

namespace Mise.Server.Web;

/// <summary>One place in the app's navigation. <paramref name="Covers"/> are the path prefixes that make it active.</summary>
public sealed record NavItem(string Text, string Href, IconName Icon, string[] Covers);

/// <summary>
/// The app's navigation: the desktop sidebar, the phone tab bar and the More page. Lists only the pages that exist;
/// products and roast guides are for parents (the server still checks every action).
/// </summary>
public static class AppNav
{
    private static readonly NavItem Plan = new("Plan", "/plan", IconName.Calendar, ["/plan"]);
    private static readonly NavItem Recipes = new("Recipes", "/recipes", IconName.Book, ["/recipes", "/meals"]);
    private static readonly NavItem WhatCanWeMake = new("What can we make", "/what-can-we-make", IconName.Search, ["/what-can-we-make"]);
    private static readonly NavItem Cook = new("Cook", "/cook", IconName.Flame, ["/cook"]);
    private static readonly NavItem Shopping = new("Shopping", "/shopping", IconName.Cart, ["/shopping"]);
    private static readonly NavItem Pantry = new("Pantry", "/pantry", IconName.Pantry, ["/pantry"]);
    private static readonly NavItem Products = new("Products", "/products", IconName.Link, ["/products"]);
    private static readonly NavItem Freezer = new("Freezer", "/freezer", IconName.Freezer, ["/freezer"]);
    private static readonly NavItem Takeaway = new("Takeaway places", "/takeaway", IconName.Takeaway, ["/takeaway"]);
    private static readonly NavItem People = new("People", "/people", IconName.People, ["/people"]);
    private static readonly NavItem RoastGuides = new("Roast guides", "/roasts", IconName.Timer, ["/roasts"]);

    private static readonly NavItem[] ParentSidebar =
    [
        Plan, Recipes, WhatCanWeMake, Cook, Shopping, Pantry, Products, Freezer, Takeaway, People, RoastGuides,
    ];

    private static readonly NavItem[] ChildSidebar = [.. ParentSidebar.Where(i => i != RoastGuides && i != Products)];

    private static readonly NavItem[] TabItems =
    [
        Plan,
        // On phone "What can we make?" sits under Recipes (flow-sitemap); on desktop it has its own sidebar item.
        Recipes with { Covers = ["/recipes", "/meals", "/what-can-we-make"] },
        Cook,
        Shopping,
        new("More", "/more", IconName.Menu, ["/more", "/settings", "/notifications", "/pantry", "/products", "/freezer", "/takeaway", "/people", "/roasts"]),
    ];

    private static readonly NavItem[] ParentMore = [Pantry, Products, Freezer, Takeaway, People, RoastGuides];
    private static readonly NavItem[] ChildMore = [Pantry, Freezer, Takeaway, People];

    public static IReadOnlyList<NavItem> Sidebar(bool isParent) => isParent ? ParentSidebar : ChildSidebar;

    public static IReadOnlyList<NavItem> Tabs => TabItems;

    /// <summary>Each place's own colour, in the sidebar, the phone's tab bar and on the More page. Recipes, the freezer and takeaway have their meals' colour.</summary>
    public static string? Tone(NavItem item) => item.Href switch
    {
        "/plan" => "k-plan",
        "/recipes" => "k-recipe",
        "/what-can-we-make" => "k-find",
        "/cook" => "k-cook",
        "/shopping" => "k-shopping",
        "/pantry" => "k-pantry",
        "/products" => "k-products",
        "/freezer" => "k-freezer",
        "/takeaway" => "k-takeaway",
        "/people" => "k-people",
        "/roasts" => "k-roasts",
        "/more" => "k-more",
        _ => null,
    };

    public static IReadOnlyList<NavItem> More(bool isParent) => isParent ? ParentMore : ChildMore;

    /// <summary>
    /// Whether <paramref name="path"/> ("/" + the base-relative path, no query or fragment) is within the item:
    /// equal to one of its Covers entries or below it, whole segments only.
    /// </summary>
    public static bool IsActive(NavItem item, string path)
    {
        foreach (var prefix in item.Covers)
        {
            if (string.Equals(path, prefix, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Who is signed in, as far as the app chrome cares. Authorisation itself stays with the policies.</summary>
public static class SignedIn
{
    /// <summary>Which sign-in this is, to compare and nothing else (a hash): a phone's offline changes are only sent as the
    /// person who made them.</summary>
    public static string Key(ClaimsPrincipal user) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes("mise|" + (user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.Identity?.Name ?? ""))))[..16];

    /// <summary>A parent or a child of the household (the fallback policy's test).</summary>
    public static bool IsMember(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
        && (user.HasClaim(MiseRoles.ClaimType, MiseRoles.Parent) || user.HasClaim(MiseRoles.ClaimType, MiseRoles.Child));

    public static bool IsParent(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.HasClaim(MiseRoles.ClaimType, MiseRoles.Parent);

    /// <summary>The display name, or "You".</summary>
    public static string Name(ClaimsPrincipal user) =>
        string.IsNullOrWhiteSpace(user.Identity?.Name) ? "You" : user.Identity.Name;
}
