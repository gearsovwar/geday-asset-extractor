using CUE4Parse.UE4.IO;
using CUE4Parse.UE4.IO.Objects;
using CUE4Parse.UE4.Readers;

namespace GedayExporter.Snapshots;

/// <summary>
/// Builds a <see cref="BuildSnapshot"/> of the mounted install. Content hashes come from each
/// IoStore container's table of contents (.utoc), which records a hash for every chunk, so
/// nothing is decompressed and a full snapshot takes seconds. Files without a recorded hash
/// (legacy .pak entries, loose files) are compared by size only.
/// </summary>
internal static class SnapshotBuilder
{
    public static BuildSnapshot Build(DefaultFileProvider provider, string gameDir)
    {
        var snap = new BuildSnapshot
        {
            Build = BuildInfo.Detect(gameDir).Build,
            Source = Path.GetFullPath(gameDir),
            CreatedUtc = DateTime.UtcNow,
        };

        // The provider opens containers without the TOC meta block (it isn't needed to read
        // files), so re-read each container's TOC once with it to get the chunk hashes.
        var hashesByReader = new Dictionary<IoStoreReader, Dictionary<FIoChunkId, string>?>();
        int hashed = 0, sizeOnly = 0;

        foreach (var gf in provider.Files.Values)
        {
            var hash = "";
            if (gf is FIoStoreEntry entry)
            {
                if (!hashesByReader.TryGetValue(entry.IoStoreReader, out var map))
                    hashesByReader[entry.IoStoreReader] = map = ReadChunkHashes(entry.IoStoreReader, gameDir, provider);
                if (map != null && map.TryGetValue(entry.ChunkId, out var h)) hash = h;
            }
            if (hash.Length > 0) hashed++; else sizeOnly++;
            snap.Add(gf.Path, gf.Size, hash);
        }

        Log.Information("Snapshot: {Files} files from {Containers} containers ({Hashed} hashed, {SizeOnly} size-only)",
            snap.Files.Count, hashesByReader.Count, hashed, sizeOnly);
        return snap;
    }

    private static Dictionary<FIoChunkId, string>? ReadChunkHashes(IoStoreReader reader, string gameDir, DefaultFileProvider provider)
    {
        var tocPath = reader.Path;
        if (!File.Exists(tocPath))
        {
            // Readers are normally opened from a full path; fall back to finding the file.
            tocPath = Directory.EnumerateFiles(gameDir, reader.Name, SearchOption.AllDirectories).FirstOrDefault() ?? "";
        }
        if (tocPath.Length == 0)
        {
            Log.Warning("Snapshot: TOC for {Container} not found; its files are compared by size only", reader.Name);
            return null;
        }

        try
        {
            using var fs = File.OpenRead(tocPath);
            using var ar = new FStreamArchive(tocPath, fs, provider.Versions);
            var toc = new FIoStoreTocResource(ar, EIoStoreTocReadOptions.ReadTocMeta);
            if (toc.ChunkMetas is null) return null;
            var map = new Dictionary<FIoChunkId, string>(toc.ChunkIds.Length);
            for (int i = 0; i < toc.ChunkIds.Length && i < toc.ChunkMetas.Length; i++)
                map[toc.ChunkIds[i]] = toc.ChunkMetas[i].ChunkHash.ToString();
            return map;
        }
        catch (Exception ex)
        {
            Log.Warning("Snapshot: could not read chunk hashes from {Toc}: {Message}", tocPath, ex.Message);
            return null;
        }
    }
}
