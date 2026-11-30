using GedayExporter.Audio;
using Xunit;

namespace GedayExporter.Tests;

public class AudioNamingTests
{
    private const string Events = "Game/Content/WwiseAudio/Events/";

    [Theory]
    [InlineData(Events + "Weapons/Play_Gnasher_Fire_PLYR.uasset", "Weapons/Play_Gnasher_Fire_PLYR")]
    [InlineData(Events + "Play_Root.uasset", "Play_Root")]
    [InlineData("Game/Content/Elsewhere/Play_Odd.uasset", "Play_Odd")]
    public void Event_relative_name(string path, string expected)
    {
        Assert.Equal(expected, AudioNaming.EventRelativeName(path));
    }

    [Fact]
    public void Media_id_comes_from_the_file_name()
    {
        Assert.True(AudioNaming.TryParseMediaId("Game/Content/WwiseAudio/Media/12/123456789.ubulk", out var id));
        Assert.Equal(123456789u, id);
        Assert.False(AudioNaming.TryParseMediaId("Game/Content/WwiseAudio/Media/Init.ubulk", out _));
    }

    [Fact]
    public void Single_media_event_gets_the_bare_name_and_source_extension()
    {
        var plan = AudioNaming.Plan(
            new[] { new AudioNaming.EventMedia(Events + "W/Play_A.uasset", new uint[] { 5 }) },
            new Dictionary<uint, string> { [5] = "/out/Media/5.wav" });
        var e = Assert.Single(plan);
        Assert.Equal("W/Play_A.wav", e.RelativeTarget);
        Assert.Equal("/out/Media/5.wav", e.Source);
    }

    [Fact]
    public void Multi_media_event_is_numbered_in_id_order_and_missing_media_is_listed()
    {
        var plan = AudioNaming.Plan(
            new[] { new AudioNaming.EventMedia(Events + "Play_B.uasset", new uint[] { 9, 3, 9, 7 }) },
            new Dictionary<uint, string> { [9] = "9.wav", [3] = "3.ogg" });
        Assert.Equal(3, plan.Count);
        Assert.Equal("Play_B_01.ogg", plan[0].RelativeTarget);
        Assert.Equal(3u, plan[0].MediaId);
        Assert.Equal("Play_B_02.wav", plan[1].RelativeTarget);
        Assert.Null(plan[2].Source);
        Assert.Equal(7u, plan[2].MediaId);
    }

    [Fact]
    public void Shared_media_appears_under_every_event()
    {
        var plan = AudioNaming.Plan(
            new[]
            {
                new AudioNaming.EventMedia(Events + "Play_X_PLYR.uasset", new uint[] { 1 }),
                new AudioNaming.EventMedia(Events + "Play_X_SQUD.uasset", new uint[] { 1 }),
            },
            new Dictionary<uint, string> { [1] = "1.wav" });
        Assert.Equal(new[] { "Play_X_PLYR.wav", "Play_X_SQUD.wav" }, plan.Select(p => p.RelativeTarget));
    }
    [Fact]
    public void Media_name_sanitize_strips_unsafe_characters()
    {
        Assert.Equal("EFF_Charlie2_MantleOver_Injured_09", AudioNaming.Sanitize("EFF_Charlie2_MantleOver_Injured_09"));
        Assert.DoesNotContain('/', AudioNaming.Sanitize("a/b\\c"));
        Assert.Equal("_", AudioNaming.Sanitize("  "));
        Assert.Equal(new string('x', 200), AudioNaming.Sanitize(new string('x', 500)));
    }
}
