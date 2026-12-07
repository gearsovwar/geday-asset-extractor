using System.Diagnostics;
using System.Text.RegularExpressions;

namespace GedayGui.Core;

/// <summary>File-system helpers shared by the windows.</summary>
internal static class Paths
{
    private static readonly Regex RunFolderName = new(@"^\d{4}-\d{2}-\d{2}_\d{6}_.+$", RegexOptions.Compiled);

    /// <summary>
    /// Finds the folder holding the game's IoStore containers. Accepts the Paks folder
    /// itself or any ancestor (install root, FairlightConcept, Content) up to 4 levels deep.
    /// </summary>
    public static string? ResolvePaksDir(string? picked)
    {
        if (string.IsNullOrWhiteSpace(picked)) return null;
        try
        {
            picked = picked.Trim();
            if (!Directory.Exists(picked)) return null;
            if (HasContainers(picked)) return picked;
            return SearchForPaks(picked, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // Any platform's IoStore containers: Steam is "pakchunk*-Windows.utoc", the Xbox/Microsoft
    // Store (GDK) build is "pakchunk*-WinGDK.utoc". Match the suffix-agnostic form so both are found.
    private static bool HasContainers(string dir) =>
        Directory.EnumerateFiles(dir, "pakchunk*.utoc").Any();

    private static string? SearchForPaks(string dir, int depth)
    {
        if (depth > 4) return null;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                // Match any folder that holds containers, not just one named "Paks" - the Xbox
                // layout (D:\XboxGames\...\Content\Paks) and others still resolve.
                if (HasContainers(sub)) return sub;
                var hit = SearchForPaks(sub, depth + 1);
                if (hit is not null) return hit;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable subfolder: skip it.
        }
        return null;
    }

    public static int CountContainers(string paksDir)
    {
        try { return Directory.EnumerateFiles(paksDir, "*.utoc").Count(); }
        catch { return 0; }
    }

    /// <summary>
    /// Every run writes into a fresh "yyyy-MM-dd_HHmmss_tag" subfolder so files from
    /// earlier runs never mix with new ones. If <paramref name="outputDir"/> already is
    /// such a run folder, the new run goes next to it instead of inside it.
    /// </summary>
    public static string CreateRunFolder(string outputDir, string tag)
    {
        var baseOut = Path.TrimEndingDirectorySeparator(outputDir.Trim());
        if (RunFolderName.IsMatch(Path.GetFileName(baseOut)))
            baseOut = Path.GetDirectoryName(baseOut) ?? baseOut;
        var safeTag = string.Concat(tag.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        var runOut = Path.Combine(baseOut, $"{DateTime.Now:yyyy-MM-dd_HHmmss}_{safeTag}");
        Directory.CreateDirectory(runOut);
        return runOut;
    }

    public static string DefaultOutputDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "EdayExtract");

    public static void OpenInExplorer(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("Could not open folder " + dir + ": " + ex.Message);
        }
    }

    /// <summary>Cache file name for a pak path. Shared with the exporter (shared/ThumbNaming.cs).</summary>
    public static string ThumbName(string pakPath) => Geday.Shared.ThumbNaming.ThumbName(pakPath);

    public static string KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".glb" or ".gltf" => "3D mesh",
        ".wav" or ".ogg" or ".wem" => "audio",
        ".json" => "property dump",
        ".jmap" or ".usmap" => "mappings",
        ".umap" => "map file",
        ".uasset" or ".uexp" or ".ubulk" => "raw asset copy",
        ".csv" or ".txt" or ".log" => "text",
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp" or ".dds" or ".exr" => "image",
        _ => "file",
    };

    public static string FormatSize(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):F1} GB"
        : bytes >= 1L << 20 ? $"{bytes / 1048576.0:F1} MB"
        : bytes >= 1024 ? $"{bytes / 1024.0:F0} KB"
        : bytes + " B";

    public static (double Mb, int Files) CacheStats()
    {
        try
        {
            if (!Directory.Exists(AppInfo.CacheDir)) return (0, 0);
            long total = 0;
            int count = 0;
            foreach (var f in Directory.EnumerateFiles(AppInfo.CacheDir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(f).Length; count++; } catch { /* vanished */ }
            }
            return (total / 1048576.0, count);
        }
        catch { return (0, 0); }
    }

    public static void ClearCache()
    {
        try
        {
            if (Directory.Exists(AppInfo.CacheDir))
                foreach (var f in Directory.EnumerateFiles(AppInfo.CacheDir, "*", SearchOption.AllDirectories))
                    try { File.Delete(f); } catch { /* in use */ }
            Directory.CreateDirectory(AppInfo.CacheDir);
        }
        catch (Exception ex)
        {
            AppLog.Warn("Cache clear failed: " + ex.Message);
        }
    }

    /// <summary>Keeps the thumbnail cache under <paramref name="limitMb"/> by deleting the
    /// oldest PNGs first.</summary>
    public static void PruneCache(int limitMb)
    {
        if (limitMb <= 0) return;
        try
        {
            long cap = (long)limitMb * 1048576;
            var files = new DirectoryInfo(AppInfo.CacheDir).EnumerateFiles("*.png")
                .OrderBy(f => f.LastWriteTimeUtc).ToList();
            long total = files.Sum(f => f.Length);
            foreach (var fi in files)
            {
                if (total <= cap) break;
                try { fi.Delete(); total -= fi.Length; } catch { /* in use */ }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Cache prune failed: " + ex.Message);
        }
    }

    /// <summary>Start-up housekeeping: scratch previews from last session, the v1 cache
    /// that lived in the roaming profile, and its stray temp folders.</summary>
    public static void CleanupStaleFiles()
    {
        TryDeleteDir(AppInfo.TempDir);
        TryDeleteDir(Path.Combine(AppInfo.RoamingDir, "cache"));       // v1 location
        TryDeleteDir(Path.Combine(Path.GetTempPath(), "geday-thumbs"));  // v1
        TryDeleteDir(Path.Combine(Path.GetTempPath(), "geday-big"));     // v1
        var live = Path.Combine(Path.GetTempPath(), "geday-thumbs-live"); // v1
        try
        {
            if (Directory.Exists(live))
                foreach (var d in Directory.GetDirectories(live))
                    if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1))
                        TryDeleteDir(d);
        }
        catch { /* best effort */ }
    }

    public static void TryDeleteDir(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch { /* in use or already gone */ }
    }
}
