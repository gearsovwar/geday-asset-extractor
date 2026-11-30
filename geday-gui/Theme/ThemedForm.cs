namespace GedayGui.Theme;

/// <summary>
/// Base for every window: DPI-aware scaling at 96-dpi design units, the shared UI font,
/// a themed title bar, and live re-theming when the palette changes.
/// </summary>
internal class ThemedForm : Form
{
    public ThemedForm()
    {
        // Designer-style scaling: sizes in this codebase are written for 96 dpi and the
        // form scales them (and Padding/Margin) once to the monitor's real DPI.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = ThemeManager.UiFont;
        BackColor = ThemeManager.P.Window;
        ForeColor = ThemeManager.P.Text;
        ThemeManager.Changed += OnThemeChanged;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ThemeManager.ApplyTitleBar(this);
    }

    protected override void OnLoad(EventArgs e)
    {
        ThemeManager.Apply(this);
        base.OnLoad(e);
    }

    private void OnThemeChanged()
    {
        if (IsDisposed) return;
        ThemeManager.Apply(this);
        OnThemeApplied();
    }

    /// <summary>Hook for windows with extra theme-dependent state (e.g. log colors).</summary>
    protected virtual void OnThemeApplied() { }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ThemeManager.Changed -= OnThemeChanged;
        base.Dispose(disposing);
    }
}
