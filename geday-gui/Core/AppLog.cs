namespace GedayGui.Core;

/// <summary>
/// Tiny, dependency-free diagnostic log in %LOCALAPPDATA%\geday-gui\logs\gui.log.
/// Never throws, rolls over at 2 MB so it cannot grow without bound, and never writes
/// next to the executable (that folder may be read-only, e.g. under Program Files).
/// </summary>
internal static class AppLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(AppInfo.LogDir, "gui.log");

    public static void Info(string message) => Write("INF", message);
    public static void Warn(string message) => Write("WRN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERR", ex is null ? message : message + Environment.NewLine + ex);

    private static void Write(string level, string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppInfo.LogDir);
                var path = FilePath;
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    File.Copy(path, path + ".1", overwrite: true);
                    File.Delete(path);
                }
                File.AppendAllText(path,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never take the app down.
        }
    }
}
