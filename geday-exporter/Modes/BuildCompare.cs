namespace GedayExporter.Modes;

/// <summary>--snapshot and --diff: record a build, and compare two recorded builds.</summary>
internal static class BuildCompare
{
    /// <summary>--snapshot &lt;file&gt;. Prints "SNAPSHOT|&lt;file&gt;|&lt;files&gt;|&lt;build&gt;" for the GUI.</summary>
    public static void WriteSnapshot(DefaultFileProvider provider, ExporterOptions o)
    {
        var snap = SnapshotBuilder.Build(provider, o.GameDir);
        var path = Path.GetFullPath(o.SnapshotPath!);
        snap.Write(path);
        Log.Information("Snapshot of build {Build} written to {Path}", snap.Build, path);
        Console.WriteLine($"SNAPSHOT|{path}|{snap.Files.Count}|{snap.Build}");
    }

    /// <summary>
    /// --diff &lt;old&gt; &lt;new&gt;: prints a summary and every change ("ADDED|CHANGED|REMOVED
    /// &lt;path&gt;"). With --out, also writes diff.csv there.
    /// </summary>
    public static void Diff(ExporterOptions o, bool writeCsv)
    {
        var older = BuildSnapshot.Read(o.DiffOld!);
        var newer = BuildSnapshot.Read(o.DiffNew!);
        if (newer.CreatedUtc < older.CreatedUtc)
            Console.Error.WriteLine("note: the 'new' snapshot is older than the 'old' one — swap them if that wasn't intended.");

        var diff = SnapshotDiff.Compare(older, newer);
        Console.WriteLine($"{older.Label}  ->  {newer.Label}");
        Console.WriteLine($"{diff.Added:N0} added, {diff.Changed:N0} changed, {diff.Removed:N0} removed");
        Console.WriteLine();
        foreach (var f in diff.ByFolder().Take(15))
            Console.WriteLine($"  {f.Folder,-60} +{f.Added,-6} ~{f.Changed,-6} -{f.Removed}");
        Console.WriteLine();
        foreach (var c in diff.Changes)
            Console.WriteLine($"{c.Kind.ToString().ToUpperInvariant()} {c.Path}");

        if (writeCsv)
        {
            Directory.CreateDirectory(o.OutDir);
            var csv = Path.Combine(o.OutDir, "diff.csv");
            diff.WriteCsv(csv, older, newer);
            Console.WriteLine($"Report written to {csv}");
        }
    }
}
