using System.Numerics;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse_Conversion.Animations;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Writers.ActorX.Structs.Animations;
using CUE4Parse_Conversion.Writers.Gltf;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace GedayExporter.Export;

/// <summary>
/// Builds the .glb used to preview an animation: either a bare animated skeleton, or the clip
/// baked onto a chosen character mesh. Viewer-only; extraction still writes .ueanim.
/// </summary>
internal static class AnimPreviewGltf
{
    // UE is cm/Z-up, glTF is m/Y-up. Match CUE4Parse's mesh writer (UnitScale + SwapYZ) so a
    // previewed animation lines up with a previewed mesh.
    private const float UnitScale = 0.01f;
    private const float JointHalf = 0.015f;        // 3 cm marker cube per joint
    private const string ClipName = "Animation";   // the single glTF animation track

    private const int FastTextureSize = 512;
    private const int HighTextureSize = 1024;
    private const int MinSharedBones = 8;          // floor for the mesh/clip compatibility check

    /// <summary>Writes a bare animated skeleton (a cube per joint) to <paramref name="outDir"/>.
    /// Returns the path, or null if the clip has no skeleton or keys.</summary>
    public static string? TryWrite(UAnimSequence anim, string outDir)
    {
        if (!TryConvert(anim, out var seq, out var skeleton)) return null;
        if (skeleton.ReferenceSkeleton?.FinalRefBoneInfo is not { Length: > 0 } boneInfo) return null;
        var refPose = skeleton.ReferenceSkeleton.FinalRefBonePose;

        var scene = new SceneBuilder(anim.Name);
        var nodes = BuildSkeleton(boneInfo, refPose, anim.Name);

        var jointMat = new MaterialBuilder("joint")
            .WithBaseColor(new Vector4(0.85f, 0.2f, 0.2f, 1f))
            .WithMetallicRoughness(0f, 0.6f);
        var joint = BuildCube(JointHalf, jointMat);

        int frameCount = Math.Max(1, seq.NumFrames);
        float fps = Fps(seq);

        for (int b = 0; b < boneInfo.Length; b++)
        {
            var node = nodes[b];
            if (node is null) continue;
            scene.AddRigidMesh(joint, node); // the cube rides the bone node

            var track = b < seq.Tracks.Count ? seq.Tracks[b] : null;
            if (track is { } t && t.HasKeys())
                ApplyTrack(node, t, refPose[b], frameCount, fps);
        }

        var path = Path.Combine(outDir, FlatName(anim.Name) + ".glb");
        scene.ToGltf2().SaveGLB(path);
        return path;
    }

    /// <summary>Bakes the clip onto the skeletal mesh at <paramref name="meshPath"/>. Bones are
    /// matched by name, so a clip authored on a shared skeleton (e.g. Biped_Skeleton) plays on a
    /// character with its own compatible skeleton. Returns the path, or null when the mesh can't be
    /// loaded or its skeleton doesn't fit the clip.</summary>
    public static string? TryWriteOnMesh(DefaultFileProvider provider, UAnimSequence anim, string meshPath, string outDir, bool highQuality = false)
    {
        var mesh = LoadSkeletalMesh(provider, meshPath);
        if (mesh is null) { Log.Warning("anim preview: no skeletal mesh at {Path}", meshPath); return null; }
        if (!TryConvert(anim, out var seq, out var skeleton)) return null;
        if (skeleton.ReferenceSkeleton?.FinalRefBoneInfo is not { Length: > 0 } animBones) return null;

        // Additive clips store deltas; applied as absolute transforms they look broken, so show
        // the mesh in bind pose instead.
        bool additive = seq.IsAdditive;
        if (additive)
            Log.Warning("anim preview: {Name} is additive; showing the mesh without the animation", anim.Name);

        // Skip meshes whose skeleton barely overlaps the clip's; a biped clip on a Corpser would
        // just sit in bind pose. Names only, so it's cheap enough to run before the bake.
        var meshBones = new HashSet<string>(
            mesh.ReferenceSkeleton?.FinalRefBoneInfo?.Select(b => b.Name.Text) ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);
        int shared = animBones.Count(b => meshBones.Contains(b.Name.Text));
        if (shared < Math.Max(MinSharedBones, animBones.Length / 4))
        {
            Log.Warning("anim preview: {Mesh} shares only {Shared}/{Total} bones with {Anim}; not compatible",
                mesh.Name, shared, animBones.Length, anim.Name);
            return null;
        }

        var trackByName = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < animBones.Length; i++) trackByName[animBones[i].Name.Text] = i;

        int frameCount = Math.Max(1, seq.NumFrames);
        float fps = Fps(seq);

        void Bake(NodeBuilder[] armature, IReadOnlyList<MeshBoneDto> bones)
        {
            if (additive) return;
            for (int b = 0; b < bones.Count; b++)
            {
                var node = armature[b];
                if (node is null) continue;
                if (!trackByName.TryGetValue(bones[b].Name, out int ti) || ti >= seq.Tracks.Count) continue;
                var track = seq.Tracks[ti];
                if (track.HasKeys())
                    ApplyTrack(node, track, bones[b].Transform, frameCount, fps);
            }
        }

        // fast = reduced regular LOD + 512px textures (small, quick). high = decoded Nanite (the
        // real detail; LOD0 here is only the reduced game fallback) + 1024px textures.
        var opts = new ExportOptions(
            meshFormat: EMeshFormat.Gltf2,
            naniteMeshFormat: highQuality ? ENaniteMeshFormat.NaniteOnly : ENaniteMeshFormat.NoNanite,
            textureQuality: highQuality ? 95 : 90,
            exportHdrTexturesAsHdr: false,
            exportMorphTargets: false,
            embedMeshTextures: true,
            meshTextureMaxSize: highQuality ? HighTextureSize : FastTextureSize);

        using var dto = new SkeletalMeshDto(mesh, opts.MeshQuality, opts.NaniteMeshFormat);
        if (dto.LODs.Count == 0) return null;
        var lod = highQuality ? dto.LODs[0] : dto.LODs[Math.Min(dto.LODs.Count - 1, 1)];

        var gltf = new Gltf(anim.Name, lod, exportMorphTargets: false, opts, onArmatureBuilt: Bake);
        var path = Path.Combine(outDir, FlatName(anim.Name + "__on_" + mesh.Name) + ".glb");
        gltf.Model.SaveGLB(path);
        return path;
    }

    // Writes one bone's keyframes. Starts each frame from the bind pose so a track that only
    // animates rotation (say) leaves translation/scale at their bind values.
    private static void ApplyTrack(NodeBuilder node, CAnimTrack track, FTransform bind, int frameCount, float fps)
    {
        var rot = node.UseRotation(ClipName);
        var pos = node.UseTranslation(ClipName);
        var scl = node.UseScale(ClipName);
        for (int f = 0; f < frameCount; f++)
        {
            FQuat q = bind.Rotation;
            FVector p = bind.Translation;
            FVector s = bind.Scale3D;
            track.GetBoneTransform(f, frameCount, ref q, ref p, ref s);
            float t = f / fps;
            rot.WithPoint(t, Gltf.SwapYZ(q).ToQuaternion());
            pos.WithPoint(t, Gltf.SwapYZ(p * UnitScale));
            scl.WithPoint(t, Gltf.SwapYZ(s));
        }
    }

    private static bool TryConvert(UAnimSequence anim, out CAnimSequence seq, out USkeleton skeleton)
    {
        seq = null!; skeleton = null!;
        try
        {
            var set = anim.ConvertAnims();
            if (set.Skeleton is null || set.Sequences.FirstOrDefault() is not { } s) return false;
            seq = s; skeleton = set.Skeleton;
            return true;
        }
        catch (Exception e)
        {
            Log.Debug(e, "anim preview: ConvertAnims failed for {Name}", anim.Name);
            return false;
        }
    }

    private static float Fps(CAnimSequence seq) => seq.FramesPerSecond > 0.01f ? seq.FramesPerSecond : 30f;

    private static USkeletalMesh? LoadSkeletalMesh(DefaultFileProvider provider, string meshPath)
    {
        var p = meshPath.Trim();
        if (p.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            p = p[..^7];
        // try "package.object", then the package's first skeletal mesh export
        foreach (var candidate in new[] { p, p + "." + Path.GetFileName(p) })
        {
            try
            {
                if (provider.TryLoadPackageObject(candidate, out var obj) && obj is USkeletalMesh sm)
                    return sm;
            }
            catch { /* try the next form */ }
        }
        try { return provider.LoadPackage(p).GetExports().OfType<USkeletalMesh>().FirstOrDefault(); }
        catch { return null; }
    }

    // Builds the bone node hierarchy at its bind pose. Returns nodes indexed by bone; a bone with
    // no parent hangs off the (unused) armature root.
    private static NodeBuilder?[] BuildSkeleton(
        CUE4Parse.UE4.Assets.Exports.Animation.FMeshBoneInfo[] bones, FTransform[] refPose, string name)
    {
        var armatureRoot = new NodeBuilder(name + ".armature");
        var result = new NodeBuilder?[bones.Length];

        var children = new List<int>[bones.Length];
        for (int i = 0; i < bones.Length; i++) children[i] = new List<int>();
        for (int i = 0; i < bones.Length; i++)
        {
            int p = bones[i].ParentIndex;
            if (p >= 0 && p < bones.Length) children[p].Add(i);
        }

        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i].ParentIndex != -1) continue;
            var stack = new Stack<(int idx, NodeBuilder parent)>();
            stack.Push((i, armatureRoot));
            while (stack.Count > 0)
            {
                var (idx, parent) = stack.Pop();
                var t = idx < refPose.Length ? refPose[idx] : new FTransform();
                var node = parent.CreateNode(bones[idx].Name.Text)
                    .WithLocalRotation(Gltf.SwapYZ(t.Rotation).ToQuaternion())
                    .WithLocalTranslation(Gltf.SwapYZ(t.Translation * UnitScale))
                    .WithLocalScale(Gltf.SwapYZ(t.Scale3D));
                result[idx] = node;
                foreach (var c in children[idx]) stack.Push((c, node));
            }
        }
        return result;
    }

    private static IMeshBuilder<MaterialBuilder> BuildCube(float half, MaterialBuilder mat)
    {
        var mesh = new MeshBuilder<VertexPosition, VertexEmpty, VertexEmpty>("joint");
        var prim = mesh.UsePrimitive(mat);

        // one quad per face, independent verts (flat shading)
        (Vector3 n, Vector3 u, Vector3 v)[] faces =
        {
            (Vector3.UnitX,  Vector3.UnitY,  Vector3.UnitZ),
            (-Vector3.UnitX, Vector3.UnitZ,  Vector3.UnitY),
            (Vector3.UnitY,  Vector3.UnitZ,  Vector3.UnitX),
            (-Vector3.UnitY, Vector3.UnitX,  Vector3.UnitZ),
            (Vector3.UnitZ,  Vector3.UnitX,  Vector3.UnitY),
            (-Vector3.UnitZ, Vector3.UnitY,  Vector3.UnitX),
        };
        foreach (var (n, u, v) in faces)
        {
            var c = n * half;
            var a = c - u * half - v * half;
            var b = c + u * half - v * half;
            var d = c + u * half + v * half;
            var e = c - u * half + v * half;
            prim.AddTriangle(new VertexPosition(a), new VertexPosition(b), new VertexPosition(d));
            prim.AddTriangle(new VertexPosition(a), new VertexPosition(d), new VertexPosition(e));
        }
        return mesh;
    }

    // Short flat name so the preview path stays short and sits directly in the mapped folder.
    private static string FlatName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            s = s.Replace(c, '_');
        return s.Length > 120 ? s[..120] : s;
    }
}
