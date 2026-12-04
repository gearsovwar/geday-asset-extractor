using GedayExporter.Audio;
using Newtonsoft.Json.Linq;
using Xunit;

namespace gday_exporter.Tests;

public class DialogCharactersTests
{
    [Theory]
    [InlineData("x/BBDA_PLT_ES_Baird.uasset", true, "Baird")]
    [InlineData("x/BBDA_PLT_ES_AmbientPA_Full3D.uasset", true, "AmbientPA_Full3D")]
    [InlineData("x/BBDA_PLT_ES_CarmineDredgedCorpse.uasset", true, "CarmineDredgedCorpse")]
    [InlineData("x/BBDA_PLT_Walla_Boss.uasset", false, "")]
    [InlineData("x/SomeRandomAsset.uasset", false, "")]
    public void Palette_names_parse_to_characters(string path, bool ok, string expected)
    {
        Assert.Equal(ok, DialogCharacters.TryParseCharacter(path, out var c));
        Assert.Equal(expected, c);
    }

    [Fact]
    public void Media_ids_extract_from_serialized_refs()
    {
        const string s = """
            "ObjectPath": "/Game/WwiseAudio/Media/38/9c/949813008.0"
            "ObjectPath": "/Game/WwiseAudio/Media/0d/00/1A2B3C4D5E6F7A8B.0"
            "ObjectPath": "/Game/Fairlight/Audio/Events/Other.1"
            """;
        var ids = DialogCharacters.ExtractMediaIds(s).ToList();
        Assert.Contains(949813008u, ids);
        Assert.Single(ids); // non-media paths ignored
    }

    [Fact]
    public void Build_target_is_sanitized_and_under_root()
    {
        var full = DialogCharacters.BuildTarget("/out/AudioByCharacter",
            new DialogCharacters.Assignment("Baird/../../x", "CombatChatter", "Enemy", "/Game/E.0", 42u),
            "Chatter Line?<>|", ".wav");
        Assert.StartsWith(Path.GetFullPath("/out/AudioByCharacter"), full);
        Assert.DoesNotContain("..", full);
        Assert.EndsWith(".wav", full);
        Assert.Contains("42_", Path.GetFileName(full));
    }

    [Fact]
    public void Object_reference_walker_finds_nested_pairs()
    {
        var j = JObject.Parse("""
        {"Properties": {"Value": {"Event":
            {"ObjectName": "TCWwiseByRoleEvent'Play_ES_Chatter_Baird_ByRole'",
             "ObjectPath": "/Game/Fairlight/Audio/ByRoleEvents/Play_ES_Chatter_Baird_ByRole.0"}},
          "Unrelated": {"NotARef": 1}}}
        """);
        var refs = DialogCharacters.EnumerateObjectReferences(j).ToList();
        Assert.Single(refs);
        Assert.Equal("TCWwiseByRoleEvent", refs[0].Name);
        Assert.Equal("/Game/Fairlight/Audio/ByRoleEvents/Play_ES_Chatter_Baird_ByRole.0", refs[0].Path);
    }
}
