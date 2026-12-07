namespace GedayExporter.Modes;

/// <summary>--skeleton-index: scans every package, records each skeletal mesh's and animation's
/// referenced skeleton and bone names into skeleton-index.json. The GUI's animation viewer reads
/// it to offer only meshes that can actually play a given clip (same skeleton or enough shared
/// bones), including doors and props. Discovery is dynamic: a rescan after a game update picks up
/// new characters with no code changes.</summary>
internal static class SkeletonIndexBuilder
{
    private const int LoadTimeoutSeconds = 25;
    private const int ProgressEvery = 50;

    public static async Task RunAsync(DefaultFileProvider provider, ExporterOptions o)
    {
        Directory.CreateDirectory(o.OutDir);
        var outFile = SkeletonIndexFile.PathIn(o.OutDir);

        var files = provider.Files.Values
            .Where(f => f.IsUePackage)
            .Where(f => o.Filters.Count == 0 || o.Filters.Any(flt => f.Path.ToLowerInvariant().Contains(flt)))
            .ToList();

        int total = files.Count;
        Log.Information("Building skeleton index from {Total} packages (this can take a while)...", total);

        var entries = new ConcurrentBag<SkeletonAsset>();
        // A skeleton is shared by many meshes/anims; resolve its bones once.
        var skelBones = new ConcurrentDictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        int done = 0, meshCount = 0, animCount = 0;

        await Parallel.ForEachAsync(files,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            async (f, ct) =>
            {
                try
                {
                    var obj = await AssetLoading.LoadWithTimeout(
                        () => AssetLoading.LoadPrimaryExport(provider, f),
                        TimeSpan.FromSeconds(LoadTimeoutSeconds));

                    switch (obj)
                    {
                        case USkeletalMesh sm:
                        {
                            var bones = BoneNames(sm.ReferenceSkeleton);
                            if (bones.Length > 0)
                            {
                                entries.Add(new SkeletonAsset(
                                    f.PathWithoutExtension, sm.Name, "mesh",
                                    sm.Skeleton?.ResolvedObject?.GetPathName() ?? sm.Skeleton?.Name ?? "", bones));
                                Interlocked.Increment(ref meshCount);
                            }
                            break;
                        }
                        case UAnimSequence an:
                        {
                            var skelPath = an.Skeleton?.ResolvedObject?.GetPathName() ?? an.Skeleton?.Name ?? "";
                            var bones = AnimBones(an, skelPath, skelBones);
                            entries.Add(new SkeletonAsset(
                                f.PathWithoutExtension, an.Name, "anim", skelPath, bones));
                            Interlocked.Increment(ref animCount);
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // One unreadable asset must never sink the scan.
                    Log.Debug("skeleton-index skip {Path}: {Msg}", f.Path, ex.Message);
                }
                finally
                {
                    int d = Interlocked.Increment(ref done);
                    if (d % ProgressEvery == 0 || d == total)
                        Log.Information("Scan progress: {Done}/{Total}", d, total);
                }
            });

        var index = new SkeletonIndexFile
        {
            BuiltUtc = DateTime.UtcNow.ToString("o"),
            Assets = entries.OrderBy(a => a.Path, StringComparer.OrdinalIgnoreCase).ToList(),
        };
        index.Save(outFile);
        Log.Information("skeleton index written: {Meshes} meshes, {Anims} animations -> {Path}",
            meshCount, animCount, outFile);
    }

    // The clip's own skeleton carries the full bone list; resolve it once per skeleton path.
    private static string[] AnimBones(UAnimSequence an, string skelPath,
        ConcurrentDictionary<string, string[]> cache)
    {
        if (skelPath.Length > 0 && cache.TryGetValue(skelPath, out var cached))
            return cached;

        string[] bones = Array.Empty<string>();
        try
        {
            if (an.Skeleton?.Load() is USkeleton usk)
                bones = BoneNames(usk.ReferenceSkeleton);
        }
        catch { /* skeleton import missing or unreadable; path-only match still works */ }

        if (skelPath.Length > 0)
            cache[skelPath] = bones;
        return bones;
    }

    private static string[] BoneNames(FReferenceSkeleton? refSkel) =>
        refSkel?.FinalRefBoneInfo is { Length: > 0 } info
            ? info.Select(b => b.Name.Text).ToArray()
            : Array.Empty<string>();
}
