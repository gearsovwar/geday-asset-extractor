using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json.Nodes;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Textures;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Versions;
using CUE4Parse.UE4.Writers;
using CUE4Parse.Utils;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.IO;
using SharpGLTF.Materials;
using SharpGLTF.Memory;
using SharpGLTF.Scenes;
using SharpGLTF.Schema2;
using Serilog;

namespace CUE4Parse_Conversion.Writers.Gltf;

using VERTEX = VertexPositionNormalTangent;

public class Gltf
{
    private const float UnitScale = 0.01f;

    public readonly ModelRoot Model;

    private readonly bool _embedTextures = true;
    private readonly int _maxTextureSize;

    public Gltf(string name, MeshLodDto<MeshVertex> lod, ExportOptions? options = null)
    {
        (_embedTextures, _maxTextureSize) = TextureSettings(options);
        var sceneBuilder = new SceneBuilder(name);
        var meshBuilder = new MeshBuilder<VERTEX, VertexColorXTextureX, VertexEmpty>($"LOD{lod.SourceLodIndex}");

        ExportMeshSections(meshBuilder, lod);

        sceneBuilder.AddRigidMesh(meshBuilder, Matrix4x4.CreateTranslation(0, 0, 0));

        Model = sceneBuilder.ToGltf2();
    }

    public Gltf(string name, MeshLodDto<SkinnedMeshVertex> lod, bool exportMorphTargets, ExportOptions? options = null,
        Action<NodeBuilder[], IReadOnlyList<MeshBoneDto>>? onArmatureBuilt = null)
    {
        (_embedTextures, _maxTextureSize) = TextureSettings(options);
        if (lod.Owner is not SkeletalMeshDto mesh)
            throw new ArgumentException("LOD owner must be a SkeletalMeshDto for skeletal meshes.", nameof(lod));

        var sceneBuilder = new SceneBuilder(name);
        var armatureRoot = new NodeBuilder($"{name}.ao_LOD{lod.SourceLodIndex}");
        var armature = CreateGltfSkeleton(mesh.Bones, armatureRoot);

        // Hook for animation baking: the caller may attach keyframes to the armature nodes
        // (matched to the mesh's bones) before the scene is finalized.
        onArmatureBuilt?.Invoke(armature, mesh.Bones);

        var meshBuilder = new MeshBuilder<VERTEX, VertexColorXTextureX, VertexJoints4>($"LOD{lod.SourceLodIndex}");
        ExportMeshSections(meshBuilder, lod);
        sceneBuilder.AddSkinnedMesh(meshBuilder, Matrix4x4.CreateTranslation(0, 0, 0), armature);

        if (exportMorphTargets && mesh.MorphTargets is { Length: > 0 } morphTargets)
        {
            var targetNames = "{\"targetNames\": [";
            for (var j = 0; j < morphTargets.Length; j++)
            {
                var morphTarget = morphTargets[j].Load<UMorphTarget>();
                if (morphTarget?.MorphLODModels == null || morphTarget.MorphLODModels.Length < lod.SourceLodIndex || morphTarget.MorphLODModels[lod.SourceLodIndex].Vertices.Length == 0)
                    continue;

                var morphBuilder = meshBuilder.UseMorphTarget(j);
                var morphModel = morphTarget.MorphLODModels[lod.SourceLodIndex];

                targetNames += $"\"{morphTarget.Name}\"";
                targetNames += j != morphTargets.Length - 1 ? "," : "";

                var verts = morphBuilder.Vertices.ToArray();
                foreach (var delta in morphModel.Vertices)
                {
                    var vert = lod.Vertices[delta.SourceIdx];
                    var srcVert = new VertexPositionNormalTangent(SwapYZ(vert.Position * UnitScale),SwapYZAndNormalize((FVector)vert.Normal) , SwapYZAndNormalize((Vector4)vert.Tangent));
                    var index = FindVert(srcVert, verts);
                    if (index == -1)  continue;

                    morphBuilder.SetVertexDelta(morphBuilder.Vertices.ElementAt(index), new VertexGeometryDelta(SwapYZ(delta.PositionDelta * UnitScale), Vector3.Zero, SwapYZAndNormalize(delta.TangentZDelta)));
                }
            }

            targetNames += "]}";
            meshBuilder.Extras = JsonNode.Parse(targetNames);
        }

        Model = sceneBuilder.ToGltf2();
    }

    private static int FindVert(VertexPositionNormalTangent a, VertexPositionNormalTangent[] b)
    {
        for (int i = 0; i < b.Length; i++)
        {
            if (b[i].GetPosition() == a.GetPosition()) // not a good idea but i don't see any other way
                return i;
        }
        return -1;
    }

    private static (bool embed, int maxSize) TextureSettings(ExportOptions? options)
        => options is null ? (true, 0) : (options.EmbedMeshTextures, options.MeshTextureMaxSize);

    public void Save(FArchiveWriter Ar)
    {
        Ar.Write(Model.WriteGLB());
    }

    public static NodeBuilder[] CreateGltfSkeleton(IReadOnlyList<MeshBoneDto> bones, NodeBuilder armatureNode)
    {
        var result = new NodeBuilder[bones.Count];

        // build children lookup in one pass — O(N) instead of O(N²) recursive scan
        var children = new List<int>[bones.Count];
        for (var i = 0; i < bones.Count; i++) children[i] = [];
        for (var i = 0; i < bones.Count; i++)
        {
            var p = bones[i].ParentIndex;
            if (p >= 0 && p < bones.Count) children[p].Add(i);
        }

        // process root bones (parentIndex == -1)
        for (var i = 0; i < bones.Count; i++)
        {
            if (bones[i].ParentIndex != -1) continue;

            // iterative DFS — avoids stack overflow on deep hierarchies
            var stack = new Stack<(int index, NodeBuilder parent)>();
            stack.Push((i, armatureNode));
            while (stack.Count > 0)
            {
                var (idx, parentNode) = stack.Pop();
                var bone = bones[idx];
                var node = parentNode
                    .CreateNode(bone.Name)
                    .WithLocalRotation(SwapYZ(bone.Transform.Rotation).ToQuaternion())
                    .WithLocalTranslation(SwapYZ(bone.Transform.Translation * UnitScale))
                    .WithLocalScale(SwapYZ(bone.Transform.Scale3D));
                result[idx] = node;
                foreach (var childIdx in children[idx])
                    stack.Push((childIdx, node));
            }
        }

        return result;
    }

    // Resolve a material slot's textures and attach them to the glTF material.
    // Failures are not fatal: the mesh still exports, just untextured.
    private void AttachTextures(MaterialBuilder mat, MeshMaterialDto? slot)
    {
        if (!_embedTextures || slot is not { Material: { } matIndex })
            return;
        try
        {
            var material = matIndex.Load<UMaterialInterface>();
            if (material == null)
                return;

            var parameters = new CMaterialParams2();
            material.GetParams(parameters, EMaterialDepth.AllLayers);
            if (parameters.IsNull)
                return;

            AttachChannel(mat, KnownChannel.BaseColor, parameters, CMaterialParams2.Diffuse[0], CMaterialParams2.FallbackDiffuse);
            AttachChannel(mat, KnownChannel.Normal, parameters, CMaterialParams2.Normals[0], CMaterialParams2.FallbackNormals);
            // NOTE: don't attach MetallicRoughness from SpecularMasks — for these assets it
            // resolves to the normal map, and the glTF default metallicFactor=1.0 renders the
            // mesh black without an environment map. We set dielectric factors on the material
            // instead so the base color shows in a plain-lit viewer.
        }
        catch (Exception e)
        {
            Serilog.Log.Debug(e, "glTF: could not attach textures for material slot {Slot}", mat.Name);
        }
    }

    // Cache encoded PNGs by texture path + size so the parts of one weapon (which all
    // share a texture set) decode each texture once. Bounded so bulk runs stay sane.
    private static readonly ConcurrentDictionary<string, byte[]> _texPngCache = new();
    private static long _texPngCacheBytes;
    private const long MaxTexPngCacheBytes = 1L * 1024 * 1024 * 1024; // ~1 GB

    private void AttachChannel(MaterialBuilder mat, KnownChannel channel, CMaterialParams2 parameters, string[] candidateNames, string fallbackName)
    {
        UUnrealMaterial? tex = null;
        foreach (var name in candidateNames)
        {
            if (parameters.Textures.TryGetValue(name, out var t)) { tex = t; break; }
        }
        tex ??= parameters.Textures.TryGetValue(fallbackName, out var fb) ? fb : null;
        if (tex is not UTexture2D tex2d)
            return;

        // Full-size (maxSize=0) must go through GetMipIndexByMaxSize too: this game's
        // textures are Virtual Textures whose mips live in tile data, not in
        // PlatformData.Mips — GetFirstMipIndex() (the old Full path) always said
        // "no valid mip" and every GLB came out untextured. int.MaxValue selects the
        // largest mip on both the VT branch (returns tile mip 0) and the normal one.
        var mip = tex2d.GetMipIndexByMaxSize(_maxTextureSize > 0 ? _maxTextureSize : int.MaxValue);
        if (mip < 0)
            mip = tex2d.GetFirstMipIndex();
        if (mip < 0)
        {
            Serilog.Log.Debug("glTF attach miss: no valid mip for {Tex} (maxSize={Max})",
                tex2d.Name, _maxTextureSize);
            return;
        }
        string? key = null;
        try { key = $"{tex2d.GetPathName()}@{mip}"; } catch { /* unnamed texture: just don't cache */ }

        if (key == null || !_texPngCache.TryGetValue(key, out var png))
        {
            var decoded = tex2d.DecodeMip(mip, ETexturePlatform.DesktopMobile);
            png = decoded?.Encode(ETextureFormat.Png, false, out _);
            if (png is not { Length: > 0 })
            {
                Serilog.Log.Debug("glTF attach miss: decode/encode null for {Tex} mip {Mip} (maxSize={Max})",
                    tex2d.Name, mip, _maxTextureSize);
                return;
            }

            if (key != null)
            {
                if (Interlocked.Add(ref _texPngCacheBytes, png.Length) < MaxTexPngCacheBytes)
                    _texPngCache.TryAdd(key, png);
                else
                    Interlocked.Add(ref _texPngCacheBytes, -png.Length); // over the cap: don't cache
            }
        }

        mat.WithChannelImage(channel, ImageBuilder.From(png, "image/png"));
    }

    private void ExportMeshSections<TVertex>(IMeshBuilder<MaterialBuilder> builder, MeshLodDto<TVertex> lod) where TVertex : struct, IMeshVertex
    {
        // Gears E-Day meshes use vertex colors as gore/damage masks, not tints. In glTF,
        // COLOR_0 multiplies the base color, and these masks are mostly black -> the whole
        // mesh renders black. Strip them (treat as no vertex colors) so the diffuse shows.
        FColor[]? colors = null;

        var uvCount = 1 + lod.ExtraUvs.Length;
        var uvList1 = new Vector2[uvCount];
        var uvList2 = new Vector2[uvCount];
        var uvList3 = new Vector2[uvCount];

        var isSkinned = typeof(TVertex) == typeof(SkinnedMeshVertex);

        for (var i = 0; i < lod.Sections.Length; i++)
        {
            var section = lod.Sections[i];
            var slot = lod.Owner.GetMaterial(section);
            // dielectric defaults (metallic=0) so base color shows without an env map;
            // roughness 0.7 is a reasonable mid value for these game assets.
            var mat = new MaterialBuilder().WithBaseColor(Vector4.One).WithMetallicRoughness(0.0f, 0.7f);
            mat.Name = slot?.SlotName ?? $"MaterialSlot_{i}";
            AttachTextures(mat, slot);

            var prim = builder.UsePrimitive(mat);

            for (var j = 0; j < section.NumFaces; j++)
            {
                var idx0 = lod.Indices[section.FirstIndex + j * 3 + 0];
                var idx1 = lod.Indices[section.FirstIndex + j * 3 + 1];
                var idx2 = lod.Indices[section.FirstIndex + j * 3 + 2];

                var vert1 = lod.Vertices[idx0];
                var vert2 = lod.Vertices[idx1];
                var vert3 = lod.Vertices[idx2];

                var (v1, v2, v3) = PrepareTris(vert1, vert2, vert3);

                // fill shared UV lists in-place (no per-triangle allocation)
                uvList1[0] = (Vector2)vert1.Uv;
                uvList2[0] = (Vector2)vert2.Uv;
                uvList3[0] = (Vector2)vert3.Uv;
                for (var k = 0; k < lod.ExtraUvs.Length; k++)
                {
                    uvList1[k + 1] = (Vector2)lod.ExtraUvs[k][idx0];
                    uvList2[k + 1] = (Vector2)lod.ExtraUvs[k][idx1];
                    uvList3[k + 1] = (Vector2)lod.ExtraUvs[k][idx2];
                }

                var white = new FColor(255, 255, 255, 255);
                var c1 = new VertexColorXTextureX(uvList1, colors != null ? colors[idx0] : white);
                var c2 = new VertexColorXTextureX(uvList2, colors != null ? colors[idx1] : white);
                var c3 = new VertexColorXTextureX(uvList3, colors != null ? colors[idx2] : white);

                IVertexBuilder a, b, c;
                if (isSkinned && vert1 is SkinnedMeshVertex j1 && vert2 is SkinnedMeshVertex j2 && vert3 is SkinnedMeshVertex j3)
                {
                    var (jv1, jv2, jv3) = PrepareVertexJoints(j1, j2, j3);
                    a = new VertexBuilder<VERTEX, VertexColorXTextureX, VertexJoints4>(v1, c1, jv1);
                    b = new VertexBuilder<VERTEX, VertexColorXTextureX, VertexJoints4>(v2, c2, jv2);
                    c = new VertexBuilder<VERTEX, VertexColorXTextureX, VertexJoints4>(v3, c3, jv3);
                }
                else
                {
                    a = new VertexBuilder<VERTEX, VertexColorXTextureX, VertexEmpty>(v1, c1);
                    b = new VertexBuilder<VERTEX, VertexColorXTextureX, VertexEmpty>(v2, c2);
                    c = new VertexBuilder<VERTEX, VertexColorXTextureX, VertexEmpty>(v3, c3);
                }

                prim.AddTriangle(a, b, c);
            }
        }
    }

    public static VertexJoints4 PrepareVertexJoint(SkinnedMeshVertex vert)
    {
        var bindings = new (int, float)[vert.Influences.Length];
        for (var i = 0; i < bindings.Length; i++)
        {
            bindings[i] = (vert.Influences[i].Bone, vert.Influences[i].Weight);
        }
        return new VertexJoints4(bindings);
    }

    public static (VertexJoints4, VertexJoints4, VertexJoints4) PrepareVertexJoints(SkinnedMeshVertex vert1, SkinnedMeshVertex vert2, SkinnedMeshVertex vert3)
    {
        var jv1 = PrepareVertexJoint(vert1);
        var jv2 = PrepareVertexJoint(vert2);
        var jv3 = PrepareVertexJoint(vert3);

        return (jv1, jv2, jv3);
    }

    private static (VERTEX, VERTEX, VERTEX) PrepareTris(IMeshVertex vert1, IMeshVertex vert2, IMeshVertex vert3)
    {
        var v1 = new VertexPositionNormalTangent(SwapYZ(vert1.Position * UnitScale),SwapYZAndNormalize((FVector)vert1.Normal) , SwapYZAndNormalize((Vector4)vert1.Tangent));
        var v2 = new VertexPositionNormalTangent(SwapYZ(vert2.Position * UnitScale), SwapYZAndNormalize((FVector)vert2.Normal), SwapYZAndNormalize((Vector4)vert2.Tangent));
        var v3 = new VertexPositionNormalTangent(SwapYZ(vert3.Position * UnitScale), SwapYZAndNormalize((FVector)vert3.Normal), SwapYZAndNormalize((Vector4)vert3.Tangent));

        return (v1, v2, v3);
    }

    public static FVector SwapYZAndNormalize(FVector vec)
    {
        var res = SwapYZ(vec);
        res.Normalize();
        return res;
    }

    public static FVector SwapYZ(FVector vec)
    {
        var res = new FVector(vec.X, vec.Z, vec.Y);
        return res;
    }

    public static FQuat SwapYZ(FQuat quat) => new (quat.X, quat.Z, quat.Y, -quat.W);

    public static Vector4 SwapYZAndNormalize(Vector4 vec)
    {
      return Vector4.Normalize(new Vector4(vec.X, vec.Z, vec.Y, vec.W));
    }
}
