using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Geday.Shared;

internal enum ChangeKind
{
    Added,
    Changed,
    Removed,
}

/// <summary>One file that differs between two builds. Sizes are -1 where the file doesn't exist.</summary>
internal sealed record FileChange(string Path, ChangeKind Kind, long OldSize, long NewSize);

/// <summary>Per-folder totals for the summary view.</summary>
internal sealed record FolderSummary(string Folder, int Added, int Changed, int Removed)
{
    public int Total => Added + Changed + Removed;
}

/// <summary>What changed between an older and a newer <see cref="BuildSnapshot"/>.</summary>
internal sealed class SnapshotDiff
{
    private SnapshotDiff(List<FileChange> changes) => Changes = changes;

    /// <summary>Every difference, sorted by path.</summary>
    public IReadOnlyList<FileChange> Changes { get; }

    public int Added => Changes.Count(c => c.Kind == ChangeKind.Added);
    public int Changed => Changes.Count(c => c.Kind == ChangeKind.Changed);
    public int Removed => Changes.Count(c => c.Kind == ChangeKind.Removed);

    public static SnapshotDiff Compare(BuildSnapshot older, BuildSnapshot newer)
    {
        var changes = new List<FileChange>();
        foreach (var (path, now) in newer.Files)
        {
            if (!older.Files.TryGetValue(path, out var before))
                changes.Add(new FileChange(path, ChangeKind.Added, -1, now.Size));
            else if (Differs(before, now))
                changes.Add(new FileChange(path, ChangeKind.Changed, before.Size, now.Size));
        }
        foreach (var (path, before) in older.Files)
            if (!newer.Files.ContainsKey(path))
                changes.Add(new FileChange(path, ChangeKind.Removed, before.Size, -1));

        changes.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        return new SnapshotDiff(changes);
    }

    /// <summary>Hashes decide when both sides have one; otherwise fall back to the size.</summary>
    public static bool Differs(SnapshotEntry a, SnapshotEntry b) =>
        a.Hash.Length > 0 && b.Hash.Length > 0
            ? !a.Hash.Equals(b.Hash, StringComparison.OrdinalIgnoreCase)
            : a.Size != b.Size;

    /// <summary>
    /// Package keys (path without extension) to export so every added or changed file is
    /// covered. A changed .ubulk (texture or mesh payload) means its .uasset has to be
    /// exported again, and both share the same key.
    /// </summary>
    public HashSet<string> PackagesToExport()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in Changes)
            if (c.Kind != ChangeKind.Removed)
                set.Add(PathWithoutExtension(c.Path));
        return set;
    }

    /// <summary>"a/b/c.uasset" → "a/b/c". Only the last segment's extension is removed.</summary>
    public static string PathWithoutExtension(string path)
    {
        var slash = path.LastIndexOf('/');
        var dot = path.LastIndexOf('.');
        return dot > slash ? path[..dot] : path;
    }

    /// <summary>Totals grouped by the first <paramref name="depth"/> folders of each path,
    /// biggest first — "where did this patch land?" at a glance.</summary>
    public IReadOnlyList<FolderSummary> ByFolder(int depth = 3)
    {
        return Changes
            .GroupBy(c => FolderKey(c.Path, depth), StringComparer.OrdinalIgnoreCase)
            .Select(g => new FolderSummary(g.Key,
                g.Count(c => c.Kind == ChangeKind.Added),
                g.Count(c => c.Kind == ChangeKind.Changed),
                g.Count(c => c.Kind == ChangeKind.Removed)))
            .OrderByDescending(s => s.Total)
            .ThenBy(s => s.Folder, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string FolderKey(string path, int depth)
    {
        var parts = path.Split('/');
        var folders = Math.Max(0, parts.Length - 1); // the last part is the file name
        return folders == 0 ? "(root)" : string.Join("/", parts.Take(Math.Min(depth, folders)));
    }

    /// <summary>CSV report: Change,Path,OldSize,NewSize (Excel-friendly, UTF-8 with BOM).</summary>
    public void WriteCsv(string path, BuildSnapshot older, BuildSnapshot newer)
    {
        using var w = new StreamWriter(path, false, new System.Text.UTF8Encoding(true));
        WriteCsv(w, older, newer);
    }

    public void WriteCsv(TextWriter w, BuildSnapshot older, BuildSnapshot newer)
    {
        w.WriteLine($"# {older.Label} -> {newer.Label}: {Added} added, {Changed} changed, {Removed} removed");
        w.WriteLine("Change,Path,OldSize,NewSize");
        foreach (var c in Changes)
            w.WriteLine(string.Join(",",
                c.Kind.ToString(), Csv.Escape(c.Path),
                c.OldSize < 0 ? "" : c.OldSize.ToString(CultureInfo.InvariantCulture),
                c.NewSize < 0 ? "" : c.NewSize.ToString(CultureInfo.InvariantCulture)));
    }
}

internal static class Csv
{
    /// <summary>RFC 4180 quoting: wrap in quotes when the value has a comma, quote or line break.</summary>
    public static string Escape(string value)
    {
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
