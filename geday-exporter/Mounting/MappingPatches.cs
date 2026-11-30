namespace GedayExporter.Mounting;

/// <summary>
/// Corrects types the game's mappings get wrong (Unknown array inner types, Unknown
/// property types from the reflection dumper) so meshes and their structs deserialize.
/// </summary>
internal static class MappingPatches
{
    public static void Apply(DefaultFileProvider provider)
    {
        if (provider.MappingsContainer?.MappingsForGame is { } mappings)
        {
            // map: "TypeName.PropertyName" -> inner element type for ArrayProperty/SetProperty
            var containerInnerTypes = new Dictionary<string, CUE4Parse.MappingsProvider.PropertyType>
            {
                ["StaticMesh.StaticMaterials"] = new CUE4Parse.MappingsProvider.PropertyType("StructProperty", "StaticMaterial"),
                ["StaticMesh.Sockets"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                // SkeletalMeshLODInfo arrays with Unknown inner types
                ["SkeletalMeshLODInfo.MorphTargetsToRemove"] = new CUE4Parse.MappingsProvider.PropertyType("NameProperty"),
                ["SkeletalMeshLODInfo.BonesToRemove"] = new CUE4Parse.MappingsProvider.PropertyType("StructProperty", "BoneReference"),
                ["SkeletalMeshLODInfo.BonesToPrioritize"] = new CUE4Parse.MappingsProvider.PropertyType("StructProperty", "BoneReference"),
                ["SkeletalMeshLODInfo.SectionsToPrioritize"] = new CUE4Parse.MappingsProvider.PropertyType("StructProperty", "SectionReference"),
                ["SkeletalMeshLODInfo.LODMaterialMap"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                // AnimSlotGroup
                ["AnimSlotGroup.SlotNames"] = new CUE4Parse.MappingsProvider.PropertyType("NameProperty"),
                // SkeletalMesh arrays
                ["SkeletalMesh.MeshClothingAssets"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                ["SkeletalMesh.Sockets"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                ["SkeletalMesh.BakedStaticMeshGibs"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                // SkeletalMesh cached Nanite topography sets
                ["SkeletalMesh.CachedHighQualityNaniteSpatialTopographyLODs"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                ["SkeletalMesh.CachedLowQualityNaniteSpatialTopographyLODs"] = new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty"),
                // SkeletalMeshSourceModel
                ["SkeletalMeshSourceModel.CachedSkinWeightProfileNames"] = new CUE4Parse.MappingsProvider.PropertyType("NameProperty"),
                ["SkeletalMeshSourceModel.CachedMorphTargetNames"] = new CUE4Parse.MappingsProvider.PropertyType("NameProperty"),
                // HairGroupsInfo (groom)
                ["HairGroupInfoWithVisibility.HairGroupsMeshes"] = new CUE4Parse.MappingsProvider.PropertyType("StructProperty", "HairGroupsMeshesSourceDescription"),
            };
            // map: "TypeName.PropertyName" -> (keyType, valueType) for MapProperty
            var mapTypes = new Dictionary<string, (CUE4Parse.MappingsProvider.PropertyType key, CUE4Parse.MappingsProvider.PropertyType value)>
            {
                ["SkeletalMesh.CachedSpatialTopographyOverrideMaterials"] = (new CUE4Parse.MappingsProvider.PropertyType("NameProperty"), new CUE4Parse.MappingsProvider.PropertyType("ObjectProperty")),
            };
            int fixedContainers = 0;
            foreach (var kv in mappings.Types)
            {
                foreach (var prop in kv.Value.Properties.Values)
                {
                    var mt = prop.MappingType;
                    if ((mt.Type == "ArrayProperty" || mt.Type == "SetProperty") && (mt.InnerType == null || mt.InnerType.Type == "Unknown"))
                    {
                        if (containerInnerTypes.TryGetValue(kv.Key + "." + prop.Name, out var innerPt))
                        {
                            mt.InnerType = innerPt;
                            fixedContainers++;
                        }
                    }
                    else if (mt.Type == "MapProperty" && (mt.InnerType == null || mt.InnerType.Type == "Unknown" || mt.ValueType == null || mt.ValueType.Type == "Unknown"))
                    {
                        if (mapTypes.TryGetValue(kv.Key + "." + prop.Name, out var kvp))
                        {
                            mt.InnerType = kvp.key;
                            mt.ValueType = kvp.value;
                            fixedContainers++;
                        }
                    }
                }
            }
            Log.Information("Patched {Count} container inner types", fixedContainers);

            // The reflection dumper (refl_dump) could not resolve many FName, FString, int32,
            // bool, and object property types — they appear as "Unknown" in the JMAP.
            // CUE4Parse cannot deserialize structs with Unknown-typed properties (it reads
            // 0 bytes for them, misaligning every field that follows). Patch them to their
            // correct UE types so StaticMesh, SkeletalMesh, and related structs parse.
            var propertyTypeOverrides = new Dictionary<string, CUE4Parse.MappingsProvider.PropertyType>
            {
                // ── StaticMaterial (array element of StaticMesh.StaticMaterials) ──
                ["StaticMaterial.MaterialSlotName"] = new("NameProperty"),
                ["StaticMaterial.ImportedMaterialSlotName"] = new("NameProperty"),
                // ── StaticMeshSourceModel ──
                ["StaticMeshSourceModel.CacheMeshDescriptionTrianglesCount"] = new("IntProperty"),
                ["StaticMeshSourceModel.CacheMeshDescriptionVerticesCount"] = new("IntProperty"),
                ["StaticMeshSourceModel.SourceImportFilename"] = new("StrProperty"),
                // ── StaticMeshBudgetInfo ──
                ["StaticMeshBudgetInfo.LodGroupName"] = new("NameProperty"),
                ["StaticMeshBudgetInfo.MinimumExtent"] = new("StructProperty", "Vector"),
                // ── StaticMeshVertexColorLODData ──
                ["StaticMeshVertexColorLODData.LODIndex"] = new("IntProperty"),
                // ── SkeletalMeshSourceModel ──
                ["SkeletalMeshSourceModel.CachedHasVertexColors"] = new("BoolProperty"),
                // ── SkeletalMeshOptimizationSettings ──
                ["SkeletalMeshOptimizationSettings.MaxNumOfTriangles"] = new("IntProperty"),
                ["SkeletalMeshOptimizationSettings.MaxNumOfVerts"] = new("IntProperty"),
                // ── SkeletalMeshClothBuildParams ──
                ["SkeletalMeshClothBuildParams.TargetAsset"] = new("ObjectProperty"),
                ["SkeletalMeshClothBuildParams.AssetName"] = new("StrProperty"),
                // ── SkeletalMeshSamplingRegion ──
                ["SkeletalMeshSamplingRegion.Name"] = new("NameProperty"),
                // ── SkeletalMeshSamplingRegionBoneFilter ──
                ["SkeletalMeshSamplingRegionBoneFilter.BoneName"] = new("NameProperty"),
                // ── SkeletalMeshSamplingRegionMaterialFilter ──
                ["SkeletalMeshSamplingRegionMaterialFilter.MaterialName"] = new("NameProperty"),
                // ── BoneReference (used in SkeletalMeshLODInfo.BonesToRemove/BonesToPrioritize) ──
                ["BoneReference.BoneName"] = new("NameProperty"),
                // ── SkeletalMeshVertexAttributeInfo (used in SkeletalMeshLODInfo.VertexAttributes) ──
                ["SkeletalMeshVertexAttributeInfo.Name"] = new("NameProperty"),
                // ── SkinnedMeshComponentDescriptorBase ──
                ["SkinnedMeshComponentDescriptorBase.Hash"] = new("IntProperty"),
                ["SkinnedMeshComponentDescriptorBase.ComponentClass"] = new("ObjectProperty"),
                // ── SkinnedMeshInstanceData ──
                ["SkinnedMeshInstanceData.BankIndex"] = new("IntProperty"),
                // ── MeshReductionSettings ──
                ["MeshReductionSettings.MaxNumOfTriangles"] = new("IntProperty"),
                ["MeshReductionSettings.MaxNumOfVerts"] = new("IntProperty"),
                // ── MeshNaniteSettings ──
                ["MeshNaniteSettings.TargetMinimumResidencyInKB"] = new("UInt32Property"),
                // ── SkeletalMeshSocket (hero rigs) ──
                ["SkeletalMeshSocket.SocketName"] = new("NameProperty"),
                ["SkeletalMeshSocket.BoneName"] = new("NameProperty"),
                // ── Material.ShadingModels ──
                ["MaterialShadingModelField.ShadingModelField"] = new("IntProperty"),
                // ── SkinWeightProfileInfo ──
                ["SkinWeightProfileInfo.Name"] = new("NameProperty"),
                // ── MeshApproximationSettings ──
                ["MeshApproximationSettings.NaniteMinimumResidencyInKB"] = new("Int64Property"),
                // ── MeshInstancingSettings ──
                ["MeshInstancingSettings.ActorClassToUse"] = new("ObjectProperty"),
                ["MeshInstancingSettings.ISMComponentToUse"] = new("ObjectProperty"),
                // ── SocketReference ──
                ["SocketReference.SocketName"] = new("NameProperty"),
                // ── LocationBoneSocketInfo ──
                ["LocationBoneSocketInfo.BoneSocketName"] = new("NameProperty"),
                // ── HairGroupsMeshesSourceDescription ──
                ["HairGroupsMeshesSourceDescription.MaterialSlotName"] = new("NameProperty"),
                ["HairGroupsMeshesSourceDescription.ImportedMeshKey"] = new("StrProperty"),
                // ── DatasmithStaticMaterialTemplate ──
                ["DatasmithStaticMaterialTemplate.MaterialSlotName"] = new("NameProperty"),
                // ── SkinnedMeshStaticState ──
                ["SkinnedMeshStaticState.MaterialRelevance"] = new("StructProperty", "MaterialRelevance"),

                // ── Core engine math structs (UE5 uses doubles) ──
                ["Vector.X"] = new("DoubleProperty"),
                ["Vector.Y"] = new("DoubleProperty"),
                ["Vector.Z"] = new("DoubleProperty"),
                ["Vector2D.X"] = new("DoubleProperty"),
                ["Vector2D.Y"] = new("DoubleProperty"),
                ["Vector4.X"] = new("DoubleProperty"),
                ["Vector4.Y"] = new("DoubleProperty"),
                ["Vector4.Z"] = new("DoubleProperty"),
                ["Vector4.W"] = new("DoubleProperty"),
                ["Rotator.Pitch"] = new("DoubleProperty"),
                ["Rotator.Roll"] = new("DoubleProperty"),
                ["Rotator.Yaw"] = new("DoubleProperty"),
                ["Quat.X"] = new("DoubleProperty"),
                ["Quat.Y"] = new("DoubleProperty"),
                ["Quat.Z"] = new("DoubleProperty"),
                ["Quat.W"] = new("DoubleProperty"),
                ["Plane.W"] = new("DoubleProperty"),
                ["BoxSphereBounds.SphereRadius"] = new("DoubleProperty"),
                // ── MaterialParameterInfo (used by material instances) ──
                ["MaterialParameterInfo.Name"] = new("NameProperty"),
                ["MaterialParameterInfo.Level"] = new("IntProperty"),
                // ── MaterialTextureInfo (texture streaming) ──
                ["MaterialTextureInfo.TextureName"] = new("NameProperty"),
                // ── LandscapeMaterialTextureStreamingInfo ──
                ["LandscapeMaterialTextureStreamingInfo.TextureName"] = new("NameProperty"),
                // ── PerQualityLevelInt ──
                ["PerQualityLevelInt.PerQuality"] = new("IntProperty"),
                // ── SkeletalMesh (Nanite/post-process cached arrays + blueprint refs) ──
                ["SkeletalMesh.CachedHighQualityNaniteSpatialTopographyLODs"] = new("SetProperty", innerType: new("ObjectProperty")),
                ["SkeletalMesh.CachedLowQualityNaniteSpatialTopographyLODs"] = new("SetProperty", innerType: new("ObjectProperty")),
                ["SkeletalMesh.CachedSpatialTopographyOverrideMaterials"] = new("MapProperty", innerType: new("NameProperty"), valueType: new("ObjectProperty")),
                ["SkeletalMesh.PostProcessAnimBlueprint"] = new("ObjectProperty"),
                // ── NiagaraRendererMaterialTextureParameter ──
                ["NiagaraRendererMaterialTextureParameter.MaterialParameterName"] = new("NameProperty"),
                // ── DateTime ──
                ["DateTime.Ticks"] = new("Int64Property"),
                // ── Delegate / Multicast delegate common types ──
                ["DelegateProperty.Delegate"] = new("NameProperty"),
            };
            int fixedProps = 0;
            foreach (var kv in mappings.Types)
            {
                foreach (var prop in kv.Value.Properties.Values)
                {
                    var mt = prop.MappingType;
                    if (mt.Type == "Unknown")
                    {
                        if (propertyTypeOverrides.TryGetValue(kv.Key + "." + prop.Name, out var correctType))
                        {
                            mt.Type = correctType.Type;
                            mt.StructType = correctType.StructType;
                            mt.InnerType = correctType.InnerType;
                            mt.ValueType = correctType.ValueType;
                            fixedProps++;
                        }
                    }
                }
            }
            Log.Information("Patched {Count} Unknown property types to correct types", fixedProps);
        }
    }
}
