using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports.Wwise;

namespace GedayExporter.Audio;

/// <summary>
/// Second naming pass: E-Day's Wwise events ship without cooked data (no media references),
/// so event-based naming resolves nothing. Media files themselves, however, carry their real
/// names: every "WwiseAudio/Media/&lt;id&gt;.uasset" next to an exported media ID is a
/// UAkMediaAsset with a human-readable "MediaName". This pass reads those assets and lays
/// audio out as "AudioByMedia/&lt;MediaName&gt;.wav" (hard links where possible), plus
/// audio_media.csv as the index. Numeric-ID names stay as the fallback.
/// </summary>
internal static class AudioMediaNames
{
    public const string FolderName = "AudioByMedia";

    public static async Task<Dictionary<uint, string>> WriteAsync(
        DefaultFileProvider provider, IReadOnlyDictionary<string, string> decoded, string outDir, CancellationToken ct)
    {
        var mediaFiles = new Dictionary<uint, string>();
        foreach (var (gamePath, written) in decoded)
            if (AudioNaming.TryParseMediaId(gamePath, out var id))
                mediaFiles[id] = written;
        var displayName = new Dictionary<uint, string>();
        if (mediaFiles.Count == 0)
            return displayName;

        var assets = NameAssets(provider, mediaFiles.Keys);
        if (assets.Count == 0)
        {
            Log.Information("Audio names: no named media assets found; files keep their numeric IDs.");
            return displayName;
        }

        Log.Information("Audio names: reading {Count} Wwise media assets for their names", assets.Count);
        var names = await ReadNamesAsync(provider, assets, ct).ConfigureAwait(false);

        var root = Path.GetFullPath(Path.Combine(outDir, FolderName));
        Directory.CreateDirectory(root);
        int linked = 0, copied = 0, failed = 0, named = 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var csv = new List<(uint Id, string Name, string Target, string Source)>();

        foreach (var (id, src) in mediaFiles.OrderBy(kv => kv.Value, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var baseName = names.TryGetValue(id, out var raw) && !string.IsNullOrWhiteSpace(raw)
                ? AudioNaming.Sanitize(raw)
                : id.ToString();
            displayName[id] = baseName;
            var ext = Path.GetExtension(src);
            var target = baseName + ext;
            for (var n = 2; !used.Add(target); n++)
                target = baseName + "_" + n + ext;

            var full = Path.GetFullPath(Path.Combine(root, target));
            if (!PathSafety.IsUnder(full, root))
            {
                failed++;
                continue;
            }
            try
            {
                if (File.Exists(full))
                {
                    if (new FileInfo(full).Length == new FileInfo(src).Length)
                    {
                        used.Add(target);
                        csv.Add((id, baseName, target, src));
                        continue; // resumed run
                    }
                    File.Delete(full);
                }
                if (AudioEventNames.TryHardLink(src, full)) linked++;
                else File.Copy(src, full);
                if (names.ContainsKey(id)) named++;
                csv.Add((id, baseName, target, src));
            }
            catch (IOException ex)
            {
                failed++;
                Log.Debug("Audio name {Target}: {Msg}", target, ex.Message);
            }
        }

        var csvPath = Path.Combine(root, "audio_media.csv");
        await using (var w = new StreamWriter(csvPath, false, new System.Text.UTF8Encoding(true)))
        {
            await w.WriteLineAsync("media_id,media_name,file,source_file");
            foreach (var (id, name, target, src) in csv)
                await w.WriteLineAsync(string.Join(",",
                    id.ToString(), Csv.Escape(name), Csv.Escape(target),
                    Csv.Escape(Path.GetRelativePath(outDir, src))));
        }

        Log.Information("Audio names: {Named} of {Total} files named under {Folder} ({Linked} linked, {Copied} copied, {Failed} failed); index: {Csv}",
            named, mediaFiles.Count, root, linked, copied, failed, csvPath);
        return displayName;
    }

    /// <summary>Maps every exported media ID to the ".uasset" that names it.</summary>
    public static Dictionary<uint, string> NameAssets(DefaultFileProvider provider, IEnumerable<uint> ids)
    {
        var wanted = ids.ToHashSet();
        var assets = new Dictionary<uint, string>();
        foreach (var file in provider.Files.Values)
        {
            if (!file.Path.Contains("/WwiseAudio/Media/", StringComparison.OrdinalIgnoreCase) ||
                !file.Path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
                continue;
            if (AudioNaming.TryParseMediaId(file.Path, out var id) && wanted.Contains(id))
                assets[id] = file.Path;
        }
        return assets;
    }

    /// <summary>ID → MediaName (missing keys when the asset has none). Bounded concurrency and
    /// a per-asset timeout so one broken package never stalls the pass.</summary>
    private static async Task<Dictionary<uint, string>> ReadNamesAsync(
        DefaultFileProvider provider, Dictionary<uint, string> assets, CancellationToken ct)
    {
        var results = new System.Collections.Concurrent.ConcurrentDictionary<uint, string>();
        using var sem = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount));
        var done = 0;
        var step = Math.Max(1, assets.Count / 10);
        await Task.WhenAll(assets.Select(async kv =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var obj = await AssetLoading.LoadWithTimeout(async () =>
                    (await AssetLoading.LoadPrimaryExport(provider, provider.Files[kv.Value]))!,
                    TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                if (obj is UAkMediaAsset m && !string.IsNullOrWhiteSpace(m.MediaName))
                    results[kv.Key] = m.MediaName;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Debug("Media name {Path}: {Msg}", kv.Value, ex.Message);
            }
            finally
            {
                sem.Release();
                var n = Interlocked.Increment(ref done);
                if (n % step == 0 || n == assets.Count)
                    Log.Information("Audio names: {Done}/{Total} media assets read", n, assets.Count);
            }
        })).ConfigureAwait(false);
        return results.ToDictionary(kv => kv.Key, kv => kv.Value);
    }

}
