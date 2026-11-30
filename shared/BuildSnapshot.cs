using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Geday.Shared;

/// <summary>Size and content hash of one file inside the game's containers.</summary>
/// <param name="Hash">Hex content hash from the container's table of contents, or "" when the
/// container doesn't record one (then only the size is compared).</param>
internal sealed record SnapshotEntry(long Size, string Hash);

/// <summary>
/// A record of every file in one game build: path, size and content hash. Snapshots are
/// cheap to take (they read hashes from the container TOCs, nothing is decompressed) and
/// two of them are enough to say exactly what a patch added, changed or removed.
/// Stored as gzip-compressed TSV with "#key&lt;TAB&gt;value" header lines.
/// </summary>
internal sealed class BuildSnapshot
{
    public const int FormatVersion = 1;
    public const string FileExtension = ".gedaysnap";
    private const string Magic = "#geday-snapshot";

    /// <summary>Steam build id when known (e.g. "26628437"), otherwise a description.</summary>
    public string Build { get; set; } = "unknown";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    /// <summary>The Paks folder the snapshot was taken from.</summary>
    public string Source { get; set; } = "";
    /// <summary>Declared file count from the header (equals Files.Count once loaded).</summary>
    public int FileCount { get; private set; }

    public Dictionary<string, SnapshotEntry> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Add(string path, long size, string hash)
    {
        if (path.Length == 0 || path[0] == '#' || path.IndexOfAny(new[] { '\t', '\n', '\r' }) >= 0)
            throw new ArgumentException("Path can't start with '#' or contain a tab or newline: " + path, nameof(path));
        Files[path] = new SnapshotEntry(size, hash ?? "");
        FileCount = Files.Count;
    }

    /// <summary>A short human label, e.g. "Build 26628437 · 2026-11-29".</summary>
    public string Label => $"Build {Build} · {CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm}";

    // ------------------------------------------------------------------ write

    public void Write(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
            Write(fs);
        File.Move(tmp, path, overwrite: true); // never leave a half-written snapshot behind
    }

    public void Write(Stream stream)
    {
        using var gz = new GZipStream(stream, CompressionLevel.Optimal, leaveOpen: true);
        using var w = new StreamWriter(gz, new UTF8Encoding(false)) { NewLine = "\n" };
        w.WriteLine($"{Magic}\t{FormatVersion}");
        w.WriteLine($"#build\t{Clean(Build)}");
        w.WriteLine($"#created\t{CreatedUtc.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)}");
        w.WriteLine($"#source\t{Clean(Source)}");
        w.WriteLine($"#files\t{Files.Count}");
        var paths = new List<string>(Files.Keys);
        paths.Sort(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            var e = Files[p];
            w.Write(p);
            w.Write('\t');
            w.Write(e.Size.ToString(CultureInfo.InvariantCulture));
            w.Write('\t');
            w.Write(e.Hash);
            w.Write('\n');
        }
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

    // ------------------------------------------------------------------ read

    public static BuildSnapshot Read(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs, headerOnly: false);
    }

    /// <summary>Reads just the header (build, date, count) — for listing saved snapshots
    /// without loading half a million rows.</summary>
    public static BuildSnapshot ReadHeader(string path)
    {
        using var fs = File.OpenRead(path);
        return Read(fs, headerOnly: true);
    }

    public static BuildSnapshot Read(Stream stream, bool headerOnly = false)
    {
        using var gz = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var r = new StreamReader(gz, Encoding.UTF8);
        var snap = new BuildSnapshot();

        var first = r.ReadLine();
        if (first is null || !first.StartsWith(Magic + "\t", StringComparison.Ordinal))
            throw new InvalidDataException("Not a geday snapshot file.");
        if (!int.TryParse(first[(Magic.Length + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var version)
            || version > FormatVersion)
            throw new InvalidDataException($"Snapshot format {first[(Magic.Length + 1)..]} is newer than this tool supports.");

        int lineNo = 1;
        string? line;
        while ((line = r.ReadLine()) is not null)
        {
            lineNo++;
            if (line.Length == 0) continue;
            if (line[0] == '#')
            {
                var tab = line.IndexOf('\t');
                if (tab < 0) continue;
                var key = line[1..tab];
                var value = line[(tab + 1)..];
                switch (key)
                {
                    case "build": snap.Build = value; break;
                    case "source": snap.Source = value; break;
                    case "files":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) snap.FileCount = n;
                        break;
                    case "created":
                        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt))
                            snap.CreatedUtc = dt;
                        break;
                }
                continue;
            }
            if (headerOnly) break;

            var t1 = line.IndexOf('\t');
            var t2 = t1 < 0 ? -1 : line.IndexOf('\t', t1 + 1);
            if (t1 <= 0 || t2 < 0 ||
                !long.TryParse(line.AsSpan(t1 + 1, t2 - t1 - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
                throw new InvalidDataException($"Malformed snapshot row at line {lineNo}.");
            snap.Files[line[..t1]] = new SnapshotEntry(size, line[(t2 + 1)..]);
        }

        if (!headerOnly) snap.FileCount = snap.Files.Count;
        return snap;
    }
}
