using System.Text.RegularExpressions;
using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GedayExporter.Audio;

/// <summary>
/// Character dialogue organizer. E-Day ships its voice in a flat numeric media pool, but the
/// routing is fully recoverable: per-character blackboard palettes (BBDA_PLT_ES_&lt;Char&gt;) map
/// buckets (Story / CombatChatter / AmbientSquad / PlayCinematicEvent) to Wwise "by role"
/// events; those resolve per role (Default/Player/Squad/Enemy/Civilian) to plain
/// AkAudioEvents, and each event lists its media in AkAudioEventData.MediaList. Walking that
/// chain gives every media ID a (character, bucket, role) address, which this pass lays out as
/// "AudioByCharacter/&lt;Character&gt;/&lt;Bucket&gt;/&lt;Role&gt;/…" (hard links of the decoded
/// audio, so the files are identical to AudioByMedia) plus audio_characters.csv.
/// </summary>
internal static partial class DialogCharacters
{
    // Parsing/path helpers (pure) + Assignment record: DialogCharacters.Catalog.cs

    // ---- provider-touching resolution ------------------------------------------------

    /// <summary>Walks palettes → interface objects → (by-role) events → media lists.
    /// Hundreds of tiny package loads; unresolved references are counted, never fatal.</summary>
    public static async Task<(List<Assignment> Assignments, int UnresolvedRefs)> MapAsync(
        DefaultFileProvider provider, CancellationToken ct)
    {
        var assignments = new List<Assignment>();
        int unresolved = 0;

        var palettes = provider.Files.Values
            .Where(f => f.Path.Contains("/Dialogue/Palettes/BBDA_PLT_", StringComparison.OrdinalIgnoreCase)
                        && f.Path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .ToList();

        if (palettes.Count == 0) return (assignments, 0);
        Log.Information("Dialogue map: {Count} character palettes", palettes.Count);

        int done = 0;
        foreach (var file in palettes)
        {
            ct.ThrowIfCancellationRequested();
            done++;
            if (!TryParseCharacter(file.Path, out var character)) continue;

            var exports = LoadExports(provider, file);
            if (exports is null) { unresolved++; continue; }
            // Export 0 is the blackboard asset: Entries[] of (KeyName → interface object).
            var entries = JObject.Parse(Serialize(exports[0]))["Properties"]?["Entries"] as JArray;
            if (entries is null) continue;

            foreach (var entry in entries)
            {
                var key = (string?)entry["Key"]?["KeyName"] ?? "";
                var bucket = key.StartsWith("Audio.Dialogue.", StringComparison.OrdinalIgnoreCase)
                    ? key["Audio.Dialogue.".Length..] : key;
                if (bucket.Length == 0) bucket = "Other";
                var dataPath = (string?)entry["Data"]?["ObjectPath"];
                if (string.IsNullOrEmpty(dataPath)) continue;

                // Interface sub-object, same package (path.###).
                var iface = LoadAt(provider, dataPath);
                if (iface is null) { unresolved++; Log.Debug("DIAG iface-null {Path}", dataPath); continue; }
                var events = EventsFor(provider, iface.Value.FirstJson);
                Log.Debug("DIAG {Char}/{Bucket} iface-ok events={N}", character, bucket, events.Count);
                foreach (var (role, eventPath) in events)
                {
                    var eventExports = LoadAt(provider, eventPath);
                    if (eventExports is null) { unresolved++; continue; }
                    var ids = ExtractMediaIds(string.Join('\n', eventExports.Value.Exports.Select(Serialize)))
                        .Distinct().ToList();
                    foreach (var id in ids)
                        assignments.Add(new Assignment(character, bucket, role, eventPath, id));
                }
            }

            if (done % 10 == 0 || done == palettes.Count)
                Log.Information("Dialogue map: {Done}/{Total} palettes, {Assigned} assignments",
                    done, palettes.Count, assignments.Count);
        }

        return (assignments, unresolved);
    }

    /// <summary>One interface object's JSON → (role, event path) pairs. A by-role object lists
    /// one event per role; a plain object points at one event under role "All". Pure given
    /// the serialized input (loading is done by the caller and folded in via the closure).</summary>
    internal static List<(string Role, string EventPath)> EventsFor(DefaultFileProvider provider, string ifaceJson)
    {
        var result = new List<(string Role, string EventPath)>();
        JObject obj;
        try { obj = JObject.Parse(ifaceJson); }
        catch (JsonReaderException) { return result; }

        foreach (var (name, path) in EnumerateObjectReferences(obj))
        {
            if (IsByRoleType(name))
            {
                // ByRole asset: every role→event reference inside it.
                var roleJson = LoadAt(provider, path);
                if (roleJson is null) continue;
                foreach (var (rn, rp) in EnumerateObjectReferences(JObject.Parse(roleJson.Value.FirstJson)))
                {
                    if (rp == path) continue;               // self-referential header
                    if (rp.Contains("/ByRoleEvents/", StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add((rn, rp));
                }
            }
            else if (path.Contains("/Events/", StringComparison.OrdinalIgnoreCase)
                     || path.Contains("AkAudioEvent", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(("All", path));
            }
        }
        return result;
    }

    private static bool IsByRoleType(string typeName) =>
        typeName.Contains("ByRole", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every object reference pair lives in Catalog's walker; kept as a thin alias
    /// so the resolution code reads in one place.</summary>

    /// <summary>Standalone --dialog-map mode: resolve only, write the whole chain as CSV.</summary>
    public static async Task MapCsvAsync(DefaultFileProvider provider, string outDir, CancellationToken ct)
    {
        Directory.CreateDirectory(outDir);
        var (assignments, unresolved) = await MapAsync(provider, ct).ConfigureAwait(false);
        if (assignments.Count == 0)
        {
            Log.Information("Dialogue map: nothing resolved — not an E-Day-style dialogue setup?");
            return;
        }

        var path = Path.Combine(outDir, MapCsvName);
        await using var w = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
        await w.WriteLineAsync("character,bucket,role,event,media_id");
        foreach (var a in assignments.OrderBy(a => a.Character, StringComparer.OrdinalIgnoreCase)
                                     .ThenBy(a => a.Bucket, StringComparer.OrdinalIgnoreCase)
                                     .ThenBy(a => a.Role, StringComparer.OrdinalIgnoreCase)
                                     .ThenBy(a => a.MediaId))
            await w.WriteLineAsync(string.Join(",",
                Csv.Escape(a.Character), Csv.Escape(a.Bucket), Csv.Escape(a.Role),
                Csv.Escape(a.EventPath), a.MediaId.ToString()));

        Log.Information("Dialogue map: {Assignments} media assignments, {Unresolved} unresolved refs -> {Path}",
            assignments.Count, unresolved, path);
    }

    /// <summary>Integration for audio runs: folder tree of hard links into the already-written
    /// audio. mediaIndex maps media IDs to the display name used by the AudioByMedia pass.</summary>
    public static async Task WriteAsync(DefaultFileProvider provider, IReadOnlyDictionary<string, string> decoded,
        IReadOnlyDictionary<uint, string> mediaIndex, string outDir, CancellationToken ct)
    {
        var srcOfId = new Dictionary<uint, string>();
        foreach (var (gamePath, written) in decoded)
            if (AudioNaming.TryParseMediaId(gamePath, out var id))
                srcOfId[id] = written;

        var (assignments, _) = await MapAsync(provider, ct).ConfigureAwait(false);
        if (assignments.Count == 0) return;

        var root = Path.GetFullPath(Path.Combine(outDir, FolderName));
        Directory.CreateDirectory(root);
        int linked = 0, copied = 0, missing = 0;
        var characters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var csv = new List<(string Char, string Bucket, string Role, uint Id, string Target, string Src)>();

        foreach (var g in assignments.GroupBy(a => (a.Character, a.Bucket, a.Role, a.MediaId)))
        {
            var a = g.First();
            ct.ThrowIfCancellationRequested();
            if (!srcOfId.TryGetValue(a.MediaId, out var src) || !File.Exists(src))
            {
                missing++;
                continue;
            }

            var name = mediaIndex.TryGetValue(a.MediaId, out var n) ? n : a.MediaId.ToString();
            var full = BuildTarget(root, a, name, Path.GetExtension(src));
            if (!PathSafety.IsUnder(full, root)) { missing++; continue; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (!File.Exists(full) || new FileInfo(full).Length != new FileInfo(src).Length)
                {
                    if (File.Exists(full)) File.Delete(full);
                    if (AudioEventNames.TryHardLink(src, full)) linked++;
                    else { File.Copy(src, full); copied++; }
                }
                characters.Add(a.Character);
                csv.Add((a.Character, a.Bucket, a.Role, a.MediaId,
                    Path.GetRelativePath(root, full), Path.GetRelativePath(outDir, src)));
            }
            catch (IOException ex)
            {
                missing++;
                Log.Debug("Dialogue link {Target}: {Msg}", full, ex.Message);
            }
        }

        var csvPath = Path.Combine(root, "audio_characters.csv");
        await using (var w = new StreamWriter(csvPath, false, new System.Text.UTF8Encoding(true)))
        {
            await w.WriteLineAsync("character,bucket,role,media_id,file,source_file");
            foreach (var (c, b, r, id, t, s) in csv.OrderBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)
                                                   .ThenBy(x => x.Item3, StringComparer.OrdinalIgnoreCase))
                await w.WriteLineAsync(string.Join(",",
                    Csv.Escape(c), Csv.Escape(b), Csv.Escape(r), id.ToString(), Csv.Escape(t), Csv.Escape(s)));
        }

        // Part B: the spoken dialogue lines themselves. E-Day stores VO as one audio file per
        // line under WwiseAudio/ExternalSources/English_US_/ named <CHARACTER>_<scene>_<level>
        // _<line-text>_<n> — already decoded by the audio pass, so organize by the name:
        // character = first token (cased via the palette roster), scene = second token.
        var lineRoot = Path.Combine(root, "_VO_Lines");
        var voCsv = new List<(string Char, string Scene, string Line, string Target, string Src)>();
        int voLinked = 0, voCopied = 0, voUnmapped = 0;
        var upper = assignments.Select(a => a.Character)
                               .Distinct(StringComparer.OrdinalIgnoreCase)
                               .ToDictionary(c => c.ToUpperInvariant(), StringComparer.Ordinal);
        foreach (var (gamePath, written) in decoded
                     .Where(kv => kv.Key.Contains("/ExternalSources/English_US_", StringComparison.OrdinalIgnoreCase)
                                  && !string.IsNullOrEmpty(kv.Value)
                                  && File.Exists(kv.Value))
                     .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            var name = Path.GetFileNameWithoutExtension(written);
            var tokens = name.Split('_', 3);
            if (!upper.TryGetValue(tokens[0], out var character)) { voUnmapped++; continue; }

            var scene = tokens.Length > 1 && Regex.IsMatch(tokens[1], @"^[A-Z][A-Z0-9]{1,}$")
                ? tokens[1] : "Misc";
            var full = Path.GetFullPath(Path.Combine(lineRoot, AudioNaming.Sanitize(character),
                AudioNaming.Sanitize(scene),
                AudioNaming.Sanitize(Path.GetFileName(written))));
            if (!PathSafety.IsUnder(full, root)) { voUnmapped++; continue; }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (!File.Exists(full) || new FileInfo(full).Length != new FileInfo(written).Length)
                {
                    if (File.Exists(full)) File.Delete(full);
                    if (AudioEventNames.TryHardLink(written, full)) voLinked++;
                    else { File.Copy(written, full); voCopied++; }
                }
                voCsv.Add((character, scene, name, Path.GetRelativePath(root, full),
                    Path.GetRelativePath(outDir, written)));
            }
            catch (IOException ex)
            {
                voUnmapped++;
                Log.Debug("VO line link {Target}: {Msg}", full, ex.Message);
            }
        }

        var voCsvPath = Path.Combine(root, "audio_vo_lines.csv");
        await using (var w = new StreamWriter(voCsvPath, false, new System.Text.UTF8Encoding(true)))
        {
            await w.WriteLineAsync("character,scene,line,file,source_file");
            foreach (var (c, s, l, t, src) in voCsv.OrderBy(x => x.Item1, StringComparer.OrdinalIgnoreCase)
                                                   .ThenBy(x => x.Item2, StringComparer.OrdinalIgnoreCase)
                                                   .ThenBy(x => x.Item3, StringComparer.OrdinalIgnoreCase))
                await w.WriteLineAsync(string.Join(",", Csv.Escape(c), Csv.Escape(s),
                    Csv.Escape(l), Csv.Escape(t), Csv.Escape(src)));
        }

        Log.Information("Dialogue organizer: {Files} event files for {Characters} characters ({Linked} linked, {Copied} copied, {Missing} unresolved) + {VoLines} VO lines under _VO_Lines ({VoLinked} linked, {VoCopied} copied, {VoUnmapped} skipped)",
            csv.Count, characters.Count, linked, copied, missing, voCsv.Count, voLinked, voCopied, voUnmapped);
    }

    // ---- CUE4Parse helpers (null-tolerant) ----------------------------------------------

    private static List<UObject>? LoadExports(DefaultFileProvider provider, GameFile file)
    {
        try { return provider.LoadPackage(file)?.GetExports().ToList(); }
        catch (Exception ex)
        {
            Log.Debug("Dialogue load failed {Path}: {Msg}", file.Path, ex.Message);
            return null;
        }
    }

    /// <summary>Resolves "PackagePath.N" to that package's exports (loading if needed).
    /// "/Game/…" virtual paths are mapped onto the mounted project's Content/ root because
    /// this CUE4Parse build's TryGetGameFile lookup is real-path-keyed. Returns
    /// (first-export-JSON, exports) so callers can walk the reference's tree.</summary>
    private static (string FirstJson, List<UObject> Exports)? LoadAt(DefaultFileProvider provider, string objectPath)
    {
        var dot = objectPath.LastIndexOf('.');
        string pkgPart = objectPath;
        int index = 0;
        if (dot > 0 && int.TryParse(objectPath[(dot + 1)..], out var idx))
        {
            pkgPart = objectPath[..dot];
            index = idx;
        }

        try
        {
            if (!provider.TryLoadPackage(pkgPart, out var pkg) && pkgPart.StartsWith("/Game/"))
                provider.TryLoadPackage(ContentRoot(provider) + "/" + pkgPart["/Game/".Length..], out pkg);
            if (pkg is null) return null;
            var exports = pkg.GetExports().ToList();
            if (exports.Count == 0 || index < 0 || index >= exports.Count) return null;
            return (Serialize(exports[index]), exports);
        }
        catch (Exception ex)
        {
            Log.Debug("Dialogue load failed {Path}: {Msg}", objectPath, ex.Message);
            return null;
        }
    }

    /// <summary>The mounted project's content root ("&lt;Project&gt;/Content"), derived once
    /// from any .uasset in the file index.</summary>
    private static string? _contentRoot;
    private static string ContentRoot(DefaultFileProvider provider)
    {
        if (_contentRoot is not null) return _contentRoot;
        var any = provider.Files.Values.FirstOrDefault(f =>
            f.Path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase));
        var idx = any?.Path.IndexOf("/Content/", StringComparison.OrdinalIgnoreCase) ?? -1;
        _contentRoot = idx < 0 ? "Game" : any!.Path[..idx] + "/Content";
        return _contentRoot;
    }

    private static string Serialize(UObject obj)
    {
        try
        {
            return JsonConvert.SerializeObject(obj, new JsonSerializerSettings
            {
                ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
                MaxDepth = 32,
            });
        }
        catch { return "{}"; }
    }
}
