using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Geday.Shared;

/// <summary>
/// Thumbnail cache file names. Compiled into BOTH geday-exporter (writes the files) and
/// geday-gui (looks them up), so the two can never drift apart and silently miss the cache.
/// </summary>
internal static class ThumbNaming
{
    /// <summary>Stable, filesystem-safe key for a pak path: readable head of the file name
    /// (max 48 chars) + the first 8 hex chars of SHA1(lower-cased pak path).</summary>
    public static string ThumbName(string pakPath)
    {
        var head = Path.GetFileNameWithoutExtension(pakPath);
        var bad = Path.GetInvalidFileNameChars();
        var chars = head.Select(c => bad.Contains(c) || c == '.' ? '_' : c).ToArray();
        var full = new string(chars);
        var cut = full.Length > 48 ? full[..48] : full;
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(pakPath.ToLowerInvariant()));
        return cut + "_" + Convert.ToHexString(hash, 0, 4).ToLowerInvariant();
    }
}
