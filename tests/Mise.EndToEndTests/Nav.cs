using Microsoft.Playwright;

namespace Mise.EndToEndTests;

internal static class Nav
{
    /// <summary>A link in the visible main navigation: the desktop sidebar or the phone tab bar. Role locators skip
    /// the hidden one, so the two never collide.</summary>
    public static ILocator MainNav(IPage page, string link) =>
        page.GetByRole(AriaRole.Navigation, new() { Name = "Main" })
            .GetByRole(AriaRole.Link, new() { Name = link });
}
