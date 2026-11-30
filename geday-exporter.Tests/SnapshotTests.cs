using Geday.Shared;
using Xunit;

namespace GedayExporter.Tests;

public class SnapshotTests
{
    private static BuildSnapshot Snap(string build, params (string Path, long Size, string Hash)[] files)
    {
        var s = new BuildSnapshot { Build = build, Source = "C:/Game/Paks", CreatedUtc = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc) };
        foreach (var f in files) s.Add(f.Path, f.Size, f.Hash);
        return s;
    }

    private static BuildSnapshot RoundTrip(BuildSnapshot s, bool headerOnly = false)
    {
        using var ms = new MemoryStream();
        s.Write(ms);
        ms.Position = 0;
        return BuildSnapshot.Read(ms, headerOnly);
    }

    [Fact]
    public void Round_trips_header_and_rows()
    {
        var s = RoundTrip(Snap("26628437", ("A/b/T_X.uasset", 100, "ABC"), ("A/b/T_X.ubulk", 5000, ""), ("Dir with space/ü.uasset", 7, "def")));
        Assert.Equal("26628437", s.Build);
        Assert.Equal("C:/Game/Paks", s.Source);
        Assert.Equal(new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc), s.CreatedUtc);
        Assert.Equal(3, s.Files.Count);
        Assert.Equal(new SnapshotEntry(5000, ""), s.Files["a/B/t_x.UBULK"]); // lookups ignore case
        Assert.Equal(new SnapshotEntry(7, "def"), s.Files["Dir with space/ü.uasset"]);
    }

    [Fact]
    public void Header_only_read_skips_rows_but_knows_the_count()
    {
        var s = RoundTrip(Snap("1", ("a.uasset", 1, "x"), ("b.uasset", 2, "y")), headerOnly: true);
        Assert.Equal("1", s.Build);
        Assert.Equal(2, s.FileCount);
        Assert.Equal(0, s.Files.Count);
    }

    [Fact]
    public void Garbage_is_rejected_with_a_clear_error()
    {
        using var ms = new MemoryStream();
        using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
        using (var w = new StreamWriter(gz)) w.Write("hello\nworld\n");
        ms.Position = 0;
        Assert.Throws<InvalidDataException>(() => BuildSnapshot.Read(ms));
    }

    [Fact]
    public void Paths_with_tabs_are_refused() =>
        Assert.Throws<ArgumentException>(() => new BuildSnapshot().Add("a\tb", 1, ""));

    [Fact]
    public void Diff_finds_added_changed_and_removed()
    {
        var old = Snap("1", ("Weapons/G.uasset", 10, "h1"), ("Weapons/G.ubulk", 900, "b1"), ("Maps/Old.umap", 5, "m"), ("UI/Same.uasset", 3, "s"));
        var now = Snap("2", ("Weapons/G.uasset", 10, "h1"), ("Weapons/G.ubulk", 900, "b2"), ("UI/Same.uasset", 3, "S"), ("Chars/New.uasset", 8, "n"));
        var d = SnapshotDiff.Compare(old, now);
        Assert.Equal(1, d.Added);
        Assert.Equal(1, d.Changed);   // only the ubulk; "s" vs "S" is the same hash in another case
        Assert.Equal(1, d.Removed);
        Assert.Equal(new[] { "Chars/New.uasset", "Maps/Old.umap", "Weapons/G.ubulk" }, d.Changes.Select(c => c.Path));
    }

    [Fact]
    public void Without_hashes_size_decides()
    {
        Assert.True(SnapshotDiff.Differs(new(1, ""), new(2, "")));
        Assert.False(SnapshotDiff.Differs(new(1, ""), new(1, "abc")));
        Assert.True(SnapshotDiff.Differs(new(1, "a"), new(1, "b")));
    }

    [Fact]
    public void Changed_payload_re_exports_its_package()
    {
        var old = Snap("1", ("W/T_Gun.uasset", 1, "a"), ("W/T_Gun.ubulk", 2, "b"));
        var now = Snap("2", ("W/T_Gun.uasset", 1, "a"), ("W/T_Gun.ubulk", 2, "c"), ("W/New.uasset", 1, "n"));
        var keys = SnapshotDiff.Compare(old, now).PackagesToExport();
        Assert.True(keys.Contains("w/t_gun"));
        Assert.True(keys.Contains("W/New"));
        Assert.Equal(2, keys.Count);
    }

    [Theory]
    [InlineData("a/b/c.uasset", "a/b/c")]
    [InlineData("a/b.d/c", "a/b.d/c")]
    [InlineData("a/b/c.o.uasset", "a/b/c.o")]
    public void Path_without_extension(string path, string expected) =>
        Assert.Equal(expected, SnapshotDiff.PathWithoutExtension(path));

    [Fact]
    public void Summarises_by_folder()
    {
        var old = Snap("1");
        var now = Snap("2", ("Game/Content/Weapons/a.uasset", 1, "x"), ("Game/Content/Weapons/b.uasset", 1, "x"), ("Game/Content/Maps/m.umap", 1, "x"), ("top.txt", 1, "x"));
        var groups = SnapshotDiff.Compare(old, now).ByFolder(3);
        Assert.Equal("Game/Content/Weapons", groups[0].Folder);
        Assert.Equal(2, groups[0].Added);
        Assert.True(groups.Any(g => g.Folder == "(root)"));
    }

    [Fact]
    public void Csv_report_escapes_commas_and_quotes()
    {
        var d = SnapshotDiff.Compare(Snap("1"), Snap("2", ("a,b/\"q\".uasset", 4, "x")));
        var w = new StringWriter();
        d.WriteCsv(w, Snap("1"), Snap("2"));
        Assert.Contains("Added,\"a,b/\"\"q\"\".uasset\",,4", w.ToString());
    }
}
