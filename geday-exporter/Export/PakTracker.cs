namespace GedayExporter.Export;

/// <summary>
/// Which container ("pak") each file lives in, with stable human-friendly numbering, so
/// progress lines can say which pak is being read. For images-only runs it also knows how
/// many image candidates each pak holds (the GUI's "found x/y images in pak i/N").
/// </summary>
internal sealed class PakTracker
{
    public List<string> Names { get; } = new();
    public Dictionary<string, int> IndexByFile { get; }
    /// <summary>Image candidates per pak (images-only runs; empty otherwise).</summary>
    public int[] Totals { get; } = Array.Empty<int>();
    /// <summary>Images exported so far per pak (images-only runs).</summary>
    public int[] Dones { get; }

    public PakTracker(DefaultFileProvider provider, IReadOnlyList<GameFile>? imageFiles)
    {
        var pakIdxByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        IndexByFile = new Dictionary<string, int>(provider.Files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var gf in provider.Files.Values)
        {
            var cname = gf is VfsEntry ve ? ve.Vfs.Name : "loose";
            if (!pakIdxByName.TryGetValue(cname, out var idx))
            {
                idx = Names.Count;
                pakIdxByName[cname] = idx;
                Names.Add(cname);
            }
            IndexByFile[gf.PathWithoutExtension] = idx;
        }

        Dones = new int[Names.Count];
        if (imageFiles is not null)
        {
            Totals = new int[Names.Count];
            foreach (var f in imageFiles)
                if (IndexByFile.TryGetValue(f.PathWithoutExtension, out var pi))
                    Totals[pi]++;
        }
    }
}
