namespace GedayExporter.Mounting;

/// <summary>Finds and attaches the type mappings (.usmap / .jmap) the game's unversioned
/// packages need.</summary>
internal static class Mappings
{
    /// <summary>
    /// Attaches mappings to <paramref name="provider"/>: an explicit --mappings file wins
    /// outright, otherwise well-known locations next to the game are probed (JMAP first).
    /// Returns false — with <see cref="Environment.ExitCode"/> set — only when an explicit
    /// file is missing or unreadable. Auto-detection never fails the run.
    /// </summary>
    public static bool TryLoad(DefaultFileProvider provider, string gameDir, string? explicitMappings)
    {
        if (!string.IsNullOrEmpty(explicitMappings))
        {
            var full = Path.GetFullPath(explicitMappings);
            if (!File.Exists(full))
            {
                Log.Error("Mappings file not found: {MappingsPath}", full);
                Environment.ExitCode = ExitCodes.Usage;
                return false;
            }
            try
            {
                provider.MappingsContainer = full.EndsWith(".jmap", StringComparison.OrdinalIgnoreCase)
                    ? new CUE4Parse.MappingsProvider.Jmap.JmapTypeMappingsProvider(full)
                    : new FileUsmapTypeMappingsProvider(full);
                Log.Information("Loaded explicit mappings from {MappingsPath}", full);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to load mappings from {MappingsPath}", full);
                Environment.ExitCode = ExitCodes.Failed;
                return false;
            }
        }
        else
        {
            AutoDetect(provider, gameDir);
        }

        return true;
    }

    /// <summary>No --mappings given: prefer the live reflection dump (JMAP) — the shipped
    /// usmap is a partial dump with Unknown array inner types — and fall back to a usmap.</summary>
    private static void AutoDetect(DefaultFileProvider provider, string gameDir)
    {
        // Prefer the live reflection dump (JMAP) — the shipped usmap is a partial
        // dump with Unknown array inner types.  Fall back to usmap if no jmap.
        var jmapCandidates = new[]
        {
            Environment.GetEnvironmentVariable("GEDAY_JMAP"),
            Path.Combine(gameDir, "Mappings.jmap"),
            Path.Combine(gameDir, "..", "..", "Binaries", "Win64", "refl_dump.jmap"),
        };
        bool loadedJmap = false;
        foreach (var m in jmapCandidates)
        {
            if (string.IsNullOrEmpty(m)) continue;
            var full = Path.GetFullPath(m);
            if (File.Exists(full))
            {
                try
                {
                    provider.MappingsContainer = new CUE4Parse.MappingsProvider.Jmap.JmapTypeMappingsProvider(full);
                    Log.Information("Loaded JMAP mappings from {MappingsPath}", full);
                    loadedJmap = true;
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Failed to load JMAP mappings from {MappingsPath}", full);
                }
            }
        }

        if (loadedJmap)
            return;

        foreach (var full in UsmapCandidates(gameDir))
        {
            try
            {
                provider.MappingsContainer = new FileUsmapTypeMappingsProvider(full);
                Log.Information("Loaded mappings from {MappingsPath}", full);
                return;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Failed to load mappings from {MappingsPath}", full);
            }
        }

        Log.Warning("No mappings file found. Most E-Day assets need one: pass --mappings <file.usmap>, " +
                    "set GEDAY_MAPPINGS, or put Mappings_*.usmap next to the exporter or on your Desktop.");
    }

    /// <summary>
    /// Existing .usmap files to try, best first: GEDAY_MAPPINGS, the game folder, then the
    /// newest "Mappings*.usmap" next to the exporter or in Desktop/Downloads/Documents
    /// (dumpers name them Mappings_&lt;build&gt;.usmap and drop them on the Desktop).
    /// </summary>
    private static IEnumerable<string> UsmapCandidates(string gameDir)
    {
        var fixedPaths = new[]
        {
            Environment.GetEnvironmentVariable("GEDAY_MAPPINGS"),
            Path.Combine(gameDir, "Mappings.usmap"),
            Path.Combine(gameDir, "..", "..", "Binaries", "Win64", "Mappings.usmap"),
            Path.Combine(gameDir, "..", "Mappings.usmap"),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in fixedPaths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            var full = Path.GetFullPath(p);
            if (File.Exists(full) && seen.Add(full))
                yield return full;
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var searchDirs = new[]
        {
            AppContext.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            string.IsNullOrEmpty(home) ? "" : Path.Combine(home, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        var found = new List<FileInfo>();
        foreach (var dir in searchDirs)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            try
            {
                found.AddRange(new DirectoryInfo(dir).EnumerateFiles("Mappings*.usmap"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // unreadable folder: just skip it
            }
        }
        foreach (var f in found.OrderByDescending(f => f.LastWriteTimeUtc))
            if (seen.Add(f.FullName))
                yield return f.FullName;
    }
}
