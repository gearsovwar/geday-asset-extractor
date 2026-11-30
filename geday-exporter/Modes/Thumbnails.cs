using Geday.Shared;

namespace GedayExporter.Modes;

/// <summary>
/// --thumbs: stream one THUMB line per match so the GUI can paint a thumbnail grid while
/// we work. Each matched uasset is loaded and its primary export classified; textures are
/// decoded at the smallest mip &lt;= --thumb-size and written as a small PNG into --out.
/// Everything else gets a kind tag and no image, which is all the grid needs for an icon.
/// Bounded load timeouts keep one bad package from stalling the whole grid.
/// </summary>
internal static class Thumbnails
{
    public static async Task RunAsync(DefaultFileProvider provider, ExporterOptions o)
    {
        var filters = o.Filters;
        var outDir = o.OutDir;
        var thumbMax = o.ThumbSize;

        var cands = new List<GameFile>();
        foreach (var gf in provider.Files.Values)
        {
            if (!string.Equals(Path.GetExtension(gf.Path), ".uasset", StringComparison.OrdinalIgnoreCase)) continue;
            if (gf.Path.StartsWith("Engine/", StringComparison.OrdinalIgnoreCase)) continue;
            if (filters.Count > 0 && !filters.Any(f => gf.Path.ToLowerInvariant().Contains(f))) continue;
            cands.Add(gf);
        }
        cands.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        const int cap = 400;
        int skippedOverCap = 0;
        if (cands.Count > cap) { skippedOverCap = cands.Count - cap; cands.RemoveRange(cap, cands.Count - cap); }
        Console.WriteLine($"THUMBSTART {cands.Count}");
        int thumbIdx = 0;
        foreach (var gf in cands)
        {
            thumbIdx++;
            string kind = "asset", png = "", pngSmall = "";
            try
            {
                var obj = await AssetLoading.LoadWithTimeout(
                    async () => (await AssetLoading.LoadPrimaryExport(provider, gf))!,
                    TimeSpan.FromSeconds(20));
                if (obj is UTexture tex)
                {
                    kind = "texture";
                    var ct = tex.Decode(thumbMax, ETexturePlatform.DesktopMobile);
                    if (ct != null)
                    {
                        var name = ThumbNaming.ThumbName(gf.Path);
                        png = Path.Combine(outDir, name + ".png");
                        File.WriteAllBytes(png, ct.Encode(
                            new ExportOptions(texturePlatform: ETexturePlatform.DesktopMobile,
                                              textureFormat: ETextureFormat.Png,
                                              exportHdrTexturesAsHdr: false), out _));
                        // NOTE: the 64px list thumbnail is derived GUI-side from
                        // this file once. A second Decode() here would double the
                        // generation pass and misbehaves on partially-mipped tex.
                        pngSmall = "";
                    }
                }
                else if (obj != null)
                {
                    var t = obj.ExportType;
                    kind = t switch
                    {
                        _ when t.Contains("Texture") => "texture",
                        _ when t.Contains("Material") => "material",
                        _ when t.Contains("StaticMesh") || t.Contains("SkeletalMesh") || t.Contains("GeometryCollection") => "mesh",
                        _ when t.Contains("Sound") || t.Contains("Audio") => "audio",
                        _ when t.Contains("World") || t.Contains("Level") => "map",
                        _ when t.Contains("Animation") || t.Contains("Anim") => "animation",
                        _ when t.Contains("Blueprint") || t.Contains("Widget") => "blueprint",
                        _ => "asset",
                    };
                }
            }
            catch (Exception ex)
            {
                kind = "unloaded";
                Log.Debug(ex, "thumb load failed for {Path}", gf.Path);
            }
            Console.WriteLine($"THUMB|{gf.Path}|{png}|{kind}|{pngSmall}");
            // Keep RSS flat while the grid walks hundreds of packages.
            if (thumbIdx % 32 == 0)
                GC.Collect(1, GCCollectionMode.Optimized);
        }
        if (skippedOverCap > 0) Console.WriteLine($"THUMBNOTE skipped {skippedOverCap} of the last matches (cap)");
        Console.WriteLine("THUMBDONE");
        return;
    }
}
