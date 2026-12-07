namespace GedayExporter.Export;

/// <summary>
/// What a run will export, decided by a reference-only scan of the container records.
/// Raw/map/audio-metadata exports go straight into <see cref="Session"/>; textures and
/// meshes (and images-only runs) are collected as file references and loaded later in
/// bounded chunks, so the scan never holds package object graphs in memory.
/// </summary>
internal sealed record ExportQueue(
    ExportSession Session,
    int SessionQueued,
    int TotalQueued,
    long EstimatedBytes,
    int PayloadSkips,
    List<GameFile> AudioMedia,
    List<GameFile> ImageFiles,
    List<GameFile> TexMeshFiles,
    List<string> Skipped)
{
    /// <param name="onlyPackages">When set (--changed-since), only these package keys
    /// (path without extension) are considered.</param>
    public static async Task<ExportQueue> BuildAsync(DefaultFileProvider provider, ExporterOptions o, ExportSession session,
        IReadOnlySet<string>? onlyPackages = null)
    {
        var categories = o.Categories;
        var filters = o.Filters;
        var dryRun = o.DryRun;
        var allAudio = o.AllAudio;

        var skipped = new List<string>();
        int totalQueued = 0;
        long estimatedBytes = 0;
        // Wwise media (.ubulk under WwiseAudio/Media) is stored as Custom-Vorbis wem data.
        // We collect those separately and run them through vgmstream into playable .wav.
        var audioMedia = new List<GameFile>();
        // imagesOnly collects file references without loading them (they get loaded in
        // bounded chunks later); every other mode keeps the queue-up-front behavior.
        var imagesOnly = o.ImagesOnly;
        var imgFiles = new List<GameFile>();

        // Textures/meshes: the scan pass is reference-only (no loading); the real
        // class-check happens inside bounded export chunks, so peak memory stays
        // flat regardless of tree size, the old load-everything scan OOMed on
        // 160k+ package runs.
        var tmFiles = new List<GameFile>();
        int sessionQueued = 0;
        int payloadSkips = 0;

        foreach (var file in provider.Files.Values)
        {
            // uasset/umap are "packages"; ubulk/uexp/uptnl are payloads, and audio is
            // payload-only (.ubulk) in Wwise, so the gate must accept both.
            if (!file.IsUePackage && !file.IsUePackagePayload &&
                !AssetLoading.AudioExtensions.Contains(Path.GetExtension(file.Path)))
                continue;

            var ext = Path.GetExtension(file.Path).ToLowerInvariant();
            var name = Path.GetFileNameWithoutExtension(file.Path);
            var lowerPath = file.Path.ToLowerInvariant();

            if (filters.Count > 0 && !filters.Any(f => lowerPath.Contains(f)))
                continue;

            if (onlyPackages != null && !onlyPackages.Contains(SnapshotDiff.PathWithoutExtension(file.Path)))
                continue;

            try
            {
                void AddRaw(GameFile f)
                {
                    // Payload files (.uexp/.ubulk/.uptnl) are NOT packages, RawDataExporter's
                    // base constructor throws ArgumentException on them. Their bytes ship with
                    // their package's raw dump via SavePackage, so skip standalone entries.
                    if (f.IsUePackagePayload)
                    {
                        payloadSkips++;
                        return;
                    }
                    if (!dryRun)
                        session.Add(new RawDataExporter(f, provider));
                    sessionQueued++;
                    totalQueued++;
                    estimatedBytes += f.Size;
                }

                if (categories.Contains("raw"))
                {
                    AddRaw(file);
                    continue;
                }

                if (categories.Contains("maps") && ext == ".umap" &&
                    !name.EndsWith("_BuildData", StringComparison.OrdinalIgnoreCase))
                {
                    AddRaw(file);
                    continue;
                }

                if (categories.Contains("audio") && AssetLoading.IsAudio(file, allAudio))
                {
                    // Audio .ubulk payloads (Wwise Media, ExternalSources, streaming
                    // event data) ARE the sound: convert to .wem/.wav instead of the
                    // raw copy that looked like "audio exported as ubulk".
                    if (ext == ".ubulk")
                    {
                        audioMedia.Add(file);
                        totalQueued++;
                        continue;
                    }

                    // Event/config .uasset are Wwise METADATA, not sound.
                    if (ext == ".uasset" && !allAudio)
                        continue;

                    AddRaw(file);
                    continue;
                }

                // Images-only mode: genuine image assets (Texture2D/TextureCube),
                // pre-filtered by path/name so we never probe the ~517k packages that
                // the blanket textures/meshes scan must class-check. A per-load timeout
                // keeps one pathological package (e.g. a giant map cell) from stalling
                // the whole run, which is what killed previous full batches.
                if (categories.Contains("images") && ext == ".uasset")
                {
                    if (file.Path.StartsWith("Engine/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var fname = Path.GetFileNameWithoutExtension(file.Path);
                    var isImageCandidate =
                        lowerPath.Contains("/textures/", StringComparison.OrdinalIgnoreCase) ||
                        lowerPath.Contains("/texture/", StringComparison.OrdinalIgnoreCase) ||
                        fname.StartsWith("T_", StringComparison.OrdinalIgnoreCase) ||
                        fname.StartsWith("Texture", StringComparison.OrdinalIgnoreCase);
                    if (!isImageCandidate)
                    {
                        // When textures/meshes are also selected, a non-image package
                        // belongs to their scan, do NOT swallow it here (this was
                        // silently zeroing every filtered run in multi-category mode).
                        if (!(categories.Contains("textures") || categories.Contains("meshes")))
                            continue;
                        if (lowerPath.Contains("/textures/", StringComparison.OrdinalIgnoreCase) ||
                            lowerPath.Contains("/texture/", StringComparison.OrdinalIgnoreCase))
                            continue; // image-ish: handled below in the multi-load path, not tm scan
                    }
                    else
                    {
                        // In images-only mode the actual load happens in bounded chunks after
                        // the scan; loading all 30k+ packages up front keeps every object
                        // graph alive for the whole run and is what triggers OOM.
                        if (imagesOnly)
                        {
                            imgFiles.Add(file);
                            continue;
                        }

                    var imgObj = await AssetLoading.LoadWithTimeout(
                        async () => (await AssetLoading.LoadPrimaryExport(provider, file))!,
                        TimeSpan.FromSeconds(25));
                    if (imgObj == null)
                    {
                        skipped.Add($"{file.Path}: load timeout or unreadable");
                        continue;
                    }

                    var imgClass = imgObj.ExportType;
                    if (imgClass.Contains("Texture") && imgObj.GetType() != typeof(UObject))
                    {
                        session.Add(imgObj);
                        totalQueued++;
                    }
                    continue;
                    }
                }

                if ((categories.Contains("textures") || categories.Contains("meshes") ||
                     categories.Contains("animations")) && ext == ".uasset")
                {
                    if (file.Path.StartsWith("Engine/", StringComparison.OrdinalIgnoreCase))
                        continue;

                    // Collect candidates only, NO loading here. Loading every package
                    // and keeping the queued UObjects alive until the write phase is
                    // exactly what OOM-killed large runs (167k+). The chunked pass
                    // below loads, classifies and writes in bounded batches.
                    tmFiles.Add(file);
                    totalQueued++;
                    continue;
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Failed to queue {Path}", file.Path);
            }
        }

        return new ExportQueue(session, sessionQueued, totalQueued, estimatedBytes, payloadSkips,
            audioMedia, imgFiles, tmFiles, skipped);
    }
}
