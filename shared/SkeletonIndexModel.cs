using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Geday.Shared;

/// <summary>One skeletal asset in the index: a skeletal mesh or an animation, with the
/// skeleton it references and its bone names. Compiled into BOTH the exporter (writes the
/// index) and the GUI (reads it to offer only compatible meshes), so the shape never drifts.</summary>
internal sealed record SkeletonAsset(
    string Path,     // package path without extension, e.g. ".../COG_BairdBody_GP01"
    string Name,     // leaf name for display
    string Kind,     // "mesh" or "anim"
    string Skeleton, // referenced USkeleton path ("" if it couldn't be resolved)
    string[] Bones); // bone names (lower-cased on read for cheap comparison)

/// <summary>The on-disk skeleton index. Built on demand by the GUI's "Build skeleton index"
/// button; read by the animation viewer to populate its "View as:" list with meshes that can
/// actually play the selected clip (same skeleton, or enough shared bones).</summary>
internal sealed class SkeletonIndexFile
{
    public const int CurrentVersion = 1;
    public const string FileName = "skeleton-index.json";

    /// <summary>Floor for the mesh/clip bone-overlap test. Mirrors AnimPreviewGltf.MinSharedBones
    /// so the list only offers meshes the bake would actually accept.</summary>
    public const int MinSharedBones = 8;

    public int Version { get; set; } = CurrentVersion;
    public string BuiltUtc { get; set; } = "";
    public List<SkeletonAsset> Assets { get; set; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string PathIn(string dir) => System.IO.Path.Combine(dir, FileName);

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        // Fully qualified: the exporter has a global using for Newtonsoft.Json, whose
        // JsonSerializer would otherwise be ambiguous with System.Text.Json's here.
        File.WriteAllText(tmp, System.Text.Json.JsonSerializer.Serialize(this, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    /// <summary>Loads the index, or null if it's missing, unreadable or a newer format.</summary>
    public static SkeletonIndexFile? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var idx = System.Text.Json.JsonSerializer.Deserialize<SkeletonIndexFile>(File.ReadAllText(path), JsonOptions);
            if (idx is null || idx.Version != CurrentVersion) return null;
            // Normalize bones to lower case once so matching is a plain set lookup.
            foreach (var a in idx.Assets)
                for (int i = 0; i < a.Bones.Length; i++)
                    a.Bones[i] = a.Bones[i].ToLowerInvariant();
            return idx;
        }
        catch { return null; }
    }

    /// <summary>Mesh assets that can play the clip at <paramref name="animPath"/>: same skeleton,
    /// or a bone overlap the bake would accept. Ranked best-overlap first. Empty if the animation
    /// isn't in the index.</summary>
    public IReadOnlyList<SkeletonAsset> CompatibleMeshes(string animPath)
    {
        // The index stores paths without extension; callers may pass the ".uasset" form
        // (that's what --list-files emits). Compare on the stripped path either way.
        var want = StripExt(animPath);
        var anim = Assets.FirstOrDefault(a =>
            a.Kind == "anim" && string.Equals(StripExt(a.Path), want, StringComparison.OrdinalIgnoreCase));
        if (anim is null) return Array.Empty<SkeletonAsset>();

        var animBones = new HashSet<string>(anim.Bones, StringComparer.Ordinal);
        int floor = Math.Max(MinSharedBones, animBones.Count / 4);

        var ranked = new List<(SkeletonAsset Mesh, int Shared)>();
        foreach (var m in Assets)
        {
            if (m.Kind != "mesh") continue;
            bool sameSkel = anim.Skeleton.Length > 0 &&
                string.Equals(m.Skeleton, anim.Skeleton, StringComparison.OrdinalIgnoreCase);
            int shared = m.Bones.Count(animBones.Contains);
            if (sameSkel || shared >= floor)
                ranked.Add((m, sameSkel ? int.MaxValue : shared));
        }
        return ranked
            .OrderByDescending(x => x.Shared)
            .ThenBy(x => x.Mesh.Name, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Mesh)
            .ToList();
    }

    private static string StripExt(string path) =>
        path.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase) ? path[..^7]
        : path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase) ? path[..^5]
        : path;

    /// <summary>True if any pak under <paramref name="pakDir"/> is newer than the index file,
    /// i.e. a game update landed and the index should be rebuilt. Missing index or folder = stale.</summary>
    public static bool IsStale(string indexPath, string pakDir)
    {
        try
        {
            if (!File.Exists(indexPath)) return true;
            var built = File.GetLastWriteTimeUtc(indexPath);
            if (!Directory.Exists(pakDir)) return false; // can't tell; don't nag
            foreach (var pak in Directory.EnumerateFiles(pakDir, "*.utoc", SearchOption.AllDirectories))
                if (File.GetLastWriteTimeUtc(pak) > built) return true;
            foreach (var pak in Directory.EnumerateFiles(pakDir, "*.pak", SearchOption.AllDirectories))
                if (File.GetLastWriteTimeUtc(pak) > built) return true;
            return false;
        }
        catch { return false; }
    }
}
