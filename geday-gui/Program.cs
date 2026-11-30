using GedayGui.Core;
using GedayGui.Forms;
using GedayGui.Theme;

namespace GedayGui;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        // Last-chance handlers: an unexpected exception must end in a readable message and
        // a log entry, never a silent disappearance.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportFatal(e.Exception, canContinue: true);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            ReportFatal(e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()), canContinue: false);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("Unobserved task exception", e.Exception);
            e.SetObserved();
        };

        try
        {
            AppLog.Info($"Starting {AppInfo.Name} {AppInfo.Version} on {Environment.OSVersion}");
            var settings = GuiSettings.Load();
            Compat.ConfigureApplication(settings.Theme == ThemeChoice.Dark);
            ThemeManager.Set(settings.Theme);
            Paths.CleanupStaleFiles();

            Application.Run(new MainForm(settings));
            AppLog.Info("Exited normally");
            return 0;
        }
        catch (Exception ex)
        {
            ReportFatal(ex, canContinue: false);
            return 1;
        }
    }

    private static void ReportFatal(Exception ex, bool canContinue)
    {
        AppLog.Error(canContinue ? "Unhandled UI exception" : "Fatal exception", ex);
        try
        {
            MessageBox.Show(
                (canContinue ? "Something went wrong, but the app can keep running.\n\n" : $"{AppInfo.Name} has to close.\n\n") +
                ex.Message + $"\n\nDetails were written to:\n{AppLog.FilePath}",
                AppInfo.Name, MessageBoxButtons.OK, canContinue ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
        }
        catch
        {
            // No UI available (e.g. during shutdown) — the log entry is all we can do.
        }
    }
}
