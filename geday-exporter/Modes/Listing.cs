namespace GedayExporter.Modes;

/// <summary>--list-dirs / --list-files: enumerate container records only (no loads, no
/// mappings needed). The GUI's folder picker and pak browser are built from these.</summary>
internal static class Listing
{
    /// <summary>Every directory that contains assets, as "DIR &lt;path/&gt;" lines.</summary>
    public static void ListDirs(DefaultFileProvider provider)
    {
        var dirs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in provider.Files.Keys)
        {
            if (!path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase)) continue;
            var slash = path.LastIndexOf('/');
            if (slash <= 0) continue;
            dirs.Add(path[..(slash + 1)]);
        }
        Console.WriteLine("DIRCOUNT " + dirs.Count);
        foreach (var d in dirs) Console.WriteLine("DIR " + d);
        return;
    }

    /// <summary>Every exportable file whose path contains <paramref name="listFilesPrefix"/>
    /// (empty = all) as "FILE|&lt;path&gt;|&lt;size&gt;", sorted.</summary>
    public static void ListFiles(DefaultFileProvider provider, string listFilesPrefix)
    {
        var files = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var gf in provider.Files.Values)
        {
            var p = gf.Path;
            if (listFilesPrefix.Length > 0 &&
                !p.Contains(listFilesPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext != ".uasset" && ext != ".umap" &&
                !AssetLoading.AudioExtensions.Contains(ext)) continue;
            files.Add($"FILE|{p}|{gf.Size}");
        }
        Console.WriteLine("DIRCOUNT " + files.Count);
        foreach (var f in files) Console.WriteLine(f);
        return;
    }
}
