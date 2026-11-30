using Geday.Shared;
using Xunit;

namespace GedayExporter.Tests;

/// <summary>
/// The GUI looks thumbnails up by these names, so they must stay byte-for-byte stable
/// across releases (or every user's cache silently misses). Known vectors pin them.
/// </summary>
public class ThumbNamingTests
{
    [Theory]
    [InlineData("FairlightConcept/Content/Weapons/COG/T_Rock.Cliff_D.uasset", "T_Rock_Cliff_D_d6aefd8f")]
    [InlineData("Interface/Art/Emblems/T_UI_Emblem_Character.uasset", "T_UI_Emblem_Character_4ecd3bfe")]
    public void Known_vectors(string pakPath, string expected) =>
        Assert.Equal(expected, ThumbNaming.ThumbName(pakPath));

    [Fact]
    public void Hash_ignores_case_of_the_pak_path() =>
        Assert.Equal(ThumbNaming.ThumbName("A/B/T_X.uasset"), ThumbNaming.ThumbName("a/b/T_X.uasset"));

    [Fact]
    public void Long_names_are_cut_to_48_characters_plus_hash()
    {
        var name = ThumbNaming.ThumbName("Dir/" + new string('A', 80) + ".uasset");
        Assert.Equal(48 + 1 + 8, name.Length);
    }
}
