using Xunit;

namespace GedayExporter.Tests;

public class PathSafetyTests
{
    private static readonly string Root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "geday-out"));

    [Fact]
    public void Root_itself_is_under_root() => Assert.True(PathSafety.IsUnder(Root, Root));

    [Fact]
    public void Child_is_under_root() =>
        Assert.True(PathSafety.IsUnder(Path.Combine(Root, "Weapons", "COG"), Root));

    [Fact]
    public void Trailing_separator_on_root_is_ignored() =>
        Assert.True(PathSafety.IsUnder(Path.Combine(Root, "a"), Root + Path.DirectorySeparatorChar));

    [Fact]
    public void Sibling_with_same_prefix_is_not_under_root() =>
        Assert.False(PathSafety.IsUnder(Root + "2", Root));

    [Fact]
    public void Traversal_out_of_root_is_caught()
    {
        // What DecodeWwiseMedia sees for a container path like "../../evil/x.ubulk".
        var resolved = Path.GetFullPath(Path.Combine(Root, "..", "..", "evil"));
        Assert.False(PathSafety.IsUnder(resolved, Root));
    }
}
