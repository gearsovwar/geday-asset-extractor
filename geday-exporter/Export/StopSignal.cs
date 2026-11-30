namespace GedayExporter.Export;

/// <summary>
/// Graceful stop: Ctrl+C, kill -INT, kill -TERM and systemd stop all cancel the run's
/// token so the current item finishes instead of dying mid-file. PosixSignal registration
/// works even when Ctrl+C via the console event isn't wired (detached processes,
/// inherited signal masks); SIGTERM would default to a hard kill without it.
/// </summary>
internal sealed class StopSignal : IDisposable
{
    private readonly PosixSignalRegistration _sigInt;
    private readonly PosixSignalRegistration _sigTerm;
    private readonly ConsoleCancelEventHandler _ctrlC;

    public CancellationTokenSource Cts { get; } = new();

    private StopSignal()
    {
        _ctrlC = (s, e) =>
        {
            e.Cancel = true;
            OnStop("Ctrl+C");
        };
        Console.CancelKeyPress += _ctrlC;
        _sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
        {
            ctx.Cancel = true;
            OnStop("SIGINT");
        });
        _sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
        {
            ctx.Cancel = true;
            OnStop("SIGTERM");
        });
    }

    public static StopSignal Install() => new();

    private void OnStop(string origin)
    {
        Log.Information("{Origin} received — finishing current item, then stopping", origin);
        Cts.Cancel();
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= _ctrlC;
        _sigInt.Dispose();
        _sigTerm.Dispose();
        Cts.Dispose();
    }
}
