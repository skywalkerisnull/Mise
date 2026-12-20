using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Mise.Server.Infrastructure;

/// <summary>
/// Which build this is, as the browser sees it: different for every build, and says nothing about it (a hash). The page
/// carries it, every response repeats it (<see cref="Header"/>) and it's written into the service worker, so a deploy
/// replaces what a device has cached and reloads an app left open (ADR-0006).
/// </summary>
public static class AppVersion
{
    public const string Header = "X-Mise";

    public static string Id { get; } = Of(typeof(AppVersion).Assembly);

    private static string Of(Assembly assembly) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}|{assembly.ManifestModule.ModuleVersionId}")))[..12];
}
