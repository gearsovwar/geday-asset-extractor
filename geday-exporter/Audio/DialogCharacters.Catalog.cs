using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace GedayExporter.Audio;

/// <summary>
/// Pure half of the dialogue organizer (no CUE4Parse/Serilog references): parsing and path
/// building, unit-testable on their own. The provider-touching resolution lives in
/// DialogCharacters.cs.
/// </summary>
internal static partial class DialogCharacters
{
    public const string FolderName = "AudioByCharacter";
    public const string MapCsvName = "dialogue_map.csv";

    /// <summary>One media file's address in the dialogue tree. Pure data — unit-testable.</summary>
    public sealed record Assignment(string Character, string Bucket, string Role, string EventPath, uint MediaId);

    private static readonly Regex MediaRefRx = new(
        @"/Media/(?:[0-9a-fA-F]{2})/(?:[0-9a-fA-F]{2})/(\d{2,})(?:\.\d+)?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>BBDA_PLT_ES_Baird → Baird (also handles BBDA_PLT_<group>_<tail>). Pure.</summary>
    public static bool TryParseCharacter(string palettePath, out string character)
    {
        character = "";
        var name = Path.GetFileNameWithoutExtension(palettePath);
        if (!name.StartsWith("BBDA_PLT_", StringComparison.OrdinalIgnoreCase)) return false;
        var tail = name.IndexOf("ES_", 9, StringComparison.OrdinalIgnoreCase);
        if (tail < 0) return false;
        character = name[(tail + 3)..];
        return character.Length > 0;
    }

    /// <summary>Every {"ObjectName":"Type'name'","ObjectPath":"..."} pair in a property tree,
    /// yielded as (type-name, object-path). Pure.</summary>
    public static IEnumerable<(string Name, string Path)> EnumerateObjectReferences(JToken token)
    {
        if (token is JObject o)
        {
            var op = (string?)o["ObjectPath"];
            if (op != null)
            {
                var on = (string?)o["ObjectName"] ?? "";
                var q = on.IndexOf('\'');
                yield return (q >= 0 ? on[..q] : on, op);
            }
            foreach (var child in o.Properties())
                foreach (var r in EnumerateObjectReferences(child.Value))
                    yield return r;
        }
        else if (token is JArray a)
        {
            foreach (var item in a)
                foreach (var r in EnumerateObjectReferences(item))
                    yield return r;
        }
    }

    /// <summary>All media IDs referenced by a serialized property tree. Pure.</summary>
    public static IEnumerable<uint> ExtractMediaIds(string serializedTree)
    {
        foreach (Match m in MediaRefRx.Matches(serializedTree))
            if (uint.TryParse(m.Groups[1].Value, out var id))
                yield return id;
    }

    /// <summary>Full target path for one assignment under root (pure, sanitized). Runs of dots
    /// are collapsed and dot-only components dropped so no segment can traverse.</summary>
    public static string BuildTarget(string root, Assignment a, string mediaName, string ext)
    {
        var name = $"{a.MediaId}_{CleanComponent(mediaName)}{ext}";
        return Path.GetFullPath(Path.Combine(root,
            CleanComponent(a.Character), CleanComponent(a.Bucket),
            CleanComponent(a.Role), name));
    }

    internal static string CleanComponent(string raw)
    {
        var s = AudioNaming.Sanitize(raw);
        s = DotsRx.Replace(s, ".");
        s = s.Trim('.');
        return s.Length == 0 ? "_" : s;
    }

    private static readonly Regex DotsRx = new(@"\.+", RegexOptions.Compiled);
}
