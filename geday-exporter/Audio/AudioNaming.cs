namespace GedayExporter.Audio;

/// <summary>
/// Pure naming rules for laying decoded Wwise media out under their event names.
/// Media files are numbered by Wwise ID ("123456789.wav"); events carry the names people
/// actually search for ("Play_Gnasher_Fire_PLYR"). One media file can belong to several
/// events and one event can play several media files.
/// </summary>
internal static class AudioNaming
{
    public const string EventsMarker = "/WwiseAudio/Events/";

    /// <summary>One Wwise event and the media IDs it can play.</summary>
    public sealed record EventMedia(string EventPath, IReadOnlyCollection<uint> MediaIds);

    /// <summary>One planned output: <paramref name="Source"/> is the decoded media file,
    /// <paramref name="RelativeTarget"/> is null when the event's media wasn't exported.</summary>
    public sealed record Entry(string EventPath, uint MediaId, string? Source, string? RelativeTarget);

    /// <summary>Wwise media files are named by their numeric ID.</summary>
    public static bool TryParseMediaId(string path, out uint id) =>
        uint.TryParse(Path.GetFileNameWithoutExtension(path.Replace('\\', '/')), out id);

    /// <summary>
    /// "Game/Content/WwiseAudio/Events/Weapons/Play_X.uasset" → "Weapons/Play_X".
    /// Falls back to the bare event name for events stored somewhere else.
    /// </summary>
    public static string EventRelativeName(string eventPath)
    {
        var p = eventPath.Replace('\\', '/');
        var dot = p.LastIndexOf('.');
        if (dot > p.LastIndexOf('/'))
            p = p[..dot];
        var at = p.IndexOf(EventsMarker, StringComparison.OrdinalIgnoreCase);
        return at >= 0 ? p[(at + EventsMarker.Length)..] : p[(p.LastIndexOf('/') + 1)..];
    }

    public static List<Entry> Plan(IEnumerable<EventMedia> events, IReadOnlyDictionary<uint, string> mediaFiles)
    {
        var entries = new List<Entry>();
        foreach (var ev in events.OrderBy(e => e.EventPath, StringComparer.OrdinalIgnoreCase))
        {
            var ids = ev.MediaIds.Distinct().OrderBy(x => x).ToList();
            var exported = ids.Where(mediaFiles.ContainsKey).ToList();
            var rel = EventRelativeName(ev.EventPath);

            for (var i = 0; i < exported.Count; i++)
            {
                var src = mediaFiles[exported[i]];
                var suffix = exported.Count == 1 ? "" : $"_{i + 1:D2}";
                entries.Add(new Entry(ev.EventPath, exported[i], src, rel + suffix + Path.GetExtension(src)));
            }
            foreach (var id in ids.Where(x => !mediaFiles.ContainsKey(x)))
                entries.Add(new Entry(ev.EventPath, id, null, null));
        }
        return entries;
    }
    /// <summary>File-system-safe form of a name (invalid chars to underscore, length-capped).</summary>
    public static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
            if (Array.IndexOf(invalid, chars[i]) >= 0)
                chars[i] = '_';
        var s = new string(chars).Trim();
        return s.Length == 0 ? "_" : s.Length > 200 ? s[..200] : s;
    }
}