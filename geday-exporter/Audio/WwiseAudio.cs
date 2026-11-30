namespace GedayExporter.Audio;

/// <summary>Wwise media (.ubulk) → .wem → playable .wav via vgmstream-cli.</summary>
internal static class WwiseAudio
{
    /// <summary>
    /// Locates vgmstream-cli: next to the executable, then the GEDAY_VGMSTREAM env var,
    /// then PATH. Returns null when no converter is available.
    /// </summary>
    private static string? FindVgmstream()
    {
        var name = OperatingSystem.IsWindows() ? "vgmstream-cli.exe" : "vgmstream-cli";
        foreach (var rel in new[] { name, Path.Combine("vgmstream", name) })
        {
            var local = Path.Combine(AppContext.BaseDirectory, rel);
            if (File.Exists(local)) return local;
        }

        var env = Environment.GetEnvironmentVariable("GEDAY_VGMSTREAM");
        if (!string.IsNullOrWhiteSpace(env))
        {
            if (File.Exists(env)) return env;
            var envFile = Path.Combine(env, name);
            if (File.Exists(envFile)) return envFile;
        }

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Converts Wwise Media .ubulk files into playable .wav files. The .ubulk payload is
    /// Wwise Custom-Vorbis "wem" data, which vgmstream decodes losslessly-ish. Writes the
    /// .wem alongside and removes it once the .wav exists; if no converter is found the
    /// .wem is kept (still playable with foobar2000/vgmstream-based tools).
    /// </summary>
    /// <summary>Counts, plus game path → the file written for it (.wav, .ogg or .wem).</summary>
    public sealed record DecodeResult(int Ok, int Failed, IReadOnlyDictionary<string, string> Outputs);

    public static async Task<DecodeResult> DecodeWwiseMediaAsync(
        List<GameFile> files, string outDir, CancellationToken ct)
    {
        var vgm = FindVgmstream();
        Log.Information("Wwise audio: {Count} media files ({Tool})",
            files.Count, vgm ?? "vgmstream not found — exporting .wem only");

        // vgmstream startup is the dominant cost, not CPU: keep modest parallelism.
        var concurrency = Math.Max(1, Environment.ProcessorCount / 2);
        using var sem = new SemaphoreSlim(concurrency);
        int done = 0, ok = 0, failed = 0;
        var step = Math.Max(1, files.Count / 100); // ~100 progress lines total

        var outRoot = Path.GetFullPath(outDir);
        var outputs = new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await Task.WhenAll(files.Select(async f =>
        {
            var rel = f.Path.Replace('/', Path.DirectorySeparatorChar);
            var dir = Path.GetFullPath(Path.GetDirectoryName(rel) is { Length: > 0 } d
                ? Path.Combine(outRoot, d)
                : outRoot);
            // Container paths come from game (or --mod) files: never let a crafted "../"
            // path write outside the chosen output folder.
            if (!PathSafety.IsUnder(dir, outRoot))
            {
                Interlocked.Increment(ref failed);
                Interlocked.Increment(ref done);
                Log.Warning("Skipped {Path}: resolves outside the output folder", f.Path);
                return;
            }
            var baseName = Path.GetFileNameWithoutExtension(rel);
            var wemPath = Path.Combine(dir, baseName + ".wem");
            var wavPath = Path.Combine(dir, baseName + ".wav");

            await sem.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (File.Exists(wavPath) && new FileInfo(wavPath).Length > 0 &&
                    !IsWwiseWemAsWav(wavPath))
                {
                    Interlocked.Increment(ref ok); // resume: already converted
                }
                else if (File.Exists(wemPath) && vgm is null &&
                         new FileInfo(wemPath).Length > 0)
                {
                    Interlocked.Increment(ref ok); // resume: already dumped as .wem
                }
                else
                {
                    var bytes = f.SafeRead();
                    if (bytes is null || bytes.Length < 12)
                        throw new IOException("empty ubulk payload");
                    Directory.CreateDirectory(dir);
                    var head = (ReadOnlySpan<byte>)bytes;

                    if (head.Slice(0, 4).SequenceEqual("RIFF"u8) ||
                        head.Slice(0, 4).SequenceEqual("RIFX"u8))
                    {
                        // Two different animals wear a RIFF/WAVE hat: genuine PCM/float
                        // WAV (fmt tag 1/3/7/FFFE) — which passes through untouched — and
                        // Wwise Custom-Vorbis .wem, whose fmt tag is 0xFFFF. The latter is
                        // a compressed stream; writing it straight to .wav was the bug
                        // behind the unplayable "wavs". Those must go through vgmstream.
                        if (head.Slice(8, 4).SequenceEqual("WAVE"u8) &&
                            !(head.Length > 22 && head[20] == 0xff && head[21] == 0xff))
                        {
                            File.WriteAllBytes(wavPath, bytes);
                            Interlocked.Increment(ref ok);
                        }
                        else
                        {
                            File.WriteAllBytes(wemPath, TrimTrailingGarbage(bytes));
                            if (vgm is null)
                            {
                                Interlocked.Increment(ref ok);
                            }
                            else if (head.Slice(8, 4).SequenceEqual("WAVE"u8))
                            {
                                await ConvertWemViaVgm(vgm, wemPath, wavPath, f.Path, ct)
                                    .ConfigureAwait(false);
                                Interlocked.Increment(ref ok);
                            }
                            else
                            {
                                throw new IOException($"unsupported RIFF wwise container in {f.Path}");
                            }
                        }
                    }
                    else if (head.Slice(0, 4).SequenceEqual("OggS"u8))
                    {
                        File.WriteAllBytes(Path.Combine(dir, baseName + ".ogg"), bytes);
                        Interlocked.Increment(ref ok);
                    }
                    else
                    {
                        File.WriteAllBytes(wemPath, bytes);
                        if (vgm is null)
                        {
                            Interlocked.Increment(ref ok);
                        }
                        else
                        {
                            await ConvertWemViaVgm(vgm, wemPath, wavPath, f.Path, ct)
                                .ConfigureAwait(false);
                            Interlocked.Increment(ref ok);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Interlocked.Increment(ref failed);
                Log.Debug("Audio skip {Path}: {Msg}", f.Path, ex.Message);
            }
            finally
            {
                foreach (var candidate in new[] { wavPath, Path.Combine(dir, baseName + ".ogg"), wemPath })
                {
                    if (File.Exists(candidate))
                    {
                        outputs[f.Path] = candidate;
                        break;
                    }
                }
                var n = Interlocked.Increment(ref done);
                if (n % step == 0 || n == files.Count)
                    Log.Information("Audio progress: {Done}/{Total} ({Pct:F1}%)",
                        n, files.Count, 100.0 * n / files.Count);
                sem.Release();
            }
        }));

        Log.Information("Audio done: {Ok} converted, {Failed} failed", ok, failed);
        return new DecodeResult(ok, failed, outputs);
    }

    /// <summary>
    /// IoStore sometimes appends unrelated bytes after an otherwise valid RIFF stream
    /// (block coalescing leftovers). vgmstream refuses such files as "broken .wem (bad
    /// extract?)". When valid chunks stop short of the end of the payload, trim to the
    /// last complete chunk and fix the RIFF size field; files that fit their chunks are
    /// returned untouched.
    /// </summary>
    internal static byte[] TrimTrailingGarbage(byte[] bytes)
    {
        if (bytes.Length < 16) return bytes;
        var isRifx = bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'X';
        if (!((bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F') || isRifx))
            return bytes;

        // IoStore pads the container to block boundaries, so the payload can be LONGER
        // than the RIFF stream it holds. vgmstream accepts trailing padding but not
        // trailing garbage: the RIFF size field says where the stream really ends.
        long declared = 8 + (isRifx
            ? (uint)((bytes[4] << 24) | (bytes[5] << 16) | (bytes[6] << 8) | bytes[7])
            : BitConverter.ToUInt32(bytes, 4));

        if (declared > bytes.Length)
        {
            // The header lies upward (coalesced-block leftovers after the stream). Fall
            // back to walking valid chunks and cut where a real chunk stops short.
            declared = 12;
            for (var p = 12L; p + 8 <= bytes.Length; p = declared)
            {
                var tagOk = true;
                for (var i = 0; i < 4; i++)
                {
                    var c = bytes[p + i];
                    if (c is not ((>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z')
                            or (>= (byte)'0' and <= (byte)'9') or (byte)' '))
                    { tagOk = false; break; }
                }
                if (!tagOk) break;

                var size = isRifx
                    ? (uint)((bytes[p + 4] << 24) | (bytes[p + 5] << 16) | (bytes[p + 6] << 8) | bytes[p + 7])
                    : BitConverter.ToUInt32(bytes, (int)p + 4);
                var next = p + 8 + (long)size + (size & 1);
                if (next > bytes.Length) break;
                declared = next;
            }
        }

        if (declared >= bytes.Length || declared <= 12) return bytes;
        return bytes[..(int)declared]; // RIFF size field stays truthful at this length
    }

    /// <summary>
    /// True when a ".wav" is really a Wwise Custom-Vorbis .wem (fmt tag 0xFFFF)
    /// that an older build passed through as-is — it must be redone via vgmstream.
    /// </summary>
    private static bool IsWwiseWemAsWav(string wavPath)
    {
        try
        {
            if (new FileInfo(wavPath).Length < 44) return false;
            var buf = new byte[22];
            using (var fs = File.OpenRead(wavPath)) fs.ReadExactly(buf);
            return buf[0] == 'R' && buf[1] == 'I' && buf[2] == 'F' && buf[3] == 'F' &&
                   buf[20] == 0xff && buf[21] == 0xff;
        }
        catch { return false; }
    }

    /// <summary>
    /// Runs one .wem through vgmstream-cli, deleting the .wem once the .wav lands.
    /// Throws with the exit code on failure so the caller can count/log the skip.
    /// </summary>
    private static async Task ConvertWemViaVgm(
        string vgm, string wemPath, string wavPath, string srcPath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(vgm)
        {
            // ArgumentList quotes each value correctly; hand-built quoting breaks on paths
            // that themselves contain quotes or trailing backslashes.
            ArgumentList = { "-o", wavPath, wemPath },
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("failed to start vgmstream");
        _ = proc.StandardOutput.ReadToEndAsync();
        _ = proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode == 0 && File.Exists(wavPath) && new FileInfo(wavPath).Length > 0)
        {
            File.Delete(wemPath);
            return;
        }
        throw new IOException($"vgmstream exit {proc.ExitCode} for {srcPath}");
    }
}
