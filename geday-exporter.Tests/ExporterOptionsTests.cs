using GedayExporter.Cli;
using Xunit;

namespace GedayExporter.Tests;

public class ExporterOptionsTests
{
    private static ExporterOptions Parse(params string[] args) => ExporterOptions.Parse(args);

    [Fact]
    public void Defaults_to_maps_and_audio()
    {
        var o = Parse("--game", "x");
        Assert.Equal(new[] { "maps", "audio" }, o.Categories);
        Assert.Equal("x", o.GameDir);
        Assert.Equal(192, o.ThumbSize);
    }

    [Theory]
    [InlineData("--game")]
    [InlineData("--out")]
    [InlineData("--mappings")]
    [InlineData("--filter")]
    [InlineData("--thumb-size")]
    public void Option_without_value_is_a_usage_error(string option)
    {
        var ex = Assert.Throws<UsageException>(() => Parse(option));
        Assert.Contains("needs a value", ex.Message);
    }

    [Fact]
    public void Option_followed_by_another_option_is_missing_its_value()
    {
        var ex = Assert.Throws<UsageException>(() => Parse("--game", "--out", "x"));
        Assert.Contains("--game needs a value", ex.Message);
    }

    [Fact]
    public void Unknown_option_is_rejected()
    {
        var ex = Assert.Throws<UsageException>(() => Parse("--game", "x", "--textrues"));
        Assert.Contains("unknown option", ex.Message);
    }

    [Fact]
    public void Unknown_bare_category_is_rejected()
    {
        var ex = Assert.Throws<UsageException>(() => Parse("--game", "x", "textrues"));
        Assert.Contains("unknown category", ex.Message);
    }

    [Fact]
    public void Bare_category_names_work_case_insensitively()
    {
        Assert.Equal(new[] { "meshes" }, Parse("--game", "x", "Meshes").Categories);
    }

    [Fact]
    public void Flag_categories_are_lower_cased()
    {
        // "--Textures" used to be stored as "Textures" and then never matched "textures".
        Assert.Equal(new[] { "textures" }, Parse("--game", "x", "--Textures").Categories);
    }

    [Fact]
    public void All_expands_to_every_category()
    {
        Assert.Equal(new[] { "images", "textures", "meshes", "animations", "maps", "audio", "raw", "text" },
            Parse("--game", "x", "--all").Categories);
    }

    [Fact]
    public void All_combined_with_another_category_still_means_everything()
    {
        Assert.Equal(8, Parse("--game", "x", "--audio", "--all").Categories.Count);
    }

    [Theory]
    [InlineData("--animations")]
    [InlineData("--anims")]
    [InlineData("--animation")]
    [InlineData("animations")]
    public void Animations_category_is_recognized(string arg)
    {
        Assert.Contains("animations", Parse("--game", "x", arg).Categories);
    }

    [Fact]
    public void Anim_format_defaults_to_ueformat()
    {
        Assert.Equal("ueformat", Parse("--game", "x", "--animations").AnimFormat);
    }

    [Theory]
    [InlineData("actorx", "actorx")]
    [InlineData("psa", "actorx")]
    [InlineData("ueformat", "ueformat")]
    [InlineData("ueanim", "ueformat")]
    public void Anim_format_is_normalized(string given, string expected)
    {
        Assert.Equal(expected, Parse("--game", "x", "--anim-format", given).AnimFormat);
    }

    [Fact]
    public void Bad_anim_format_is_a_usage_error()
    {
        var ex = Assert.Throws<UsageException>(() => Parse("--game", "x", "--anim-format", "fbx"));
        Assert.Contains("--anim-format", ex.Message);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("8")]
    [InlineData("100000")]
    public void Thumb_size_out_of_range_is_rejected(string value)
    {
        Assert.Throws<UsageException>(() => Parse("--game", "x", "--thumb-size", value));
    }

    [Fact]
    public void Thumb_size_is_parsed()
    {
        Assert.Equal(256, Parse("--game", "x", "--thumb-size", "256").ThumbSize);
    }

    [Fact]
    public void Help_stops_parsing_before_later_mistakes()
    {
        var o = Parse("--help", "--this-would-be-an-error");
        Assert.True(o.ShowHelp);
    }

    [Fact]
    public void List_files_without_prefix_means_everything()
    {
        Assert.Equal("", Parse("--game", "x", "--list-files").ListFilesPrefix);
        Assert.Equal("", Parse("--game", "x", "--list-files", "--validate").ListFilesPrefix);
    }

    [Fact]
    public void List_files_prefix_and_filters_are_lower_cased()
    {
        var o = Parse("--game", "x", "--list-files", "Characters/Hero", "--filter", "T_Rock");
        Assert.Equal("characters/hero", o.ListFilesPrefix);
        Assert.Equal(new[] { "t_rock" }, o.Filters);
    }

    [Theory]
    [InlineData("--validate", true, false)]
    [InlineData("--list-dirs", true, false)]
    [InlineData("--list-files", true, false)]
    [InlineData("--thumbs", false, false)]
    [InlineData("--textures", false, true)]
    public void Only_real_exports_write_a_log_file(string flag, bool readOnly, bool writesLog)
    {
        var o = Parse("--game", "x", flag);
        Assert.Equal(readOnly, o.ReadOnlyMode);
        Assert.Equal(writesLog, o.WriteLogFile);
    }

    [Fact]
    public void Images_only_is_detected()
    {
        Assert.True(Parse("--game", "x", "--images").ImagesOnly);
        Assert.False(Parse("--game", "x", "--images", "--meshes").ImagesOnly);
    }

    [Fact]
    public void Text_does_not_break_images_only()
    {
        Assert.True(Parse("--game", "x", "--images", "--text").ImagesOnly);
        Assert.False(Parse("--game", "x", "--text").ImagesOnly);
    }

    [Fact]
    public void Diff_takes_two_files_and_needs_no_game()
    {
        var a = Path.GetTempFileName();
        var b = Path.GetTempFileName();
        var o = Parse("--diff", a, b);
        Assert.True(o.IsDiff);
        o.Validate(Path.GetTempPath()); // no --game, no exception
        Assert.Equal(b, o.DiffNew);
    }

    [Fact]
    public void Diff_with_one_file_is_a_usage_error()
    {
        var ex = Assert.Throws<UsageException>(() => Parse("--diff", "old.gedaysnap"));
        Assert.Contains("two snapshot files", ex.Message);
    }

    [Fact]
    public void Snapshot_mode_writes_no_log_or_output_folder()
    {
        var o = Parse("--game", "x", "--snapshot", "s.gedaysnap");
        Assert.True(o.ReadOnlyMode);
        Assert.False(o.WriteLogFile);
    }

    [Fact]
    public void Changed_since_snapshot_must_exist()
    {
        var o = Parse("--game", Path.GetTempPath(), "--changed-since", Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid()));
        Assert.Throws<UsageException>(() => o.Validate(Path.GetTempPath()));
    }

    [Fact]
    public void Languages_are_collected()
    {
        Assert.Equal(new[] { "en", "fr" }, Parse("--game", "x", "--text", "--lang", "en", "--lang", "fr").Languages);
    }

    // ---- Validate (touches the file system)

    [Fact]
    public void Game_folder_is_required()
    {
        var o = Parse("--textures");
        var ex = Assert.Throws<UsageException>(() => o.Validate(Path.GetTempPath()));
        Assert.Contains("--game", ex.Message);
    }

    [Fact]
    public void Missing_game_folder_is_a_usage_error()
    {
        var o = Parse("--game", Path.Combine(Path.GetTempPath(), "geday-does-not-exist-" + Guid.NewGuid()));
        Assert.Throws<UsageException>(() => o.Validate(Path.GetTempPath()));
    }

    [Fact]
    public void Missing_mod_folder_is_a_usage_error()
    {
        var o = Parse("--game", Path.GetTempPath(), "--mod", Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid()));
        Assert.Throws<UsageException>(() => o.Validate(Path.GetTempPath()));
    }

    [Fact]
    public void Thumbs_require_an_output_folder()
    {
        var o = Parse("--game", Path.GetTempPath(), "--thumbs");
        Assert.Throws<UsageException>(() => o.Validate(Path.GetTempPath()));
    }

    [Fact]
    public void Output_defaults_to_export_under_the_current_directory()
    {
        var o = Parse("--game", Path.GetTempPath());
        var cwd = Path.Combine(Path.GetTempPath(), "cwd");
        o.Validate(cwd);
        Assert.Equal(Path.Combine(cwd, "export"), o.OutDir);
    }

    [Fact]
    public void Explicit_output_is_kept()
    {
        var o = Parse("--game", Path.GetTempPath(), "--out", "somewhere");
        o.Validate(Path.GetTempPath());
        Assert.Equal("somewhere", o.OutDir);
    }

    [Fact]
    public void Mesh_texture_and_audio_name_defaults()
    {
        var o = Parse("--game", "x");
        Assert.True(o.EmbedMeshTextures);
        Assert.Equal(2048, o.MeshTextureSize);
        Assert.True(o.AudioNames);
    }

    [Fact]
    public void Mesh_texture_options_parse()
    {
        var o = Parse("--game", "x", "--mesh-textures", "none", "--mesh-texture-size", "0", "--no-audio-names");
        Assert.False(o.EmbedMeshTextures);
        Assert.Equal(0, o.MeshTextureSize);
        Assert.False(o.AudioNames);
    }

    [Theory]
    [InlineData("--mesh-textures", "maybe")]
    [InlineData("--mesh-texture-size", "12")]
    [InlineData("--mesh-texture-size", "big")]
    public void Bad_mesh_texture_values_are_usage_errors(string option, string value)
    {
        Assert.Throws<UsageException>(() => Parse("--game", "x", option, value));
    }
    [Fact]
    public void Nanite_mode_defaults_to_only_and_parses_values()
    {
        Assert.Equal("only", Parse("--game", "x").NaniteMode);
        Assert.Equal("off", Parse("--game", "x", "--nanite", "off").NaniteMode);
        Assert.Equal("only", Parse("--game", "x", "--nanite", "only").NaniteMode);
        Assert.Equal("first", Parse("--game", "x", "--nanite", "FIRST").NaniteMode);
        Assert.Equal("last", Parse("--game", "x", "--nanite", "last").NaniteMode);
    }

    [Theory]
    [InlineData("--nanite", "nah")]
    public void Bad_nanite_value_is_a_usage_error(string option, string value)
    {
        Assert.Throws<UsageException>(() => Parse("--game", "x", option, value));
    }
}