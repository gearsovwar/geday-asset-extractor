namespace GedayExporter.Export;

/// <summary>
/// Turns export progress into output. Interactive (terminal) runs get ONE self-updating
/// status line — bar, rate, eta, current file — instead of thousands of log lines.
/// Redirected output (the GUI launches us with a pipe) gets the "Export progress:" and
/// "Wrote ..." lines it parses.
/// </summary>
internal sealed class ExportProgressReporter
{
    private readonly PakTracker _paks;
    private readonly bool _imagesOnly;
    private readonly bool _imagesCategory;
    private readonly bool _interactive = !Console.IsOutputRedirected;
    private readonly Stopwatch _statusWatch = Stopwatch.StartNew();
    private long _lastStatusTick = -1000;
    private int _statusWidth = 100;
    private int _curPakIdx = -1;

    public ExportProgressReporter(PakTracker paks, bool imagesOnly, bool imagesCategory)
    {
        _paks = paks;
        _imagesOnly = imagesOnly;
        _imagesCategory = imagesCategory;
    }

    /// <summary>Erases the live status line (interactive runs) before the summary prints.</summary>
    public void ClearStatusLine()
    {
        if (_interactive)
            Console.Write("\r" + new string(' ', _statusWidth - 1) + "\r");
    }

    public void Report(ExportProgress p)
    {
        var pakIdxByFile = _paks.IndexByFile;
        var pakNames = _paks.Names;
        var pakTotals = _paks.Totals;
        var pakDones = _paks.Dones;
        var imagesOnly = _imagesOnly;

        int pIdx = -1;
        ExportResult? lr = p.LastResult;
        if (lr != null)
        {
            // ObjectPath looks like "dir/pkg.name"; the container map is keyed by
            // "dir/pkg". TryGetValue's int out-param is 0 on a miss, so a failed
            // lookup used to silently resolve as "pak #1" — never trust it.
            if (pakIdxByFile.TryGetValue(lr.ObjectPath, out var h0))
                pIdx = h0;
            else
            {
                var op = lr.ObjectPath;
                var d = op.IndexOf('.', op.LastIndexOf('/'));
                if (d > 0 && pakIdxByFile.TryGetValue(op[..d], out var h1))
                    pIdx = h1;
            }
            if (pIdx >= 0 && Interlocked.Exchange(ref _curPakIdx, pIdx) != pIdx)
                Log.Information("Reading from {Pak} (pak {Idx}/{Total})",
                    pakNames[pIdx], pIdx + 1, pakNames.Count);
        }
        var cur = pIdx >= 0 ? pIdx : Volatile.Read(ref _curPakIdx);
        var doneInPak = imagesOnly && lr != null && cur >= 0
            ? Interlocked.Increment(ref pakDones[cur]) : -1;
        var pakTag = cur >= 0
            ? $" [pak {cur + 1}/{pakNames.Count}: {pakNames[cur]}" +
              (doneInPak > 0 ? $" {doneInPak}/{pakTotals[cur]}" : "") + "]"
            : "";

        if (_interactive)
        {
            var now = Environment.TickCount64;
            if (now - _lastStatusTick >= 200 || p.Completed == p.Total)
            {
                _lastStatusTick = now;
                var elapsed = _statusWatch.Elapsed.TotalSeconds;
                var rate = elapsed > 0.3 ? p.Completed / elapsed : 0.0;
                var eta = rate > 0.1 ? (p.Total - p.Completed) / rate : 0.0;
                var winW = _statusWidth;
                try { winW = Math.Max(80, Console.WindowWidth); _statusWidth = winW; } catch { }
                var barW = Math.Clamp(winW - 78, 10, 30);
                var fill = p.Total > 0 ? (int)Math.Round(barW * (double)p.Completed / p.Total) : 0;
                var pct = p.Total > 0 ? 100.0 * p.Completed / p.Total : 0.0;
                var file = lr != null ? Path.GetFileName(lr.ObjectPath) : "";
                if (file.Length > 40) file = file[..37] + "...";
                if (file.Length < 40) file = file.PadRight(40);
                var pakShort = cur >= 0
                    ? $"pak {cur + 1}/{pakNames.Count}" + (doneInPak > 0 ? $" {doneInPak}/{pakTotals[cur]}" : "")
                    : "";
                Console.Write($"\r[{new string('#', fill)}{new string('.', barW - fill)}] {p.Completed:N0}/{p.Total:N0} ({pct:F1}%) {rate:F1}/s {EtaFmt(eta)}  {file} {pakShort}        ");
            }
        }
        else if (p.Completed % 10 == 0 || p.Completed == p.Total)
        {
            Log.Information("Export progress: {Completed}/{Total} ({Percent:F1}%){Pak}",
                p.Completed, p.Total, p.Total > 0 ? 100.0 * p.Completed / p.Total : 0.0, pakTag);
        }
        // One line per written file — in GUI (piped) mode each image appears on its
        // own line as it lands; the preview pane takes the path from this line.
        if (!_interactive && lr is { Success: true, DiskFilePaths: { Count: > 0 } wr } && wr[0].Length > 0)
        {
            var sz = "";
            try
            {
                var len = new FileInfo(wr[0]).Length;
                sz = len >= 1024 * 1024 ? $" ({len / (1024.0 * 1024):F2} MB)" : $" ({len / 1024.0:F0} KB)";
            }
            catch { }
            Log.Information("Wrote {File}{S}", wr[0], sz);
        }
        if (p.LastResult is { Success: false } r)
        {
            if (_interactive)
            {
                // Warnings must not collide with the live status bar.
                Console.Write("\r" + new string(' ', Math.Max(0, _statusWidth - 1)) + "\r");
                _lastStatusTick = -1000;
            }
            Log.Warning("Export failed: {Path} - {Error}", r.ObjectPath, r.Error?.Message ?? "unknown");
        }
        // Image batches churn 16-64 MB LOH allocations (decoded mips + PNG buffers).
        // An aggressive gen-2 + finalizer pass every 32 exports keeps RSS flat instead
        // of letting the GC lag into an OutOfMemoryException on large runs.
        if (_imagesCategory && p.Completed % 32 == 0 && p.Completed != p.Total)
        {
            GC.Collect(2, GCCollectionMode.Aggressive);
            GC.WaitForPendingFinalizers();
        }
    }

    private static string EtaFmt(double secs)
    {
        if (secs <= 0 || secs >= 3600) return "";
        if (secs >= 60) return $"{secs / 60:0.0}m";
        return $"{secs:0}s";
    }
}
