namespace GedayExporter;

internal static class PathSafety
{
    /// <summary>True when <paramref name="path"/> is <paramref name="root"/> or inside it.
    /// Both must already be full paths. Used to stop container paths containing "../"
    /// from writing outside the output folder.</summary>
    public static bool IsUnder(string path, string root)
    {
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        root = Path.TrimEndingDirectorySeparator(root);
        return path.Equals(root, cmp) ||
               path.StartsWith(root + Path.DirectorySeparatorChar, cmp);
    }
}
