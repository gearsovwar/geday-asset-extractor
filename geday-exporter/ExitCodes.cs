namespace GedayExporter;

/// <summary>Process exit codes (also documented in --help and the README).</summary>
internal static class ExitCodes
{
    /// <summary>Finished; individual assets may still have failed (see export.log).</summary>
    public const int Ok = 0;
    /// <summary>Fatal error, or --validate found the mappings don't match.</summary>
    public const int Failed = 1;
    /// <summary>Bad command line or missing input.</summary>
    public const int Usage = 2;
    /// <summary>Stopped by Ctrl+C / SIGINT / SIGTERM.</summary>
    public const int Cancelled = 130;
}

/// <summary>Thrown for command-line mistakes; reported without a stack trace.</summary>
internal sealed class UsageException(string message) : Exception(message);
