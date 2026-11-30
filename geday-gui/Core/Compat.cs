namespace GedayGui.Core;

/// <summary>
/// The few WinForms APIs that only exist on modern .NET live here, behind one seam.
/// Everything else in the GUI is plain WinForms, which keeps the rest of the code easy
/// to reason about (and lets a stand-in build compile-check it off Windows).
/// </summary>
internal static class Compat
{
    public static void ConfigureApplication(bool dark)
    {
        // Explicit init (not ApplicationConfiguration.Initialize) so we choose
        // PerMonitorV2 — the window must scale honestly on 125/150/200% displays.
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        SetNativeColorMode(dark);
    }

    /// <summary>
    /// Native dark mode (.NET 9+): scrollbars, list/tree headers, numeric spinners and
    /// text carets follow the theme instead of flashing white. Our own controls paint
    /// themselves either way; this only fixes the parts Windows draws.
    /// </summary>
    public static void SetNativeColorMode(bool dark)
    {
        try
        {
#pragma warning disable WFO5001
            Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);
#pragma warning restore WFO5001
        }
        catch (Exception ex)
        {
            AppLog.Warn("Native color mode unavailable: " + ex.Message);
        }
    }

    public static void SetPlaceholder(TextBox box, string text) => box.PlaceholderText = text;

    public static FolderBrowserDialog NewFolderDialog(string description) =>
        new() { Description = description, UseDescriptionForTitle = true, ShowNewFolderButton = true };

    public static int Dpi(Control c) => c.DeviceDpi;
}
