using System.Numerics;
using CUE4Parse.UE4.Assets.Exports.GeometryCollection;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Chaos.GeometryCollection;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Textures;
using CUE4Parse_Conversion.Writers.Gltf;
using SkiaSharp;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;
using VERTEX = SharpGLTF.Geometry.VertexBuilder<
    SharpGLTF.Geometry.VertexTypes.VertexPositionNormal,
    SharpGLTF.Geometry.VertexTypes.VertexTexture1,
    SharpGLTF.Geometry.VertexTypes.VertexEmpty>;

namespace GedayExporter.Export;

/// <summary>
/// Builds a textured .glb from a GeometryCollection (Chaos destruction asset). These have no
/// standard static/skeletal mesh, so the normal exporters skip them and the viewer shows nothing -
/// yet some weapons (e.g. the Locust Shotgun) ship ONLY as a GeometryCollection. The cooked render
/// buffers are preferred (real mesh + UVs + material sections); the Chaos simulation arrays are a
/// fallback. Pieces are assembled into their rest pose via the transform hierarchy, and each
/// material section gets its base-color + normal texture embedded, same as the regular mesh writer.
/// </summary>
internal static class GeometryCollectionGltf
{
    // UE is cm / Z-up, glTF is m / Y-up. Match CUE4Parse's mesh writer (UnitScale + Y/Z swap).
    private const float UnitScale = 0.01f;
    // Matches the regular mesh export default; the caller passes the run's --mesh-texture-size.
    private const int DefaultMaxTextureSize = 2048;

    private const string VerticesGroup = "Vertices";
    private const string FacesGroup = "Faces";
    private const string TransformGroup = "Transform";

    /// <summary>A weapon skin's per-section materials, from its SPE_SetWeaponMaterial effect.</summary>
    private sealed record SkinMats(UMaterialInterface? Base, UMaterialInterface? Mods, UMaterialInterface? Scope);

    private sealed class Builder
    {
        public readonly MeshBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty> Mesh;
        private readonly UGeometryCollection _gc;
        private readonly UMaterialInterface? _override;
        private readonly SkinMats? _skin;
        private readonly int _maxTex;
        private readonly Dictionary<int, MaterialBuilder> _mats = new();
        public int Added;

        public Builder(UGeometryCollection gc, int maxTex, UMaterialInterface? overrideMat = null, SkinMats? skin = null)
        {
            _gc = gc;
            _maxTex = maxTex;
            _override = overrideMat;
            _skin = skin;
            Mesh = new MeshBuilder<VertexPositionNormal, VertexTexture1, VertexEmpty>(gc.Name);
        }

        public PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexTexture1, VertexEmpty> Primitive(int matIdx)
        {
            // A skin maps each section to its base/mods/scope material; a plain override uses one
            // material for everything; otherwise each section keeps its own material.
            int key = _override != null ? -1 : matIdx;
            if (!_mats.TryGetValue(key, out var mat))
            {
                var chosen = _skin != null ? PickSkinMaterial(matIdx)
                    : _override ?? LoadGcMaterial(matIdx);
                mat = BuildMaterial(chosen, $"{_gc.Name}_mat{key}", _maxTex);
                _mats[key] = mat;
            }
            return Mesh.UsePrimitive(mat);
        }

        // Route a section to the skin's Base/Mods/Scope by the default material's name.
        private UMaterialInterface? PickSkinMaterial(int matIdx)
        {
            var name = matIdx >= 0 && matIdx < _gc.Materials.Length ? _gc.Materials[matIdx]?.Name ?? "" : "";
            var chosen = name.Contains("Mods", StringComparison.OrdinalIgnoreCase) ? _skin!.Mods
                : name.Contains("Scope", StringComparison.OrdinalIgnoreCase)
                  || name.Contains("Pipe", StringComparison.OrdinalIgnoreCase)
                  || name.Contains("Imulsion", StringComparison.OrdinalIgnoreCase) ? _skin!.Scope
                : _skin!.Base;
            return chosen ?? _skin!.Base ?? LoadGcMaterial(matIdx);
        }

        private UMaterialInterface? LoadGcMaterial(int matIdx)
        {
            var pi = matIdx >= 0 && matIdx < _gc.Materials.Length ? _gc.Materials[matIdx] : null;
            try { return pi?.Load<UMaterialInterface>(); } catch { return null; }
        }
    }

    /// <summary>Writes the assembled, textured collection to <paramref name="outDir"/>, or null when
    /// it has no usable geometry. Prefers the Nanite render mesh (E-Day stores the real UVs/normals
    /// there). <paramref name="skinPath"/> applies a weapon skin (WS_... asset); failing that,
    /// <paramref name="overrideMaterialPath"/> swaps one material onto the whole mesh.</summary>
    public static string? TryWrite(DefaultFileProvider provider, UGeometryCollection gc, string outDir,
        string? overrideMaterialPath = null, string? skinPath = null, int maxTextureSize = DefaultMaxTextureSize)
    {
        var skin = !string.IsNullOrWhiteSpace(skinPath) ? LoadSkin(provider, skinPath) : null;

        UMaterialInterface? overrideMat = null;
        if (skin is null && !string.IsNullOrWhiteSpace(overrideMaterialPath))
        {
            try { overrideMat = provider.LoadPackageObject<UMaterialInterface>(overrideMaterialPath); }
            catch (Exception e) { Log.Warning(e, "gc-material: could not load override {Path}", overrideMaterialPath); }
        }

        // With a skin or override we build from the Nanite LOD ourselves so materials can be swapped.
        // Without either, the proven Gltf writer gives the default look.
        if ((skin != null || overrideMat != null) && TryWriteFromLod(gc, outDir, overrideMat, skin, maxTextureSize) is { } swapped)
            return swapped;
        return TryWriteViaNanite(gc, outDir, maxTextureSize) ?? TryWriteHandRolled(gc, outDir, maxTextureSize);
    }

    // Reads a weapon skin's materials from its SPE_SetWeaponMaterial effect.
    private static SkinMats? LoadSkin(DefaultFileProvider provider, string skinPath)
    {
        try
        {
            var pkg = provider.LoadPackage(skinPath);
            var spe = pkg.GetExports().FirstOrDefault(e =>
                (e.ExportType ?? "").Contains("SetWeaponMaterial", StringComparison.OrdinalIgnoreCase));
            if (spe is null) return null;
            var b = spe.GetOrDefault<UMaterialInterface?>("BaseMaterial");
            var m = spe.GetOrDefault<UMaterialInterface?>("ModsMaterial");
            var s = spe.GetOrDefault<UMaterialInterface?>("ScopeMaterial");
            return b is null && m is null && s is null ? null : new SkinMats(b, m, s);
        }
        catch (Exception e)
        {
            Log.Warning(e, "gc-skin: could not load skin {Path}", skinPath);
            return null;
        }
    }

    // Decode the Nanite LOD (real UVs/normals) and build the glb ourselves so materials can be
    // swapped per section (a skin) or wholesale (an override).
    private static string? TryWriteFromLod(UGeometryCollection gc, string outDir,
        UMaterialInterface? overrideMat, SkinMats? skin, int maxTextureSize)
    {
        if (gc.RenderData?.NaniteResources is not { PageStreamingStates.Length: > 0 } nanite) return null;
        try
        {
            var mats = gc.Materials.Select(m => new MeshMaterialDto(m?.Name, m)).ToArray();
            var dto = new StaticMeshDto(gc, mats, nanite, ENaniteMeshFormat.NaniteOnly);
            if (dto.LODs.Count == 0) return null;

            var b = new Builder(gc, maxTextureSize, overrideMat, skin);
            AddFromLod(dto.LODs[0], b);
            if (b.Added == 0) return null;

            var scene = new SceneBuilder();
            scene.AddRigidMesh(b.Mesh, Matrix4x4.Identity);
            var path = Path.Combine(outDir, FlatName(gc.Name) + ".glb");
            Directory.CreateDirectory(outDir);
            scene.ToGltf2().SaveGLB(path);
            return path;
        }
        catch (Exception e)
        {
            Log.Debug(e, "geometry collection: override LOD path failed for {Name}", gc.Name);
            return null;
        }
    }

    private static void AddFromLod(MeshLodDto<MeshVertex> lod, Builder b)
    {
        VERTEX Vert(uint vi)
        {
            var v = lod.Vertices[vi];
            var pos = ToGltf(new Vector3(v.Position.X, v.Position.Y, v.Position.Z)) * UnitScale;
            var n = v.Normal;
            var nrm = Normalize(ToGltf(new Vector3(n.X, n.Y, n.Z)));
            return new VERTEX(new VertexPositionNormal(pos, nrm), new VertexTexture1(new Vector2(v.Uv.U, v.Uv.V)));
        }

        foreach (var s in lod.Sections)
        {
            if (!s.IsValid) continue;
            var prim = b.Primitive(s.MaterialIndex);
            int end = s.FirstIndex + s.NumFaces * 3;
            for (int k = s.FirstIndex; k + 2 < end && k + 2 < lod.Indices.Length; k += 3)
            {
                uint a = lod.Indices[k], b2 = lod.Indices[k + 1], c = lod.Indices[k + 2];
                if (a < lod.Vertices.Length && b2 < lod.Vertices.Length && c < lod.Vertices.Length)
                {
                    prim.AddTriangle(Vert(a), Vert(b2), Vert(c));
                    b.Added++;
                }
            }
        }
    }

    // Decode the GeometryCollection's Nanite resources into a static mesh (UVs, normals, material
    // sections) and hand it to the same Gltf writer the normal mesh export uses, so textures,
    // coordinate conversion and material resolution all match a regular mesh preview.
    private static string? TryWriteViaNanite(UGeometryCollection gc, string outDir, int maxTextureSize)
    {
        if (gc.RenderData?.NaniteResources is not { PageStreamingStates.Length: > 0 } nanite)
            return null;
        try
        {
            var mats = gc.Materials.Select(m => new MeshMaterialDto(m?.Name, m)).ToArray();
            var dto = new StaticMeshDto(gc, mats, nanite, ENaniteMeshFormat.NaniteOnly);
            if (dto.LODs.Count == 0) return null;

            var opts = new ExportOptions(
                meshFormat: EMeshFormat.Gltf2,
                naniteMeshFormat: ENaniteMeshFormat.NaniteOnly,
                textureQuality: 90,
                exportHdrTexturesAsHdr: false,
                exportMorphTargets: false,
                embedMeshTextures: true,
                meshTextureMaxSize: maxTextureSize);

            var gltf = new Gltf(gc.Name, dto.LODs[0], opts);
            var path = Path.Combine(outDir, FlatName(gc.Name) + ".glb");
            Directory.CreateDirectory(outDir);
            gltf.Model.SaveGLB(path);
            return path;
        }
        catch (Exception e)
        {
            Log.Debug(e, "geometry collection: Nanite path failed for {Name}, trying raw buffers", gc.Name);
            return null;
        }
    }

    private static string? TryWriteHandRolled(UGeometryCollection gc, string outDir, int maxTextureSize)
    {
        var globals = ReadGlobals(gc);
        var b = new Builder(gc, maxTextureSize);

        // Cooked render mesh first; it survives cooking when the Chaos arrays are stripped down to
        // a bounding-box proxy. Fall back to the simulation geometry otherwise.
        AddFromRenderData(gc, globals, b);
        if (b.Added == 0) AddFromChaos(gc, globals, b);
        if (b.Added == 0) return null;

        var scene = new SceneBuilder();
        scene.AddRigidMesh(b.Mesh, Matrix4x4.Identity);
        var path = Path.Combine(outDir, FlatName(gc.Name) + ".glb");
        Directory.CreateDirectory(outDir);
        scene.ToGltf2().SaveGLB(path);
        return path;
    }

    private static void AddFromRenderData(UGeometryCollection gc, Matrix4x4[] globals, Builder b)
    {
        if (gc.RenderData is not { bHasMeshData: true, MeshResources: { } mr }) return;
        var positions = mr.PositionVertexBuffer?.Verts;
        var index = mr.IndexBuffer;
        if (positions is not { Length: > 0 } || index is null || index.Length < 3) return;

        var uvs = mr.StaticMeshVertexBuffer?.UV;   // per-vertex: Normal[0..2] + UV[0..]
        var boneMap = mr.BoneMapVertexBuffer?.BoneMap;

        VERTEX Vert(int vi)
        {
            var m = BoneMatrix(globals, boneMap is { } bm && vi < bm.Length ? bm[vi] : -1);
            var pos = ToGltf(Vector3.Transform(ToNum(positions[vi]), m)) * UnitScale;
            Vector3 nrm = new(0, 1, 0);
            Vector2 uv = Vector2.Zero;
            if (uvs is { } ts && vi < ts.Length)
            {
                if (ts[vi].Normal is { Length: >= 3 } n)
                    nrm = Normalize(ToGltf(Vector3.TransformNormal(new Vector3(n[2].X, n[2].Y, n[2].Z), m)));
                if (ts[vi].UV is { Length: > 0 } tc)
                    uv = new Vector2(tc[0].U, tc[0].V);
            }
            return new VERTEX(new VertexPositionNormal(pos, nrm), new VertexTexture1(uv));
        }

        // Material sections map triangle ranges to a material; without them, one material for all.
        var sections = gc.RenderData.MeshDescription?.Sections;
        if (sections is { Length: > 0 })
        {
            foreach (var s in sections)
            {
                var prim = b.Primitive(s.MaterialIndex);
                int start = (int)s.TriangleStart * 3, count = (int)s.TriangleCount * 3;
                for (int k = start; k + 2 < start + count && k + 2 < index.Length; k += 3)
                    AddTri(prim, index[k], index[k + 1], index[k + 2], positions.Length, Vert, ref b.Added);
            }
        }
        else
        {
            var prim = b.Primitive(0);
            for (int k = 0; k + 2 < index.Length; k += 3)
                AddTri(prim, index[k], index[k + 1], index[k + 2], positions.Length, Vert, ref b.Added);
        }
    }

    private static void AddFromChaos(UGeometryCollection gc, Matrix4x4[] globals, Builder b)
    {
        var col = gc.GeometryCollection;
        if (col is null) return;
        var positions = col.GetAttributeValue<FVector>("Vertex", VerticesGroup);
        var faces = col.GetAttributeValue<FIntVector>("Indices", FacesGroup);
        if (positions is not { Length: > 0 } || faces is not { Length: > 0 }) return;

        var normals = col.GetAttributeValue<FVector>("Normal", VerticesGroup);
        var boneMap = col.GetAttributeValue<int>("BoneMap", VerticesGroup);
        var visible = col.GetAttributeValue<bool>("Visible", FacesGroup);
        var materialId = col.GetAttributeValue<int>("MaterialID", FacesGroup);
        var uvLayers = col.GetAttributeValue<FVector2D[]>("UVs", VerticesGroup);
        var uvLegacy = col.GetAttributeValue<FVector2D>("UV", VerticesGroup);

        VERTEX Vert(int vi)
        {
            var m = BoneMatrix(globals, boneMap is { } bm && vi < bm.Length ? bm[vi] : -1);
            var pos = ToGltf(Vector3.Transform(ToNum(positions[vi]), m)) * UnitScale;
            var nrm = normals is { } ns && vi < ns.Length
                ? Normalize(ToGltf(Vector3.TransformNormal(ToNum(ns[vi]), m)))
                : new Vector3(0, 1, 0);
            Vector2 uv = Vector2.Zero;
            if (uvLayers is { } ul && vi < ul.Length && ul[vi] is { Length: > 0 } layer)
                uv = new Vector2(layer[0].X, layer[0].Y);
            else if (uvLegacy is { } ug && vi < ug.Length)
                uv = new Vector2(ug[vi].X, ug[vi].Y);
            return new VERTEX(new VertexPositionNormal(pos, nrm), new VertexTexture1(uv));
        }

        for (int f = 0; f < faces.Length; f++)
        {
            if (visible is { } vis && f < vis.Length && !vis[f]) continue;
            int mat = materialId is { } mid && f < mid.Length ? mid[f] : 0;
            var prim = b.Primitive(mat);
            var t = faces[f];
            AddTri(prim, t.X, t.Y, t.Z, positions.Length, Vert, ref b.Added);
        }
    }

    private static void AddTri(
        PrimitiveBuilder<MaterialBuilder, VertexPositionNormal, VertexTexture1, VertexEmpty> prim,
        int a, int b, int c, int vertCount, Func<int, VERTEX> vert, ref int added)
    {
        if (!InRange(a, vertCount) || !InRange(b, vertCount) || !InRange(c, vertCount)) return;
        prim.AddTriangle(vert(a), vert(b), vert(c));
        added++;
    }

    // --- materials -------------------------------------------------------------------------

    private static MaterialBuilder BuildMaterial(UMaterialInterface? material, string name, int maxTex)
    {
        // White dielectric default so an untextured section still shows in a plain-lit viewer.
        var mat = new MaterialBuilder(name)
            .WithDoubleSide(true)
            .WithMetallicRoughnessShader()
            .WithBaseColor(Vector4.One)
            .WithMetallicRoughness(0.0f, 0.7f);
        if (material is null) return mat;
        try
        {
            var p = new CMaterialParams2();
            material.GetParams(p, EMaterialDepth.AllLayers);
            if (p.IsNull) return mat;

            // Base color: the layer albedo (named "...BaseColor"), else the usual diffuse match.
            var baseTex = FindTexture(p, k => k.Contains("BaseColor", StringComparison.OrdinalIgnoreCase))
                ?? FindFirst(p, CMaterialParams2.Diffuse[0], CMaterialParams2.FallbackDiffuse);
            if (Decode(baseTex, maxTex) is { } baseBmp)
                mat.WithChannelImage(KnownChannel.BaseColor, Png(baseBmp));

            // These weapons pack normal(RG) + metallic(B) + roughness(A) into one "_nmr" texture.
            // Unpack it into a glTF normal map and a metallic-roughness map so metal reads as metal
            // instead of flat grey. Fall back to a plain normal map if no packed texture is found.
            var nmrTex = FindTexture(p, k =>
                k.Contains("Normal", StringComparison.OrdinalIgnoreCase) &&
                (k.Contains("Metallic", StringComparison.OrdinalIgnoreCase) ||
                 k.Contains("Roughness", StringComparison.OrdinalIgnoreCase)));
            if (Decode(nmrTex, maxTex) is { } nmr)
            {
                mat.WithChannelImage(KnownChannel.Normal, Png(BuildNormal(nmr)));
                mat.WithChannelImage(KnownChannel.MetallicRoughness, Png(BuildMetallicRoughness(nmr)));
                // Stay dielectric (metallicFactor 0): a metallic glTF surface shows only
                // environment reflection (grey) and hides the painted albedo in this plain viewer.
                // Roughness still comes from the map, so the surface keeps its detail.
                mat.WithMetallicRoughness(0f, 1f);
            }
            else if (Decode(FindFirst(p, CMaterialParams2.Normals[0], CMaterialParams2.FallbackNormals), maxTex) is { } n)
            {
                mat.WithChannelImage(KnownChannel.Normal, Png(n));
            }
        }
        catch (Exception e)
        {
            Log.Debug(e, "geometry collection: could not texture material {Name}", name);
        }
        return mat;
    }

    private static UTexture2D? FindTexture(CMaterialParams2 p, Func<string, bool> keyMatches)
    {
        foreach (var (k, v) in p.Textures)
            if (keyMatches(k) && v is UTexture2D t) return t;
        return null;
    }

    private static UTexture2D? FindFirst(CMaterialParams2 p, string[] candidateNames, string fallbackName)
    {
        foreach (var n in candidateNames)
            if (p.Textures.TryGetValue(n, out var t) && t is UTexture2D t2) return t2;
        return p.Textures.TryGetValue(fallbackName, out var fb) && fb is UTexture2D f ? f : null;
    }

    private static SKBitmap? Decode(UTexture2D? tex2d, int maxTex)
    {
        if (tex2d is null) return null;
        var mip = tex2d.GetMipIndexByMaxSize(maxTex > 0 ? maxTex : int.MaxValue);
        if (mip < 0) mip = tex2d.GetFirstMipIndex();
        if (mip < 0) return null;
        return tex2d.DecodeMip(mip, ETexturePlatform.DesktopMobile)?.ToSkBitmap();
    }

    // Normal map from the packed texture: X,Y are R,G; reconstruct Z so lighting is correct.
    private static SKBitmap BuildNormal(SKBitmap src)
    {
        var dst = new SKBitmap(src.Width, src.Height);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
            {
                var s = src.GetPixel(x, y);
                float nx = s.Red / 127.5f - 1f, ny = s.Green / 127.5f - 1f;
                float nz = MathF.Sqrt(MathF.Max(0f, 1f - nx * nx - ny * ny));
                byte b = (byte)Math.Clamp((nz + 1f) * 127.5f, 0, 255);
                dst.SetPixel(x, y, new SKColor(s.Red, s.Green, b, 255));
            }
        return dst;
    }

    // glTF metallic-roughness: G = roughness, B = metallic. The packed texture holds metallic in B
    // and roughness in A.
    private static SKBitmap BuildMetallicRoughness(SKBitmap src)
    {
        var dst = new SKBitmap(src.Width, src.Height);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
            {
                var s = src.GetPixel(x, y);
                dst.SetPixel(x, y, new SKColor(0, s.Alpha, s.Blue, 255));
            }
        return dst;
    }

    private static ImageBuilder Png(SKBitmap bmp)
    {
        using var data = bmp.Encode(SKEncodedImageFormat.Png, 100);
        return ImageBuilder.From(data.ToArray(), "image/png");
    }

    // --- geometry helpers ------------------------------------------------------------------

    private static Matrix4x4 BoneMatrix(Matrix4x4[] globals, int bone) =>
        bone >= 0 && bone < globals.Length ? globals[bone] : Matrix4x4.Identity;

    // Each piece's transform is local to its parent; compose up the hierarchy to the rest pose.
    private static Matrix4x4[] ReadGlobals(UGeometryCollection gc)
    {
        var col = gc.GeometryCollection;
        var transforms = col?.GetAttributeValue<FTransform>("Transform", TransformGroup);
        if (transforms is not { Length: > 0 }) return Array.Empty<Matrix4x4>();
        var parents = col!.GetAttributeValue<int>("Parent", TransformGroup);

        var g = new Matrix4x4[transforms.Length];
        var done = new bool[transforms.Length];

        Matrix4x4 Resolve(int i, int depth)
        {
            if (done[i]) return g[i];
            var m = Local(transforms[i]);
            int p = parents is { } pp && i < pp.Length ? pp[i] : -1;
            g[i] = p >= 0 && p < transforms.Length && p != i && depth < transforms.Length
                ? m * Resolve(p, depth + 1)
                : m;
            done[i] = true;
            return g[i];
        }

        for (int i = 0; i < transforms.Length; i++) Resolve(i, 0);
        return g;
    }

    private static Matrix4x4 Local(FTransform t) =>
        Matrix4x4.CreateScale(t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z) *
        Matrix4x4.CreateFromQuaternion(new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W)) *
        Matrix4x4.CreateTranslation(t.Translation.X, t.Translation.Y, t.Translation.Z);

    private static bool InRange(int i, int len) => i >= 0 && i < len;
    private static Vector3 ToNum(FVector v) => new(v.X, v.Y, v.Z);
    private static Vector3 ToGltf(Vector3 v) => new(v.X, v.Z, v.Y);

    private static Vector3 Normalize(Vector3 v) =>
        v.LengthSquared() > 1e-10f ? Vector3.Normalize(v) : new Vector3(0, 1, 0);

    // The viewer host serves files by name; keep it filesystem-safe and flat.
    private static string FlatName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
