using CUE4Parse.GameTypes.AoC.Objects;
using CUE4Parse.GameTypes.DaysGone.Assets;
using CUE4Parse.GameTypes.SOD2.Assets;
using CUE4Parse.UE4.Assets.Objects.Properties;
using CUE4Parse.UE4.Assets.Readers;
using CUE4Parse.UE4.Exceptions;
using CUE4Parse.UE4.Versions;
using Newtonsoft.Json;

namespace CUE4Parse.UE4.Assets.Objects;

[JsonConverter(typeof(UScriptMapConverter))]
public class UScriptMap
{
    public Dictionary<FPropertyTagType, FPropertyTagType?> Properties;

    public UScriptMap() => Properties = [];

    public UScriptMap(Dictionary<FPropertyTagType, FPropertyTagType?> properties) => Properties = properties;

    public UScriptMap(FAssetArchive Ar, FPropertyTagData tagData, ReadType readType)
    {
        if (Ar.Ver < EUnrealEngineObjectUE4Version.PROPERTY_TAG_SET_MAP_SUPPORT)
        {
            (tagData.InnerType, tagData.ValueType) = Ar.Game switch
            {
                GAME_DaysGone => DaysGoneProperties.GetMapPropertyTypes(tagData.Name),
                GAME_StateOfDecay2 => SOD2Properties.GetMapPropertyTypes(tagData.Name),
                GAME_WeHappyFew => tagData.Name switch
                {
                    "PointMap" or "JunctionMap" or "RoadMap" => ("IntProperty", "StructProperty"),
                    "States" => ("NameProperty", "StructProperty"),
                    _ => (null, null)
                },
                _ => (null, null)
            };
        }

        if (tagData.InnerType == null || tagData.ValueType == null)
            throw new ParserException(Ar, "Can't serialize UScriptMap without key or value type");

        if (!Ar.HasUnversionedProperties && tagData.Name is not null && Ar.Versions.MapStructTypes.TryGetValue(tagData.Name, out var mapStructTypes))
        {
            if (!string.IsNullOrEmpty(mapStructTypes.Key)) tagData.InnerTypeData = new FPropertyTagData(mapStructTypes.Key);
            if (!string.IsNullOrEmpty(mapStructTypes.Value)) tagData.ValueTypeData = new FPropertyTagData(mapStructTypes.Value);
        }

        if (readType != ReadType.RAW)
        {
            var numKeysToRemove = Ar.Read<int>();
            for (var i = 0; i < numKeysToRemove; i++)
            {
                // E-Day: see mapKeyAsIndexOnly below — remove keys follow the same 4B-index format.
                if (Ar.Game == EGame.GAME_GearsofWarEDay && tagData.InnerType == "NameProperty" && tagData.ValueType == "ObjectProperty")
                    FPropertyTagType.ReadPropertyTagType(Ar, "IntProperty", null, ReadType.MAP);
                else
                    FPropertyTagType.ReadPropertyTagType(Ar, tagData.InnerType, tagData.InnerTypeData, ReadType.MAP);
            }
        }

        if (Ar.Game is GAME_AshesOfCreation && Ar is FAoCDBCReader) Ar.Position += 4;

        var type = readType == ReadType.RAW ? ReadType.RAW : ReadType.MAP;
        var numEntries = Ar.Read<int>();
        // A misaligned read can yield a garbage huge/negative count; new Dictionary(count)
        // would then allocate gigabytes and trigger an OOM-kill. Cap it and bail out cleanly.
        if (numEntries < 0 || numEntries > 1_000_000)
            throw new ParserException(Ar, $"UScriptMap has implausible entry count {numEntries}; likely a misaligned read. Skipping.");
        Properties = new Dictionary<FPropertyTagType, FPropertyTagType?>(numEntries);
        // GoW E-Day (UE5.5 cooked): Map<FName, Object> keys are serialized as the 4-byte name
        // INDEX only — no FNameNumber — unlike Set elements which still use full 8-byte FNames.
        // Reading the documented 8-byte FName desyncs every following field by 4 bytes
        // (proved on Hero_*Hair_GP01: true map size 16B = [numToRemove][num][key idx 4B][val obj 4B],
        // tail bytes realign exactly with the working Body asset's bool region).
        var mapKeyAsIndexOnly = Ar.Game == EGame.GAME_GearsofWarEDay
            && tagData.InnerType == "NameProperty" && tagData.ValueType == "ObjectProperty";

        for (var i = 0; i < numEntries; i++)
        {
            var isReadingValue = false;
            try
            {
                FPropertyTagType? key;
                if (mapKeyAsIndexOnly)
                {
                    key = FPropertyTagType.ReadPropertyTagType(Ar, "IntProperty", null, type);
                }
                else
                {
                    key = FPropertyTagType.ReadPropertyTagType(Ar, tagData.InnerType, tagData.InnerTypeData, type);
                }
                isReadingValue = true;
                var value = FPropertyTagType.ReadPropertyTagType(Ar, tagData.ValueType, tagData.ValueTypeData, type);
                Properties[key ?? new StrProperty($"UNK_Entry_{i}")] = value;
            }
            catch (Exception e)
            {
                 throw new ParserException(Ar, $"Failed to read {(isReadingValue ? "value" : "key")} for index {i} in map", e);
            }
        }
    }
}
