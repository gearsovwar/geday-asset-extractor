using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace GedayGui.Core;

/// <summary>Outcome of one exporter process run.</summary>
internal sealed record RunResult(
    int ExitCode,
    IReadOnlyDictionary<string, string> Values,
    IReadOnlyList<string> Lines,
    bool Cancelled,
    string? StartError)
{
    public bool Started => StartError is null;

    public static RunResult NotStarted(string why) =>
        new(-1, new Dictionary<string, string>(), Array.Empty<string>(), false, why);
}

/// <summary>
/// Live progress shared between the stdout reader threads (writers) and the UI timer
/// (reader). Plain fields + Interlocked/volatile: the UI polls at ~15 Hz instead of being
/// invoked once per line, which is what used to freeze the window on fast runs.
/// </summary>
internal sealed class RunProgress
{
    public long Done, Total, ReadingWritten;
    public long PakDone, PakTotal, PakFoundDone, PakFoundTotal;

    public volatile bool ScanMode;      // exporter is in its class-check scan
    public volatile bool AudioMode;     // Wwise media/decode pass
    public volatile bool ReadingActive; // meshes/textures load phase ("Reading chunks")
    public volatile bool Updated;       // something changed since the UI last looked
    public volatile string? PakName;
    public volatile string? CompleteLine;

    // Live preview: the exporter streams "Wrote <path> (size)" for every written file.
    public volatile string? PreviewPath;
    public volatile string? PreviewSize;
    public volatile bool PreviewDirty;

    public void Reset()
    {
        Interlocked.Exchange(ref Done, 0);
        Interlocked.Exchange(ref Total, 0);
        Interlocked.Exchange(ref ReadingWritten, 0);
        Interlocked.Exchange(ref PakDone, 0);
        Interlocked.Exchange(ref PakTotal, 0);
        Interlocked.Exchange(ref PakFoundDone, 0);
        Interlocked.Exchange(ref PakFoundTotal, 0);
        ScanMode = AudioMode = ReadingActive = Updated = false;
        PakName = CompleteLine = null;
        PreviewDirty = false;
    }

    /// <summary>Progress only ever moves forward within a run — a later "written"-style
    /// report must never drag back a bar the reading counter already pushed up.</summary>
    public static void SetMax(ref long field, long value)
    {
        long cur = Interlocked.Read(ref field);
        while (value > cur && Interlocked.CompareExchange(ref field, value, cur) != cur)
            cur = Interlocked.Read(ref field);
    }
}

/// <summary>
/// Owns the geday-exporter child process: locating it, starting it, parsing its
/// line protocol into <see cref="RunProgress"/>, and stopping it. One run at a time.
/// </summary>
internal sealed class ExporterRunner
{
    private static readonly Regex RxProgress = new(@"(?:Export|Scan|Audio) progress: (\d+)/(\d+)", RegexOptions.Compiled);
    // The separator before "written" is an em dash; match any token so a code-page
    // mismatch on the pipe can never silently break the progress readout.
    private static readonly Regex RxReading = new(@"Reading chunks: (\d+)/(\d+) \([\d.]+%\) \S+ (\d+) written", RegexOptions.Compiled);
    private static readonly Regex RxPak = new(@"\[pak (\d+)/(\d+): ([^\]\s]+)(?: (\d+)/(\d+))?\]", RegexOptions.Compiled);
    // "Wrote <path> (12.3 MB)" — group 1 = path (may contain spaces), group 2 = size.
    private static readonly Regex RxWrote = new(@"\bWrote (.+?) \((\d+(?:\.\d+)?\s*(?:B|KB|MB|GB|TB))\)\s*$", RegexOptions.Compiled);

    // A runaway producer must never make the UI chase an unbounded backlog.
    private const int MaxPendingLines = 50_000;

    private readonly Func<int> _parallelism;
    private Process? _process;
    private volatile bool _stopRequested;

    public ExporterRunner(Func<int> parallelism) => _parallelism = parallelism;

    /// <summary>Readable log lines waiting for the UI to drain them.</summary>
    public ConcurrentQueue<string> Pending { get; } = new();

    public RunProgress Progress { get; } = new();

    public bool IsRunning => _process is not null;

    /// <summary>Raised on the caller's (UI) thread when a run starts or ends.</summary>
    public event Action<bool>? BusyChanged;

    /// <summary>Exporter location: GEDAY_EXPORTER override, then next to the GUI.</summary>
    public static string? FindExporter()
    {
        var env = Environment.GetEnvironmentVariable("GEDAY_EXPORTER");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        foreach (var name in new[] { "geday-exporter.exe", "geday-exporter.dll" })
        {
            var here = Path.Combine(AppContext.BaseDirectory, name);
            if (File.Exists(here)) return here;
        }
        return null;
    }

    public void Stop()
    {
        _stopRequested = true;
        try { _process?.Kill(entireProcessTree: true); }
        catch (Exception ex) { AppLog.Warn("Stop: " + ex.Message); }
    }

    /// <summary>
    /// Runs the exporter with <paramref name="args"/>. <paramref name="onLine"/> sees every
    /// stdout/stderr line on a background thread. Never throws for process problems — a
    /// failed start comes back as <see cref="RunResult.StartError"/>.
    /// </summary>
    public async Task<RunResult> RunAsync(IReadOnlyList<string> args, Action<string>? onLine = null)
    {
        if (_process is not null)
            return RunResult.NotStarted("Another run is already active — stop it first.");

        var exe = FindExporter();
        if (exe is null)
            return RunResult.NotStarted(
                "geday-exporter was not found next to geday-gui.exe. Keep both in the same folder.");

        var isDll = exe.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var psi = new ProcessStartInfo
        {
            FileName = isDll ? "dotnet" : exe,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        if (isDll) psi.ArgumentList.Add(exe);
        foreach (var a in args) psi.ArgumentList.Add(a);

        // "Threads" setting pins the exporter's parallelism; 0 = exporter default.
        var threads = _parallelism();
        if (threads > 0) psi.Environment["GEDAY_PARALLEL"] = threads.ToString();

        var lines = new List<string>();
        var values = new Dictionary<string, string>();
        var gate = new object();
        while (Pending.TryDequeue(out _)) { }
        Progress.Reset();

        void Handle(object? sender, DataReceivedEventArgs ev)
        {
            if (ev.Data is null) return;
            try
            {
                HandleLine(ev.Data, lines, values, gate, onLine);
            }
            catch (Exception ex)
            {
                // A parser bug must cost one line, not the whole run.
                AppLog.Error("Exporter line handler failed on: " + ev.Data, ex);
            }
        }

        var proc = new Process { StartInfo = psi };
        proc.OutputDataReceived += Handle;
        proc.ErrorDataReceived += Handle;
        try
        {
            proc.Start();
        }
        catch (Exception ex)
        {
            proc.Dispose();
            AppLog.Error("Exporter failed to start: " + exe, ex);
            return RunResult.NotStarted("Could not start the exporter: " + ex.Message);
        }

        AppLog.Info("Exporter started: " + string.Join(' ', args));
        _process = proc;
        _stopRequested = false;
        BusyChanged?.Invoke(true);
        int code;
        try
        {
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            await proc.WaitForExitAsync();
            proc.WaitForExit(); // drains the async output handlers
            code = proc.ExitCode;
        }
        catch (Exception ex)
        {
            AppLog.Error("Exporter run failed", ex);
            code = -1;
        }
        finally
        {
            _process = null;
            proc.Dispose();
            BusyChanged?.Invoke(false);
        }

        AppLog.Info($"Exporter exited with code {code}{(_stopRequested ? " (stopped by user)" : "")}");
        lock (gate)
            return new RunResult(code, new Dictionary<string, string>(values), lines.ToArray(), _stopRequested, null);
    }

    private void HandleLine(string line, List<string> lines, Dictionary<string, string> values,
        object gate, Action<string>? onLine)
    {
        // Listing runs emit hundreds of thousands of FILE lines: stream them to the
        // callback only, never keep them in memory or the log.
        if (line.StartsWith("FILE|", StringComparison.Ordinal) ||
            line.StartsWith("THUMB", StringComparison.Ordinal))
        {
            onLine?.Invoke(line);
            return;
        }

        lock (gate) lines.Add(line);

        if (line.StartsWith("DIR ", StringComparison.Ordinal) ||
            line.StartsWith("DIRCOUNT ", StringComparison.Ordinal))
        {
            onLine?.Invoke(line); // feeds the path picker, not the log
            return;
        }

        if (line.StartsWith("V|", StringComparison.Ordinal))
        {
            var eq = line.IndexOf('=');
            if (eq > 2) lock (gate) values[line[2..eq]] = line[(eq + 1)..];
        }

        var p = Progress;
        var reading = RxReading.Match(line);
        if (reading.Success)
        {
            RunProgress.SetMax(ref p.Done, ParseLong(reading.Groups[1].Value));
            Interlocked.Exchange(ref p.Total, ParseLong(reading.Groups[2].Value));
            Interlocked.Exchange(ref p.ReadingWritten, ParseLong(reading.Groups[3].Value));
            p.ReadingActive = true;
            p.Updated = true;
            return; // drives the status line only
        }

        if (line.Contains("Export progress:") || line.Contains("Scan progress:") || line.Contains("Audio progress:"))
        {
            p.ScanMode = line.Contains("Scan progress:");
            p.AudioMode = line.Contains("Audio progress:");
            var m = RxProgress.Match(line);
            if (m.Success)
            {
                RunProgress.SetMax(ref p.Done, ParseLong(m.Groups[1].Value));
                Interlocked.Exchange(ref p.Total, ParseLong(m.Groups[2].Value));
                var pm = RxPak.Match(line);
                if (pm.Success)
                {
                    Interlocked.Exchange(ref p.PakDone, ParseLong(pm.Groups[1].Value));
                    Interlocked.Exchange(ref p.PakTotal, ParseLong(pm.Groups[2].Value));
                    p.PakName = pm.Groups[3].Value;
                    Interlocked.Exchange(ref p.PakFoundDone, pm.Groups[4].Success ? ParseLong(pm.Groups[4].Value) : 0);
                    Interlocked.Exchange(ref p.PakFoundTotal, pm.Groups[5].Success ? ParseLong(pm.Groups[5].Value) : 0);
                }
                p.Updated = true;
            }
            return; // drives the bar only — not part of the readable log
        }

        if (line.Contains("Export complete"))
        {
            p.CompleteLine = line;
            p.ReadingActive = false;
        }

        var wm = RxWrote.Match(line);
        if (wm.Success)
        {
            p.PreviewPath = wm.Groups[1].Value;
            p.PreviewSize = wm.Groups[2].Value.Trim();
            p.PreviewDirty = true;
        }

        Pending.Enqueue(line);
        if (Pending.Count > MaxPendingLines)
            while (Pending.Count > MaxPendingLines / 2 && Pending.TryDequeue(out _)) { }
        onLine?.Invoke(line);
    }

    private static long ParseLong(string s) => long.TryParse(s, out var v) ? v : 0;
}
