namespace GedayExporter.Modes;

/// <summary>--manifest and --content-manifest: inventories of what the containers hold.</summary>
internal static class Manifests
{
    /// <summary>--content-manifest: path, size and SHA-256 of each file's decompressed bytes
    /// (content_manifest.tsv) — the basis for build-to-build diffs.</summary>
    public static async Task WriteContentManifestAsync(DefaultFileProvider provider, ExporterOptions o)
    {
        var filters = o.Filters;
        var outDir = o.OutDir;

        Directory.CreateDirectory(outDir);
        var manifestFile = Path.Combine(outDir, "content_manifest.tsv");
        long totalFiles = 0;
        long failedFiles = 0;
        using (var writer = new StreamWriter(manifestFile))
        {
            writer.WriteLine("Path\tSize\tSha256");
            foreach (var file in provider.Files.Values)
            {
                var lp = file.Path.ToLowerInvariant();
                if (filters.Count > 0 && !filters.Any(f => lp.Contains(f))) continue;
                try
                {
                    byte[] data;
                    if (file.IsUePackage)
                    {
                        var saved = await provider.SavePackageAsync(file);
                        using var ms = new MemoryStream();
                        foreach (var kv in saved.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
                            ms.Write(kv.Value, 0, kv.Value.Length);
                        data = ms.ToArray();
                    }
                    else
                    {
                        data = file.Read();
                    }
                    var hash = System.Security.Cryptography.SHA256.HashData(data);
                    writer.WriteLine($"{file.Path}\t{data.Length}\t{Convert.ToHexString(hash)}");
                    totalFiles++;
                }
                catch (Exception ex)
                {
                    failedFiles++;
                    Log.Warning("content-manifest failed {Path}: {Msg}", file.Path, ex.Message);
                }
            }
        }
        Log.Information("content-manifest written: {Count} files, {Failed} failed -> {Path}", totalFiles, failedFiles, manifestFile);
        return;
    }

    /// <summary>--manifest: every path, plus per-category lists and a summary.</summary>
    public static void WritePathManifest(DefaultFileProvider provider, ExporterOptions o)
    {
        var gameDir = o.GameDir;
        var outDir = o.OutDir;

        Directory.CreateDirectory(outDir);
        var manifestFile = Path.Combine(outDir, "manifest.txt");
        var manifestSummaryFile = Path.Combine(outDir, "manifest_summary.txt");
        var maps = new List<string>();
        var weapons = new List<string>();
        var characters = new List<string>();
        var audio = new List<string>();
        var meshes = new List<string>();
        var textures = new List<string>();
        var extCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        long totalFiles = 0;

        var mapsFile = Path.Combine(outDir, "manifest_maps.txt");
        var weaponsFile = Path.Combine(outDir, "manifest_weapons.txt");
        var charactersFile = Path.Combine(outDir, "manifest_characters.txt");
        var audioFile = Path.Combine(outDir, "manifest_audio.txt");
        var meshesFile = Path.Combine(outDir, "manifest_meshes.txt");
        var texturesFile = Path.Combine(outDir, "manifest_textures.txt");

        using (var allWriter = new StreamWriter(manifestFile))
        using (var mapsWriter = new StreamWriter(mapsFile))
        using (var weaponsWriter = new StreamWriter(weaponsFile))
        using (var charactersWriter = new StreamWriter(charactersFile))
        using (var audioWriter = new StreamWriter(audioFile))
        using (var meshesWriter = new StreamWriter(meshesFile))
        using (var texturesWriter = new StreamWriter(texturesFile))
        {
            foreach (var file in provider.Files.Values)
            {
                var path = file.Path;
                allWriter.WriteLine(path);
                totalFiles++;
                var ext = Path.GetExtension(path).ToLowerInvariant();
                extCounts[ext] = extCounts.GetValueOrDefault(ext) + 1;
                var lowerPath = path.ToLowerInvariant();

                if (ext == ".umap" || lowerPath.Contains("/maps/"))
                {
                    mapsWriter.WriteLine(path);
                    maps.Add(path);
                }
                if (lowerPath.Contains("/weapons/") || lowerPath.Contains("/weapon/"))
                {
                    weaponsWriter.WriteLine(path);
                    weapons.Add(path);
                }
                if (lowerPath.Contains("/characters/") || lowerPath.Contains("/character/") ||
                    lowerPath.Contains("/pawns/") || lowerPath.Contains("/player/"))
                {
                    charactersWriter.WriteLine(path);
                    characters.Add(path);
                }
                if (AssetLoading.AudioExtensions.Contains(Path.GetExtension(path)) ||
                    lowerPath.Contains("/sound/") || lowerPath.Contains("/audio/") ||
                    lowerPath.Contains("/wwiseaudio/"))
                {
                    audioWriter.WriteLine(path);
                    audio.Add(path);
                }
                if (lowerPath.Contains("/meshes/") || lowerPath.Contains("/staticmesh/") ||
                    lowerPath.Contains("/skeletalmesh/"))
                {
                    meshesWriter.WriteLine(path);
                    meshes.Add(path);
                }
                if (lowerPath.Contains("/textures/") || lowerPath.Contains("/materials/") ||
                    lowerPath.Contains("/material/") || lowerPath.Contains("/texture/"))
                {
                    texturesWriter.WriteLine(path);
                    textures.Add(path);
                }
            }
        }

        using (var sw = new StreamWriter(manifestSummaryFile))
        {
            sw.WriteLine($"Game: {gameDir}");
            sw.WriteLine($"Manifest generated: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
            sw.WriteLine($"Total files: {totalFiles:N0}");
            sw.WriteLine();
            sw.WriteLine("Extension counts (top):");
            foreach (var kv in extCounts.OrderByDescending(kv => kv.Value).Take(50))
                sw.WriteLine($"  {kv.Key}: {kv.Value:N0}");
            sw.WriteLine();
            sw.WriteLine($"Maps (.umap + /Maps/): {maps.Count:N0}");
            sw.WriteLine($"Weapons (/Weapons/ /Weapon/): {weapons.Count:N0}");
            sw.WriteLine($"Characters/players (/Characters/ /Character/ /Pawns/ /Player/): {characters.Count:N0}");
            sw.WriteLine($"Audio (.wem/.bnk + Sound/Audio/WwiseAudio): {audio.Count:N0}");
            sw.WriteLine($"Meshes (/Meshes/ /StaticMesh/ /SkeletalMesh/): {meshes.Count:N0}");
            sw.WriteLine($"Textures/Materials (/Textures/ /Materials/ /Material/ /Texture/): {textures.Count:N0}");
            sw.WriteLine();
            sw.WriteLine("Manifest files:");
            sw.WriteLine($"  {manifestFile}");
            sw.WriteLine($"  {mapsFile}");
            sw.WriteLine($"  {weaponsFile}");
            sw.WriteLine($"  {charactersFile}");
            sw.WriteLine($"  {audioFile}");
            sw.WriteLine($"  {meshesFile}");
            sw.WriteLine($"  {texturesFile}");
            sw.WriteLine($"  {manifestSummaryFile}");
        }

        Log.Information("Manifest written: {Count} files", totalFiles);
        Log.Information("Maps: {Maps}, Weapons: {Weapons}, Characters: {Characters}, Audio: {Audio}, Meshes: {Meshes}, Textures: {Textures}",
            maps.Count, weapons.Count, characters.Count, audio.Count, meshes.Count, textures.Count);
        return;
    }
}
