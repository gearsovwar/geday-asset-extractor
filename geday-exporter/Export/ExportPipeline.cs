namespace GedayExporter.Export;

/// <summary>The default mode: scan, queue, export in bounded chunks, decode audio, report.</summary>
internal static class ExportPipeline
{
    public static async Task RunAsync(DefaultFileProvider provider, ExporterOptions o)
    {
        var categories = o.Categories;
        var outDir = o.OutDir;

        // E-Day animations are ACL-compressed, which only the native CUE4Parse-Natives
        // library can decode. When it isn't next to the exporter, drop animations up front
        // with one clear note instead of loading every package only to fail per-asset.
        if (categories.Contains("animations") && !CUE4ParseNatives.IsFeatureAvailable("ACL"))
        {
            Log.Warning("Animations were requested but the CUE4Parse-Natives library (the ACL " +
                        "decoder) isn't next to the exporter, so animations will be skipped. " +
                        "See the README's animation note.");
            categories.Remove("animations");
        }

        var imagesOnly = o.ImagesOnly;

        // --changed-since: diff against the old snapshot first, then export only what's new.
        HashSet<string>? onlyPackages = null;
        if (o.ChangedSince != null)
        {
            onlyPackages = ChangedPackages(provider, o);
            if (onlyPackages.Count == 0)
            {
                Log.Information("Nothing was added or changed since that snapshot, nothing to export.");
                return;
            }
        }

        // Localization tables are independent of the package pipeline.
        if (o.Has("text"))
        {
            await TextExport.RunAsync(provider, o, CancellationToken.None);
            if (categories.Count == 1)
                return;
        }

        // Texture embedding is memory-heavy (each export holds decoded PNGs in flight).
        // Full ProcessorCount (16) parallel 4K-texture embeds thrash memory and hang the
        // full-batch run. Default to a conservative value; override with GEDAY_PARALLEL.
        var gpExplicit = int.TryParse(Environment.GetEnvironmentVariable("GEDAY_PARALLEL"), out var gp) && gp > 0;
        var parallelism = gpExplicit ? gp : Math.Min(4, Environment.ProcessorCount);
        Log.Information("Parallelism: {N}{Flag}", parallelism, gpExplicit ? " (user-set)" : " (auto)");
        var session = new ExportSession
        {
            MaxDegreeOfParallelism = parallelism
        };

        var q = await ExportQueue.BuildAsync(provider, o, session, onlyPackages);
        var skipped = q.Skipped;
        var imgFiles = q.ImageFiles;
        var tmFiles = q.TexMeshFiles;

        if (tmFiles.Count > 0)
            Log.Information("Found {Count} class-check candidates, loading and writing in bounded chunks.", tmFiles.Count);

        if (imagesOnly)
        {
            Log.Information("Image candidates found: {Count}", imgFiles.Count);
            if (imgFiles.Count == 0)
            {
                Log.Warning("No image assets matched the filters.");
                return;
            }
        }
        else if (q.TotalQueued == 0)
        {
            Log.Warning("No assets queued for export.");
            return;
        }

        if (!imagesOnly)
            Log.Information("Queued {Count} assets (~{Size:F2} GB estimated)", q.TotalQueued, q.EstimatedBytes / (1024.0 * 1024 * 1024));
        if (skipped.Count > 0)
            Log.Information("{Count} assets skipped due to missing mappings or load errors", skipped.Count);
        if (q.PayloadSkips > 0)
            Log.Information("Skipped {Count} payload companion files (.uexp/.ubulk/.uptnl), " +
                            "their bytes ship inside the raw dumps of their packages.", q.PayloadSkips);

        if (o.DryRun)
        {
            Log.Information("Dry run complete. No files were written.");
            return;
        }

        var paks = new PakTracker(provider, imagesOnly ? imgFiles : null);
        Log.Information("Mounted {Count} containers", paks.Names.Count);

        var reporter = new ExportProgressReporter(paks, imagesOnly, categories.Contains("images"));
        var progress = new Progress<ExportProgress>(reporter.Report);

        using var stop = StopSignal.Install();
        var cts = stop.Cts;

        var options = CreateExportOptions(o);
        var animOptions = new ExportOptions(
            meshFormat: o.AnimFormat == "actorx" ? EMeshFormat.ActorX : EMeshFormat.UEFormat);
        var results = new List<ExportResult>();
        if (imagesOnly)
        {
            await ChunkedExport.RunImagesAsync(provider, imgFiles, parallelism, outDir, options, progress,
                skipped, results, cts);
        }
        else if (tmFiles.Count > 0)
        {
            // Mixed modes: raw/map/audio references were queued directly into
            // `session`; flush them first so their files land immediately too.
            if (q.SessionQueued > 0)
                results.AddRange(await session.RunAsync(outDir, options, progress, cts.Token));
            await ChunkedExport.RunTexturesAndMeshesAsync(provider, tmFiles, categories, parallelism,
                gpExplicit, gp, outDir, options, animOptions, o.AnimPreview, o.AnimMesh,
                o.AnimQuality == "high", o.GcMaterial, o.GcSkin, progress, skipped, results, cts);
        }
        else
        {
            results.AddRange(await session.RunAsync(outDir, options, progress, cts.Token));
        }

        // Wwise media pass: .ubulk -> .wem -> .wav via bundled vgmstream-cli.
        int audioOk = 0, audioFail = 0;
        if (q.AudioMedia.Count > 0)
        {
            var decoded = await WwiseAudio.DecodeWwiseMediaAsync(q.AudioMedia, outDir, cts.Token);
            (audioOk, audioFail) = (decoded.Ok, decoded.Failed);
            if (o.AudioNames && decoded.Outputs.Count > 0 && !cts.IsCancellationRequested)
            {
                await AudioEventNames.WriteAsync(provider, decoded.Outputs, outDir, cts.Token);
                var mediaNames = await AudioMediaNames.WriteAsync(provider, decoded.Outputs, outDir, cts.Token);
                if (!cts.IsCancellationRequested)
                    await DialogCharacters.WriteAsync(provider, decoded.Outputs, mediaNames, outDir, cts.Token);
            }
        }

        reporter.ClearStatusLine();

        var success = results.Count(r => r.Success) + audioOk;
        var failed = results.Count - results.Count(r => r.Success) + audioFail;
        if (cts.IsCancellationRequested)
        {
            Log.Warning("Stopped by request. Success: {Success}, Failed: {Failed}", success, failed);
            Environment.ExitCode = ExitCodes.Cancelled;
        }
        else
        {
            Log.Information("Export complete. Success: {Success}, Failed: {Failed}", success, failed);
        }

        if (skipped.Count > 0)
        {
            var skipLog = Path.Combine(outDir, "skipped.log");
            await File.WriteAllLinesAsync(skipLog, skipped);
            Log.Information("Wrote skipped list to {SkipLog}", skipLog);
        }
    }

    private static HashSet<string> ChangedPackages(DefaultFileProvider provider, ExporterOptions o)
    {
        var older = BuildSnapshot.Read(o.ChangedSince!);
        var current = SnapshotBuilder.Build(provider, o.GameDir);
        var diff = SnapshotDiff.Compare(older, current);
        var packages = diff.PackagesToExport();
        Log.Information("Changes since {Old}: {Added} added, {Changed} changed, {Removed} removed -> {Packages} packages to consider",
            older.Label, diff.Added, diff.Changed, diff.Removed, packages.Count);
        return packages;
    }

    private static ExportOptions CreateExportOptions(ExporterOptions o) =>
        new ExportOptions(
            meshFormat: EMeshFormat.Gltf2,
            textureFormat: ETextureFormat.Png,
            textureQuality: 95,
            // HDR float mips are converted back to 8-bit for PNG anyway; the RGBE path
            // doubles peak native allocations per texture and produced .hdr files nobody
            // in the images pipeline asks for.
            exportHdrTexturesAsHdr: false,
            exportAllTextureMips: false,
            // Nanite mode, "only" (default) exports the high-detail Nanite mesh
            // decoded from the cluster pages and falls back to the regular LODs when
            // a mesh has none. --nanite off restores the old LOD-0-only behaviour;
            // "first" additionally keeps the regular LODs as extra _LODn files.
            naniteMeshFormat: o.NaniteMode switch
            {
                "only" => CUE4Parse_Conversion.Options.ENaniteMeshFormat.NaniteOnly,
                "first" => CUE4Parse_Conversion.Options.ENaniteMeshFormat.NaniteFirst,
                "last" => CUE4Parse_Conversion.Options.ENaniteMeshFormat.NaniteLast,
                _ => CUE4Parse_Conversion.Options.ENaniteMeshFormat.NoNanite,
            },
            // gore/fracture morph targets use sparse accessors that many glTF
            // importers (F3D/VTK) can't load; skip them for viewable meshes
            exportMorphTargets: false,
            // Every part of a weapon embeds the same texture set; capping the size keeps
            // a 13-part gun from weighing 350 MB. Full-size PNGs are still exported
            // separately when textures are part of the run.
            embedMeshTextures: o.EmbedMeshTextures,
            meshTextureMaxSize: o.MeshTextureSize
        );
}
