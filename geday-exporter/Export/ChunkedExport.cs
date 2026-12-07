namespace GedayExporter.Export;

/// <summary>
/// Bounded-memory export: packages are loaded, classified and written in small chunks so
/// only a chunk's object graphs are alive at once. Queuing every object for one big write
/// phase is what OOM-killed large (160k+ package) runs.
/// </summary>
internal static class ChunkedExport
{
    /// <summary>Images-only runs: load + export in chunks of 128.</summary>
    public static async Task RunImagesAsync(
        DefaultFileProvider provider, List<GameFile> imgFiles, int parallelism, string outDir,
        ExportOptions options, Progress<ExportProgress> progress, List<string> skipped,
        List<ExportResult> results, CancellationTokenSource cts)
    {
        // Load + export in bounded chunks so at most `chunk` package graphs are alive
        // at once. Queuing every object for the whole run is what caused the OOM.
        const int chunk = 128;
        int doneBase = 0, totalBase = imgFiles.Count;
        // Progress callbacks fire asynchronously on a thread-pool thread AFTER the
        // handler is posted. If the handler re-reads doneBase it can observe the
        // NEXT chunk's value while reporting the CURRENT chunk's results, that
        // double-counts finished work and the bar sails past 100% (live repro:
        // "8810 of 6678"). Snapshot doneBase per chunk so each chunk reports off
        // its own starting line; stale-but-never-over counts beat racing ones.
        // Let the GUI know the real total before the first chunk loads.
        ((IProgress<ExportProgress>)progress).Report(new ExportProgress(0, totalBase, null));
        for (int i = 0; i < imgFiles.Count; i += chunk)
        {
            var batch = imgFiles.GetRange(i, Math.Min(chunk, imgFiles.Count - i));
            var chunkSession = new ExportSession { MaxDegreeOfParallelism = parallelism };
            foreach (var f in batch)
            {
                var obj = await AssetLoading.LoadWithTimeout(
                    async () => (await AssetLoading.LoadPrimaryExport(provider, f))!,
                    TimeSpan.FromSeconds(25));
                if (obj == null)
                {
                    skipped.Add($"{f.Path}: load timeout or unreadable");
                    totalBase--;
                    continue;
                }
                if (obj.ExportType.Contains("Texture") && obj.GetType() != typeof(UObject))
                    chunkSession.Add(obj);
                else
                    totalBase--;
            }
            int baseAtStart = doneBase;
            var chunkProgress = new Progress<ExportProgress>(p =>
                ((IProgress<ExportProgress>)progress).Report(new ExportProgress(baseAtStart + p.Completed,
                    totalBase, p.LastResult)));
            var chunkResults = await chunkSession.RunAsync(outDir, options, chunkProgress, cts.Token);
            results.AddRange(chunkResults);
            doneBase += chunkResults.Count;
            // Drop the object graphs this chunk loaded before reading the next one.
            chunkSession.Clear();
            GC.Collect(2, GCCollectionMode.Aggressive);
            GC.WaitForPendingFinalizers();
        }
    }

    /// <summary>
    /// Textures/meshes: pipelined chunks of 16, while chunk N writes, chunk N+1 loads
    /// (GEDAY_PREFETCH / GEDAY_PREFETCH_SLOTS), with loads spread over a semaphore
    /// (GEDAY_LOADSLOTS). Progress reports "reading" counts during the load phase.
    /// </summary>
    public static async Task RunTexturesAndMeshesAsync(
        DefaultFileProvider provider, List<GameFile> tmFiles, List<string> categories,
        int parallelism, bool gpExplicit, int gp, string outDir, ExportOptions options,
        ExportOptions animOptions, bool animPreview, string? animMesh, bool animHighQuality,
        string? gcMaterial, string? gcSkin, Progress<ExportProgress> progress, List<string> skipped, List<ExportResult> results,
        CancellationTokenSource cts)
    {
        bool wantAnims = categories.Contains("animations");
        // The OOM fix: load + classify + write in bounded chunks (mirrors
        // images-only mode). Peak RSS stays at ~chunk object graphs instead
        // of every queued UObject alive until one big write phase.
        // Meshes/textures deserialize fully when loaded, so the load queue IS
        // the memory footprint: keep chunks small (16 ≈ at worst a few hundred MB).
        const int tmChunk = 16;
        int doneBase = 0, totalBase = tmFiles.Count, chunkNo = 0;
        // Honest "reading" progress: the export counter can't move while we
        // load + class-check a chunk, so report loaded-vs-scanned instead of
        // showing "extracting 0 of thousands" during the long read phase.
        int loadedBase = 0, runTotal = tmFiles.Count;
        void ReadingTick()
        {
            var n = Interlocked.Increment(ref loadedBase);
            if (n % 8 == 0 || n == runTotal)
                Log.Information("Reading chunks: {Done}/{Total} ({Pct:F1}%), {Written} written",
                    n, runTotal, 100.0 * n / Math.Max(1, runTotal), doneBase);
        }
        // See RunImagesAsync: the per-chunk progress handler snapshots doneBase at
        // chunk start (created inside the loop below) instead of re-reading the
        // shared counter when the callback lands, that race is what pushed the
        // GUI bar past 100% ("8810 of 6678") during full-texture mesh runs.
        ((IProgress<ExportProgress>)progress).Report(new ExportProgress(0, totalBase, null));

        // The load phase used to be strictly serial: one package decompressing
        // while every other core idled. CUE4Parse loads packages concurrently on
        // the export side already, so the provider is proven thread-safe, just
        // issue loads through a semaphore. Concurrency stays <= chunk size, so
        // peak live object graphs (and thus RSS) is what the old serial loop had.
        // GEDAY_LOADSLOTS exists to A/B serial vs parallel loads; the DEFAULT caps
        // the reader at 8 (memory), but a user-set thread count raises that cap to
        // the value itself, so "16 threads" actually means 16, otherwise the
        // reader side silently pins back down to 8 and 4 vs 16 measure identical.
        var loadSlots = gpExplicit ? Math.Min(gp, 16) : Math.Min(Math.Max(parallelism, 1), 8);
        if (int.TryParse(Environment.GetEnvironmentVariable("GEDAY_LOADSLOTS"), out var gls) && gls > 0)
            loadSlots = gls;
        using var loadSem = new SemaphoreSlim(loadSlots);
        var skippedLock = new object();

        // Pipelined chunk reading: while chunk N is WRITING, chunk N+1 already
        // LOADS. Without this the run alternates load-phase / write-phase and
        // the machine alternates idle/busy every 16 files. Memory stays bounded
        // the same way: prefetch goes through a tiny gate (GEDAY_PREFETCH_SLOTS,
        // default 2), so at most that many extra object graphs exist while the
        // export side drains, the graphs we prefetch are released as the next
        // export consumes them, never more than ~2 chunks of graphs at once.
        var prefetchOn = Environment.GetEnvironmentVariable("GEDAY_PREFETCH") != "0";
        var prefetchSlots = 2;
        if (int.TryParse(Environment.GetEnvironmentVariable("GEDAY_PREFETCH_SLOTS"), out var gps) && gps > 0)
            prefetchSlots = gps;
        using var prefSem = new SemaphoreSlim(prefetchSlots);

        async Task<(List<UObject> TexMesh, List<UObject> Anims, List<UObject> GeoColls)> LoadChunkAsync(int start, SemaphoreSlim sem)
        {
            var batch = tmFiles.GetRange(start, Math.Min(tmChunk, tmFiles.Count - start));
            var matched = new List<UObject>();
            var anims = new List<UObject>();
            var geoColls = new List<UObject>();
            var matchedLock = new object();
            try
            {
                await Task.WhenAll(batch.Select(async f =>
                {
                UObject? obj;
                string? fail = null;
                try
                {
                    await sem.WaitAsync(cts.Token);
                    try
                    {
                        obj = await AssetLoading.LoadWithTimeout(
                            async () => await AssetLoading.LoadPrimaryExport(provider, f),
                            TimeSpan.FromSeconds(25));
                    }
                    finally { sem.Release(); }
                    if (obj is null) fail = "load timeout or unreadable";
                }
                catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
                {
                    throw; // Stop was pressed, surface it, do not treat it as a bad file
                }
                catch (Exception ex)
                {
                    obj = null;
                    fail = ex.Message;
                    // usmap gaps on non-exportable classes (widgets, data assets):
                    // keep them in skipped.log, off the console/GUI feed.
                    if (fail.Contains("correctly"))
                        Log.Debug("Class-check skipped {Path}: {Message}", f.Path, fail);
                    else
                        Log.Warning("Skipped {Path}: {Message}", f.Path, fail);
                }

                if (obj is null)
                {
                    lock (skippedLock) skipped.Add($"{f.Path}: {fail}");
                    Interlocked.Decrement(ref totalBase);
                }
                else
                {
                    // Queue by RESOLVED TYPE (see prior note on MaterialTrack false-positives).
                    bool isPlainObject = obj.GetType() == typeof(UObject);
                    var cn = obj.ExportType ?? "";
                    bool textureLike = obj is UTexture || obj is UMaterialInterface ||
                        (!isPlainObject && (cn.Contains("Texture") || cn.Contains("Material")));
                    bool meshLike = obj is UStaticMesh || obj is USkeletalMesh ||
                        (!isPlainObject && (cn.Contains("StaticMesh") || cn.Contains("SkeletalMesh")));
                    bool animLike = wantAnims && obj is UAnimSequence;
                    // GeometryCollection (Chaos destruction) has no standard mesh; some weapons
                    // ship only as this. Handled by our own glb writer, not the normal exporter.
                    bool geoCollLike = obj is UGeometryCollection ||
                        (!isPlainObject && cn.Contains("GeometryCollection"));

                    if ((categories.Contains("textures") && textureLike) ||
                        (categories.Contains("meshes") && meshLike))
                        lock (matchedLock) matched.Add(obj);
                    else if (categories.Contains("meshes") && geoCollLike)
                        lock (matchedLock) geoColls.Add(obj);
                    else if (animLike)
                        lock (matchedLock) anims.Add(obj);
                    else Interlocked.Decrement(ref totalBase);
                }

                ReadingTick();
                }));
            }
            catch (OperationCanceledException) { /* Stop, return whatever loaded */ }
            return (matched, anims, geoColls);
        }

        Task<(List<UObject> TexMesh, List<UObject> Anims, List<UObject> GeoColls)>? inflight = null;
        for (int ci = 0; ci < tmFiles.Count; ci += tmChunk)
        {
            if (cts.Token.IsCancellationRequested) break;
            var loaded = inflight is not null ? await inflight : await LoadChunkAsync(ci, loadSem);
            inflight = prefetchOn && ci + tmChunk < tmFiles.Count
                ? LoadChunkAsync(ci + tmChunk, prefSem)
                : null;
            var chunkSession = new ExportSession { MaxDegreeOfParallelism = parallelism };
            foreach (var o in loaded.TexMesh) chunkSession.Add(o);

            int baseAtStart = doneBase;
            var chunkProgress = new Progress<ExportProgress>(p =>
                ((IProgress<ExportProgress>)progress).Report(new ExportProgress(
                    baseAtStart + p.Completed, totalBase, p.LastResult)));
            var chunkResults = await chunkSession.RunAsync(outDir, options, chunkProgress, cts.Token);
            results.AddRange(chunkResults);
            doneBase += chunkResults.Count;

            // Animations: either an animated-skeleton .glb for the viewer (--anim-preview),
            // or the extraction format (.ueanim / .psa) in a second session.
            if (loaded.Anims.Count > 0)
            {
                if (animPreview)
                {
                    foreach (var a in loaded.Anims)
                    {
                        if (a is not UAnimSequence anim) continue;
                        try
                        {
                            var glb = string.IsNullOrWhiteSpace(animMesh)
                                ? AnimPreviewGltf.TryWrite(anim, outDir)
                                : AnimPreviewGltf.TryWriteOnMesh(provider, anim, animMesh!, outDir, animHighQuality);
                            results.Add(glb is not null
                                ? new ExportResult(true, anim.GetPathName(), new[] { glb })
                                : new ExportResult(false, anim.GetPathName()));
                        }
                        catch (Exception ex)
                        {
                            results.Add(new ExportResult(false, anim.GetPathName(), null, ex));
                            Log.Warning(ex, "anim preview failed for {Name}", anim.Name);
                        }
                        doneBase++;
                    }
                }
                else
                {
                    var animSession = new ExportSession { MaxDegreeOfParallelism = parallelism };
                    foreach (var a in loaded.Anims) animSession.Add(a);
                    var animResults = await animSession.RunAsync(outDir, animOptions, null, cts.Token);
                    results.AddRange(animResults);
                    doneBase += animResults.Count;
                    animSession.Clear();
                }
            }

            // GeometryCollections: assemble their Chaos geometry into a .glb ourselves.
            foreach (var g in loaded.GeoColls)
            {
                if (g is not UGeometryCollection gc) { doneBase++; continue; }
                try
                {
                    var glb = GeometryCollectionGltf.TryWrite(provider, gc, outDir, gcMaterial, gcSkin,
                        options.MeshTextureMaxSize);
                    results.Add(glb is not null
                        ? new ExportResult(true, gc.GetPathName(), new[] { glb })
                        : new ExportResult(false, gc.GetPathName()));
                    if (glb is not null)
                    {
                        var len = new FileInfo(glb).Length;
                        Log.Information("Wrote {File} ({MB:F2} MB)", glb, len / (1024.0 * 1024));
                    }
                }
                catch (Exception ex)
                {
                    results.Add(new ExportResult(false, gc.GetPathName(), null, ex));
                    Log.Warning(ex, "geometry collection export failed for {Name}", gc.Name);
                }
                doneBase++;
            }
            // Drop the object graphs this chunk loaded before reading the next.
            // Mesh payloads land on the LOH, compact once before collecting so
            // fragmentation doesn't inflate RSS past what is actually live.
            chunkSession.Clear();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive);
            GC.WaitForPendingFinalizers();
            if (++chunkNo % 8 == 0)
                Log.Information("Chunk {Chunk}: RSS {MB:N0} MB", chunkNo,
                    Environment.WorkingSet / (1024.0 * 1024));

            // If we broke on Stop, let the prefetch task settle before its
            // gate is disposed underneath it.
            if (cts.Token.IsCancellationRequested && inflight is not null)
            {
                try { await inflight; } catch { }
                inflight = null;
            }
        }
        if (inflight is not null)
        {
            try { await inflight; } catch { }
            inflight = null;
        }
    }
}
