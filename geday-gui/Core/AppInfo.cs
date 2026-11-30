using System.Reflection;

namespace GedayGui.Core;

/// <summary>Product identity and well-known folders. The version comes from the assembly
/// (set once in the .csproj), so the title bar, About page and logs can never disagree.</summary>
internal static class AppInfo
{
    public const string Name = "E-Day Asset Extractor";
    public const string FullName = "Gears of War: E-Day Asset Extractor (unofficial)";

    public static string Version { get; } = ResolveVersion();

    /// <summary>Roaming: small, user-meaningful state (settings.json). Kept at the v1 path
    /// so existing installs keep their settings.</summary>
    public static string RoamingDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "geday-gui");

    /// <summary>Local: bulky or machine-specific data (thumbnail cache, logs). Caches do
    /// not belong in a roaming profile.</summary>
    public static string LocalDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "geday-gui");

    public static string SettingsPath => Path.Combine(RoamingDir, "settings.json");
    public static string CacheDir => Path.Combine(LocalDir, "cache");
    public static string LogDir => Path.Combine(LocalDir, "logs");

    /// <summary>Scratch space for one-off previews; wiped on every start.</summary>
    public static string TempDir => Path.Combine(Path.GetTempPath(), "geday-gui");

    private static string ResolveVersion()
    {
        var asm = typeof(AppInfo).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(info))
        {
            // Strip the "+<commit sha>" suffix the SDK appends to informational versions.
            var plus = info.IndexOf('+');
            return plus > 0 ? info[..plus] : info;
        }
        return asm.GetName().Version?.ToString(3) ?? "dev";
    }
}
