using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using GedayGui.Core;

namespace GedayGui.Theme;

/// <summary>A control that paints itself from the palette.</summary>
internal interface IThemed
{
    /// <summary>Apply the current palette. <paramref name="parentBack"/> is the color the
    /// control sits on. Return the background its children sit on, or null to stop the
    /// theme walk from descending into it.</summary>
    Color? ApplyTheme(Color parentBack);
}

/// <summary>Current palette, shared fonts, and the recursive theme walk.</summary>
internal static class ThemeManager
{
    public static Palette P { get; private set; } = Palette.Dark;

    /// <summary>Raised after the palette changes; open windows re-theme themselves.</summary>
    public static event Action? Changed;

    public static Font UiFont { get; } = MakeFont(9.75f, FontStyle.Regular, "Segoe UI Variable Text", "Segoe UI");
    public static Font UiBold { get; } = MakeFont(9.75f, FontStyle.Bold, "Segoe UI Variable Text", "Segoe UI");
    public static Font Small { get; } = MakeFont(8.75f, FontStyle.Regular, "Segoe UI Variable Text", "Segoe UI");
    public static Font SmallBold { get; } = MakeFont(8.25f, FontStyle.Bold, "Segoe UI Variable Text", "Segoe UI");
    public static Font CardTitle { get; } = MakeFont(10.5f, FontStyle.Bold, "Segoe UI Variable Display", "Segoe UI Semibold", "Segoe UI");
    public static Font AppTitle { get; } = MakeFont(13f, FontStyle.Bold, "Segoe UI Variable Display", "Segoe UI Semibold", "Segoe UI");
    public static Font Mono { get; } = MakeFont(9f, FontStyle.Regular, "Cascadia Mono", "Cascadia Code", "Consolas", "Courier New");
    public static Font Big { get; } = MakeFont(22f, FontStyle.Bold, "Segoe UI Variable Display", "Segoe UI");

    public static void Set(ThemeChoice choice)
    {
        var next = choice == ThemeChoice.Light ? Palette.Light : Palette.Dark;
        if (ReferenceEquals(next, P)) return;
        P = next;
        Compat.SetNativeColorMode(P.IsDark);
        Changed?.Invoke();
    }

    /// <summary>Re-theme a whole window (or any control subtree).</summary>
    public static void Apply(Control root)
    {
        if (root is Form f)
        {
            f.BackColor = P.Window;
            f.ForeColor = P.Text;
            Walk(f, P.Window);
            ApplyTitleBar(f);
        }
        else
        {
            Walk(root, root.Parent?.BackColor ?? P.Window);
        }
        root.Invalidate(true);
    }

    private static void Walk(Control parent, Color back)
    {
        foreach (Control c in parent.Controls)
        {
            var childBack = ApplyOne(c, back);
            if (childBack is { } cb) Walk(c, cb);
        }
    }

    private static Color? ApplyOne(Control c, Color back)
    {
        switch (c)
        {
            case IThemed t:
                return t.ApplyTheme(back);

            case RichTextBox rtb:
                rtb.BackColor = back;
                rtb.ForeColor = P.Text;
                return null;

            case TextBox or NumericUpDown or ComboBox:
                c.BackColor = P.Input;
                c.ForeColor = P.Text;
                return null;

            case ListBox lb:
                lb.BackColor = back;
                lb.ForeColor = P.Text;
                lb.Invalidate();
                return null;

            case TreeView tv:
                tv.BackColor = back;
                tv.ForeColor = P.Text;
                tv.LineColor = P.BorderStrong;
                return null;

            case ListView lv:
                lv.BackColor = back;
                lv.ForeColor = P.Text;
                return null;

            case PictureBox pb:
                pb.BackColor = P.LogBack;
                return null;

            case Label or CheckBox or RadioButton:
                c.BackColor = back;
                c.ForeColor = P.Text;
                return null;

            case SplitContainer sc:
                sc.BackColor = back;
                return back;

            case Panel or TableLayoutPanel or FlowLayoutPanel or SplitterPanel or UserControl:
                c.BackColor = back;
                c.ForeColor = P.Text;
                return back;

            default:
                c.ForeColor = P.Text;
                return back;
        }
    }

    // ---- title bar (Windows 10 1809+/11) ----

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_CAPTION_COLOR = 35; // Windows 11 only; ignored elsewhere
    private const int DWMWA_TEXT_COLOR = 36;

    /// <summary>Dark (or light) native caption that matches the window, so the title bar
    /// doesn't sit on the app as a white strip.</summary>
    public static void ApplyTitleBar(Form f)
    {
        if (!OperatingSystem.IsWindows() || !f.IsHandleCreated) return;
        try
        {
            int dark = P.IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(f.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) != 0)
                DwmSetWindowAttribute(f.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));
            int caption = ToColorRef(P.Window);
            DwmSetWindowAttribute(f.Handle, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
            int text = ToColorRef(P.Text);
            DwmSetWindowAttribute(f.Handle, DWMWA_TEXT_COLOR, ref text, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Pre-1809 Windows: keep the default caption.
        }
    }

    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    // ---- helpers shared by the custom controls ----

    /// <summary>Owner-draws tree node text so selection uses the palette instead of the
    /// system highlight (which is unreadable on dark backgrounds).</summary>
    public static void StyleTree(TreeView tv)
    {
        tv.DrawMode = TreeViewDrawMode.OwnerDrawText;
        tv.DrawNode += (_, e) =>
        {
            if (e.Node is null || e.Bounds.IsEmpty) return;
            bool selected = (e.State & TreeNodeStates.Selected) != 0;
            var row = new Rectangle(e.Bounds.X, e.Bounds.Y, Math.Max(e.Bounds.Width, tv.ClientSize.Width - e.Bounds.X), e.Bounds.Height);
            using (var b = new SolidBrush(selected ? P.Selection : tv.BackColor)) e.Graphics.FillRectangle(b, row);
            TextRenderer.DrawText(e.Graphics, e.Node.Text, tv.Font,
                new Rectangle(row.X + 2, row.Y, row.Width - 4, row.Height), P.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        };
    }

    public static int Scale(Control c, int px) => (int)Math.Round(px * Compat.Dpi(c) / 96.0);

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (radius <= 0.5f || r.Width <= 1 || r.Height <= 1)
        {
            p.AddRectangle(r);
            return p;
        }
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Fills (and optionally strokes) a rounded rectangle crisply on the pixel grid.</summary>
    public static void FillRound(Graphics g, Rectangle bounds, int radius, Color fill, Color? border = null)
    {
        var old = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(bounds.X + 0.5f, bounds.Y + 0.5f, bounds.Width - 1f, bounds.Height - 1f);
        using (var path = RoundRect(r, radius))
        {
            using (var b = new SolidBrush(fill)) g.FillPath(b, path);
            if (border is { } bc && bc != fill)
                using (var pen = new Pen(bc, 1f)) g.DrawPath(pen, path);
        }
        g.SmoothingMode = old;
    }

    private static Font MakeFont(float size, FontStyle style, params string[] families)
    {
        foreach (var name in families)
        {
            try
            {
                using var probe = new FontFamily(name);
                if (probe.IsStyleAvailable(style)) return new Font(name, size, style);
            }
            catch (ArgumentException)
            {
                // Family not installed; try the next one.
            }
        }
        return new Font(SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif, size, style);
    }
}
