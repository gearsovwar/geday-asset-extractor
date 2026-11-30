namespace GedayExporter.Modes;

/// <summary>--dump-meta and --dump-json: structured dumps for research and diffing.</summary>
internal static class Dumps
{
    /// <summary>--dump-meta: IoStore export metadata (offsets, sizes, names, flags) to meta.json.</summary>
    public static void DumpMeta(DefaultFileProvider provider, ExporterOptions o)
    {
        var filters = o.Filters;
        var outDir = o.OutDir;

        Directory.CreateDirectory(outDir);
        var meta = new List<Dictionary<string, object>>();
        foreach (var file in provider.Files.Values)
        {
            if (!file.IsUePackage) continue;
            var lp = file.Path.ToLowerInvariant();
            if (filters.Count > 0 && !filters.Any(f => lp.Contains(f))) continue;
            try
            {
                var pkg = provider.LoadPackage(file);
                if (pkg is not CUE4Parse.UE4.Assets.IoPackage ioPkg) continue;
                var exports = new List<Dictionary<string, object>>();
                for (int i = 0; i < ioPkg.ExportMap.Length; i++)
                {
                    var e = ioPkg.ExportMap[i];
                    var fname = ioPkg.CreateFNameFromMappedName(e.ObjectName);
                    exports.Add(new Dictionary<string, object>
                    {
                        ["Index"] = i,
                        ["CookedSerialOffset"] = (long)e.CookedSerialOffset,
                        ["CookedSerialSize"] = (long)e.CookedSerialSize,
                        ["ObjectName"] = fname.Text,
                        ["ObjectFlags"] = e.ObjectFlags.ToString(),
                    });
                }
                meta.Add(new Dictionary<string, object>
                {
                    ["Path"] = file.Path,
                    ["Exports"] = exports
                });
            }
            catch (Exception ex) { Log.Warning("dump-meta failed {Path}: {Msg}", file.Path, ex.Message); }
        }
        var outPath = Path.Combine(outDir, "meta.json");
        File.WriteAllText(outPath, JsonConvert.SerializeObject(meta, Formatting.Indented));
        Log.Information("dump-meta complete: {Count} packages -> {OutPath}", meta.Count, outPath);
        return;
    }

    /// <summary>
    /// --dump-json: each matching package's full parsed property tree as JSON. Reads VALUES
    /// against the mappings (unlike a raw byte diff), so it's the basis for stat extraction
    /// and noise-free structured diffs. Resumable, and self-limits per run (GEDAY_MAXDUMP).
    /// </summary>
    public static async Task DumpJsonAsync(DefaultFileProvider provider, ExporterOptions o)
    {
        var filters = o.Filters;
        var outDir = o.OutDir;

        Directory.CreateDirectory(outDir);
        int dumped = 0;
        int newThisRun = 0;
        // self-limit: exit cleanly after N new dumps so a single process never accumulates enough
        // loaded packages to OOM. The driver re-runs (resumable skip) until true completion.
        int maxNew = int.TryParse(Environment.GetEnvironmentVariable("GEDAY_MAXDUMP"), out var md) && md > 0 ? md : 250;
        // Swallow per-node serialization errors instead of crashing, and keep depth shallow so a
        // pathological object graph can't StackOverflow the process (which is uncatchable).
        var jsonSettings = new JsonSerializerSettings
        {
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            MaxDepth = 24,
            Error = (s, e) => e.ErrorContext.Handled = true
        };
        foreach (var file in provider.Files.Values)
        {
            if (!file.IsUePackage) continue;
            var lp = file.Path.ToLowerInvariant();
            if (filters.Count > 0 && !filters.Any(f => lp.Contains(f))) continue;
            var outPath = Path.Combine(outDir, file.Path.Replace('/', '_') + ".json");
            if (File.Exists(outPath)) { dumped++; continue; }   // resumable: skip already dumped
            Log.Information("dumping {Path}", file.Path);  // so we can see which asset crashes
            try
            {
                var pkg = provider.LoadPackage(file);
                if (pkg == null) continue;
                var exports = pkg.GetExports().ToList();  // all exports incl. value-holding sub-objects
                if (exports.Count == 0) continue;
                var json = JsonConvert.SerializeObject(exports, Formatting.None, jsonSettings);
                await File.WriteAllTextAsync(outPath, json);
                dumped++;
                newThisRun++;
                if (newThisRun >= maxNew)
                {
                    Log.Information("dump-json LIMIT reached ({New} new this run); exiting cleanly, re-run to resume", newThisRun);
                    return;
                }
            }
            catch (Exception ex) { Log.Warning("dump-json failed {Path}: {Msg}", file.Path, ex.Message); }
            // the provider holds each loaded package's buffers; nudge GC periodically so a long
            // dump doesn't accumulate them into an OOM. (still resumable if it does OOM)
            if (dumped % 150 == 0) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        }
        Log.Information("dump-json complete: {Count} assets", dumped);
        return;
    }
}
