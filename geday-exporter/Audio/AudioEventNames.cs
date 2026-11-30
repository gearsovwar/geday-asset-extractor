using System.Runtime.InteropServices;
using CUE4Parse.UE4.Assets.Exports.Wwise;

namespace GedayExporter.Audio;

/// <summary>
/// After the media pass: reads every Wwise event asset, works out which media files each
/// one plays, and lays the decoded audio out as "AudioByEvent/&lt;folder&gt;/&lt;Event&gt;.wav".
/// Files are hard-linked where the file system allows (no extra disk space) and copied
/// otherwise. Also writes AudioByEvent/audio_events.csv covering every event.
/// </summary>
internal static class AudioEventNames
{
    public const string FolderName = "AudioByEvent";

    public static async Task WriteAsync(
        DefaultFileProvider provider, IReadOnlyDictionary<string, string> decoded, string outDir, CancellationToken ct)
    {
        var mediaFiles = new Dictionary<uint, string>();
        foreach (var (gamePath, written) in decoded)
            if (AudioNaming.TryParseMediaId(gamePath, out var id))
                mediaFiles[id] = written;
        if (mediaFiles.Count == 0)
            return;

        var eventFiles = provider.Files.Values
            .Where(f => f.Path.Contains(AudioNaming.EventsMarker, StringComparison.OrdinalIgnoreCase) &&
                        f.Path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (eventFiles.Count == 0)
        {
            Log.Information("Audio names: no Wwise event assets found; files keep their numeric IDs.");
            return;
        }

        Log.Information("Audio names: reading {Count} Wwise events", eventFiles.Count);
        var events = await ReadEventsAsync(provider, eventFiles, ct);
        var plan = AudioNaming.Plan(events, mediaFiles);

        var root = Path.GetFullPath(Path.Combine(outDir, FolderName));
        Directory.CreateDirectory(root);
        int linked = 0, copied = 0, failed = 0;
        foreach (var entry in plan)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.Source is null || entry.RelativeTarget is null)
                continue;
            var target = Path.GetFullPath(Path.Combine(root, entry.RelativeTarget));
            if (!PathSafety.IsUnder(target, root))
            {
                failed++;
                continue;
            }
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (File.Exists(target))
                {
                    if (new FileInfo(target).Length == new FileInfo(entry.Source).Length)
                        continue; // resumed run
                    File.Delete(target);
                }
                if (TryHardLink(entry.Source, target))
                    linked++;
                else
                {
                    File.Copy(entry.Source, target);
                    copied++;
                }
            }
            catch (IOException ex)
            {
                failed++;
                Log.Debug("Audio name {Target}: {Msg}", entry.RelativeTarget, ex.Message);
            }
        }

        var csv = Path.Combine(root, "audio_events.csv");
        await using (var w = new StreamWriter(csv, false, new System.Text.UTF8Encoding(true)))
        {
            await w.WriteLineAsync("event,media_id,named_file,source_file");
            foreach (var e in plan)
            {
                await w.WriteLineAsync(string.Join(",",
                    Csv.Escape(AudioNaming.EventRelativeName(e.EventPath)),
                    e.MediaId.ToString(),
                    Csv.Escape(e.RelativeTarget ?? ""),
                    Csv.Escape(e.Source is null ? "" : Path.GetRelativePath(outDir, e.Source))));
            }
        }

        var named = plan.Count(e => e.Source != null);
        Log.Information("Audio names: {Named} files under {Folder} ({Linked} linked, {Copied} copied, {Failed} failed); index: {Csv}",
            named, root, linked, copied, failed, csv);
    }

    private static async Task<List<AudioNaming.EventMedia>> ReadEventsAsync(
        DefaultFileProvider provider, List<GameFile> files, CancellationToken ct)
    {
        var results = new System.Collections.Concurrent.ConcurrentBag<AudioNaming.EventMedia>();
        using var sem = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount));
        var done = 0;
        var step = Math.Max(1, files.Count / 10);
        await Task.WhenAll(files.Select(async f =>
        {
            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var obj = await AssetLoading.LoadWithTimeout(async () => (await AssetLoading.LoadPrimaryExport(provider, f))!,
                    TimeSpan.FromSeconds(30)).ConfigureAwait(false);
                if (obj is UAkAudioEvent ev && MediaIds(ev) is { Count: > 0 } ids)
                    results.Add(new AudioNaming.EventMedia(f.Path, ids));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Debug("Audio event {Path}: {Msg}", f.Path, ex.Message);
            }
            finally
            {
                sem.Release();
                var n = Interlocked.Increment(ref done);
                if (n % step == 0 || n == files.Count)
                    Log.Information("Audio names: {Done}/{Total} events read", n, files.Count);
            }
        })).ConfigureAwait(false);
        return results.ToList();
    }

    /// <summary>Every media ID an event can play, across languages and switch branches.</summary>
    private static HashSet<uint> MediaIds(UAkAudioEvent ev)
    {
        var ids = new HashSet<uint>();
        if (ev.EventCookedData is not { } cooked)
            return ids;
        foreach (var data in cooked.EventLanguageMap.Values)
        {
            if (data is not { } d)
                continue;
            foreach (var m in d.Media)
                ids.Add(m.MediaId);
            foreach (var leaf in d.SwitchContainerLeaves)
                foreach (var m in leaf.Media)
                    ids.Add(m.MediaId);
        }
        return ids;
    }

    // Hard links cost no disk space and need no special rights on NTFS or ext4.
    // Different volumes, FAT/exFAT, or network shares fail and fall back to a copy.
    internal static bool TryHardLink(string existing, string link)
    {
        try
        {
            return OperatingSystem.IsWindows()
                ? CreateHardLinkW(link, existing, IntPtr.Zero)
                : LinkUnix(existing, link) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("libc", SetLastError = true, EntryPoint = "link")]
    private static extern int LinkUnix(string oldpath, string newpath);
}
