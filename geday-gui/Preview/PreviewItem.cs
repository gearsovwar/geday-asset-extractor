using GedayGui.Core;

namespace GedayGui.Preview;

internal enum PreviewKind
{
    Empty,
    Image,
    Audio,
    Model,
    File,
}

/// <summary>Something to show in a preview pane: a file on disk and how to present it.</summary>
internal sealed record PreviewItem(PreviewKind Kind, string Path, string Name, string Info)
{
    public static PreviewItem Empty { get; } = new(PreviewKind.Empty, "", "", "");

    private static readonly HashSet<string> ImageExt = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" };
    private static readonly HashSet<string> AudioExt = new(StringComparer.OrdinalIgnoreCase) { ".wav", ".ogg", ".mp3", ".flac" };
    private static readonly HashSet<string> ModelExt = new(StringComparer.OrdinalIgnoreCase) { ".glb", ".gltf" };

    public string Extension => System.IO.Path.GetExtension(Path).TrimStart('.').ToUpperInvariant();

    /// <summary>Picks the presentation from the file extension. <paramref name="size"/> is an
    /// already formatted size ("12.3 MB"); when null it is read from disk.</summary>
    public static PreviewItem FromFile(string path, string? size = null)
    {
        var ext = System.IO.Path.GetExtension(path);
        var kind = ImageExt.Contains(ext) ? PreviewKind.Image
                 : AudioExt.Contains(ext) ? PreviewKind.Audio
                 : ModelExt.Contains(ext) ? PreviewKind.Model
                 : PreviewKind.File;
        if (size is null)
        {
            try { size = Paths.FormatSize(new FileInfo(path).Length); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { size = ""; }
        }
        var info = kind == PreviewKind.File
            ? Paths.KindOf(path) + (string.IsNullOrEmpty(size) ? "" : " · " + size)
            : size;
        return new PreviewItem(kind, path, System.IO.Path.GetFileName(path), info);
    }

    /// <summary>Picks the most interesting file a single-asset export produced: a model beats
    /// a texture (its textures come along), a texture beats audio, anything beats nothing.</summary>
    public static string? BestOf(IEnumerable<string> files)
    {
        string? best = null;
        int bestRank = int.MaxValue;
        long bestSize = -1;
        foreach (var f in files)
        {
            var ext = System.IO.Path.GetExtension(f);
            int rank = ModelExt.Contains(ext) ? 0 : ImageExt.Contains(ext) ? 1 : AudioExt.Contains(ext) ? 2
                     : ext.Equals(".log", StringComparison.OrdinalIgnoreCase) ? 9 : 5;
            long size = 0;
            try { size = new FileInfo(f).Length; } catch (IOException) { }
            if (rank < bestRank || (rank == bestRank && size > bestSize))
                (best, bestRank, bestSize) = (f, rank, size);
        }
        return best;
    }
}
