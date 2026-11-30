using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Writers.Gltf;
using CUE4Parse.UE4.Writers;

namespace CUE4Parse_Conversion.Formats.Meshes;

public sealed class GltfMeshFormat : IMeshExportFormat
{
    public string DisplayName => "glTF 2.0 (binary)";

    public IReadOnlyList<ExportFile> BuildSkeletalMesh(string objectName, ExportOptions options, SkeletalMeshDto dto, IReadOnlyDictionary<string, string>? materialPaths = null)
    {
        var results = new List<ExportFile>();

        foreach (var lod in dto.LODs)
        {
            if (IsEmpty(lod.Sections.Length, lod.Indices.Length))
                continue;

            using var ar = new FArchiveWriter();
            new Gltf(objectName, lod, options.ExportMorphTargets, options).Save(ar);

            results.Add(new ExportFile("glb", ar.GetBuffer(), lod._suffix));
        }

        return results;
    }

    public IReadOnlyList<ExportFile> BuildStaticMesh(string objectName, ExportOptions options, StaticMeshDto dto, IReadOnlyDictionary<string, string>? materialPaths = null)
    {
        var results = new List<ExportFile>();
        foreach (var lod in dto.LODs)
        {
            if (IsEmpty(lod.Sections.Length, lod.Indices.Length))
                continue;

            using var ar = new FArchiveWriter();
            new Gltf(objectName, lod, options).Save(ar);

            results.Add(new ExportFile("glb", ar.GetBuffer(), lod._suffix));
        }

        return results;
    }

    // A LOD with no triangles would be written as a near-empty .glb that viewers show as
    // nothing. Skip it rather than leave a stub file next to the real mesh.
    private static bool IsEmpty(int sectionCount, int indexCount) => sectionCount == 0 || indexCount < 3;

    public IReadOnlyList<ExportFile> BuildSkeleton(string objectName, ExportOptions options, SkeletonDto dto)
        => throw new NotSupportedException(
            "glTF does not support skeleton-only exports. Please export a skeletal mesh to get a glTF file containing the skeleton.");
}

