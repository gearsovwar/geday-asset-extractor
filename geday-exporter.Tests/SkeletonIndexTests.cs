using System;
using System.IO;
using System.Linq;
using Geday.Shared;
using Xunit;

namespace GedayExporter.Tests;

/// <summary>
/// The animation viewer offers a mesh only when the index says it shares the clip's skeleton
/// (or enough bones). These pin that matching so a wrong mesh never sneaks in and T-poses.
/// </summary>
public class SkeletonIndexTests
{
    private static string[] Bones(string prefix, int n) =>
        Enumerable.Range(0, n).Select(i => $"{prefix}_{i}").ToArray();

    private static SkeletonIndexFile Index(params SkeletonAsset[] assets) =>
        new() { BuiltUtc = DateTime.UtcNow.ToString("o"), Assets = assets.ToList() };

    [Fact]
    public void Same_skeleton_is_compatible_even_with_no_shared_bone_names()
    {
        var idx = Index(
            new SkeletonAsset("anims/run", "run", "anim", "/Game/Biped_Skeleton", Bones("a", 30)),
            new SkeletonAsset("chars/baird", "Baird", "mesh", "/Game/Biped_Skeleton", Bones("z", 30)));

        var hit = idx.CompatibleMeshes("anims/run");
        Assert.Single(hit);
        Assert.Equal("chars/baird", hit[0].Path);
    }

    [Fact]
    public void Different_skeleton_needs_enough_shared_bones()
    {
        var animBones = Bones("b", 40); // floor = max(8, 40/4) = 10
        var idx = Index(
            new SkeletonAsset("anims/clip", "clip", "anim", "/Game/SkelA", animBones),
            new SkeletonAsset("mesh/ok", "Ok", "mesh", "/Game/SkelB", animBones.Take(12).ToArray()),
            new SkeletonAsset("mesh/no", "No", "mesh", "/Game/SkelC", animBones.Take(5).ToArray()));

        var hit = idx.CompatibleMeshes("anims/clip");
        Assert.Single(hit);
        Assert.Equal("mesh/ok", hit[0].Path);
    }

    [Fact]
    public void Same_skeleton_ranks_above_mere_bone_overlap()
    {
        var animBones = Bones("c", 40);
        var idx = Index(
            new SkeletonAsset("anims/clip", "clip", "anim", "/Game/SkelA", animBones),
            new SkeletonAsset("mesh/overlap", "Overlap", "mesh", "/Game/Other", animBones.Take(20).ToArray()),
            new SkeletonAsset("mesh/exact", "Exact", "mesh", "/Game/SkelA", animBones.Take(12).ToArray()));

        var hit = idx.CompatibleMeshes("anims/clip");
        Assert.Equal(2, hit.Count);
        Assert.Equal("mesh/exact", hit[0].Path); // exact-skeleton match comes first
    }

    [Fact]
    public void Animation_path_with_extension_still_matches()
    {
        var idx = Index(
            new SkeletonAsset("anims/door_open", "door_open", "anim", "/Game/Door", Bones("d", 20)),
            new SkeletonAsset("props/door", "Door", "mesh", "/Game/Door", Bones("x", 20)));

        Assert.Single(idx.CompatibleMeshes("anims/door_open.uasset"));
    }

    [Fact]
    public void Unknown_animation_returns_empty()
    {
        var idx = Index(new SkeletonAsset("mesh/a", "A", "mesh", "/Game/S", Bones("a", 10)));
        Assert.Empty(idx.CompatibleMeshes("anims/missing"));
    }

    [Fact]
    public void Save_then_load_round_trips_and_lower_cases_bones()
    {
        var idx = Index(
            new SkeletonAsset("anims/run", "run", "anim", "/Game/S", new[] { "Root", "Pelvis" }),
            new SkeletonAsset("mesh/b", "B", "mesh", "/Game/S", new[] { "Root", "Pelvis" }));

        var path = Path.Combine(Path.GetTempPath(), $"skelidx_{Guid.NewGuid():N}.json");
        try
        {
            idx.Save(path);
            var loaded = SkeletonIndexFile.Load(path);
            Assert.NotNull(loaded);
            Assert.Equal(2, loaded!.Assets.Count);
            // Load lower-cases bones; a same-skeleton match still works regardless.
            Assert.Single(loaded.CompatibleMeshes("anims/run"));
            Assert.All(loaded.Assets, a => Assert.All(a.Bones, b => Assert.Equal(b.ToLowerInvariant(), b)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_returns_null_for_a_newer_version()
    {
        var path = Path.Combine(Path.GetTempPath(), $"skelidx_{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"version\":999,\"builtUtc\":\"x\",\"assets\":[]}");
            Assert.Null(SkeletonIndexFile.Load(path));
        }
        finally { File.Delete(path); }
    }
}
