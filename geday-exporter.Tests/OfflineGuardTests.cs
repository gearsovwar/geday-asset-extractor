using System;
using System.IO;
using System.Linq;
using Xunit;

namespace gday_exporter.Tests;

/// <summary>
/// The shipped tool must be fully offline: the vendored CUE4Parse normally carries
/// GitHub-URL download fallbacks (oodle/zlib-ng/unluac) and an opt-in chunkio HTTP
/// downloader. Our fork hard-disables the fallbacks; this test fails the build if a
/// live HTTP call ever reappears outside the two documented opt-in surfaces.
/// </summary>
public class OfflineGuardTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "CUE4Parse-src")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("CUE4Parse-src not found above the test assembly");
    }

    // IoChunkToc's downloader is only constructed when options.DownloaderClient is
    // supplied (remote chunkio mode). Our mounting code never supplies one.
    private static readonly string[] AllowedHttpCallFiles = { "IoChunkToc.cs" };

    [Fact]
    public void No_live_http_download_fallbacks_in_the_fork()
    {
        var root = Path.Combine(FindRepoRoot(), "CUE4Parse-src", "CUE4Parse");
        var offenders = Directory
            .EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains(".GetAsync(")
                        && !File.ReadAllText(f).Contains("Offline-hardened"))
            .Where(f => !AllowedHttpCallFiles.Contains(Path.GetFileName(f)))
            .Select(Path.GetFileName)
            .ToArray();

        Assert.True(offenders.Length == 0,
            "HTTP call sites without an offline-guard found in: " + string.Join(", ", offenders));
    }
}
