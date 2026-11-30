using GedayGui.Core;
using GedayGui.Theme;

namespace GedayGui.Controls;

/// <summary>
/// Rounded text field: a borderless TextBox hosted in a panel that draws the border and
/// an accent focus ring. Work with <see cref="Inner"/> for text and events.
/// </summary>
internal sealed class InputBox : Panel, IThemed
{
    public InputBox(string placeholder = "")
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Inner = new TextBox { BorderStyle = BorderStyle.None, Font = ThemeManager.UiFont };
        if (placeholder.Length > 0) Compat.SetPlaceholder(Inner, placeholder);
        Inner.GotFocus += (_, _) => Invalidate();
        Inner.LostFocus += (_, _) => Invalidate();
        Controls.Add(Inner);
        Height = 34;
        Cursor = Cursors.IBeam;
    }

    public TextBox Inner { get; }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        Inner.BackColor = ThemeManager.P.Input;
        Inner.ForeColor = ThemeManager.P.Text;
        Invalidate();
        return null;
    }

    protected override void OnClick(EventArgs e) { Inner.Focus(); base.OnClick(e); }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        int padX = ThemeManager.Scale(this, 10);
        int h = Inner.PreferredHeight;
        Inner.SetBounds(padX, Math.Max(1, (Height - h) / 2), Math.Max(10, Width - padX * 2), h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        e.Graphics.Clear(BackColor);
        var border = Inner.Focused ? p.Accent : p.Border;
        ThemeManager.FillRound(e.Graphics, ClientRectangle, ThemeManager.Scale(this, 6), p.Input, border);
    }
}

/// <summary>Recessed well (console background) — children sit on <see cref="Palette.LogBack"/>.</summary>
internal sealed class Well : Panel, IThemed
{
    public Well()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = new Padding(10, 8, 4, 8);
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        Invalidate();
        return ThemeManager.P.LogBack;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        ThemeManager.FillRound(e.Graphics, ClientRectangle, ThemeManager.Scale(this, 8),
            ThemeManager.P.LogBack, ThemeManager.P.Border);
    }
}

/// <summary>Muted secondary text.</summary>
internal sealed class MutedLabel : Label, IThemed
{
    public MutedLabel(string text = "")
    {
        Text = text;
        Font = ThemeManager.Small;
        AutoSize = true;
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        ForeColor = ThemeManager.P.TextMuted;
        return null;
    }
}

/// <summary>Small bold field caption that sits above an input.</summary>
internal sealed class FieldLabel : Label, IThemed
{
    public FieldLabel(string text)
    {
        Text = text;
        Font = ThemeManager.SmallBold;
        AutoSize = true;
        Margin = new Padding(0, 6, 0, 4);
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        ForeColor = ThemeManager.P.TextMuted;
        return null;
    }
}

/// <summary>
/// Shows what is not an image: big extension badge, file name and kind. Doubles as the
/// empty state of the preview pane.
/// </summary>
internal sealed class FileTile : Control, IThemed
{
    private string _ext = "", _name = "", _info = "";

    public FileTile()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    public void ShowFile(string ext, string name, string info)
    {
        (_ext, _name, _info) = (ext, name, info);
        AccessibleName = name;
        Invalidate();
    }

    public void ShowEmpty() => ShowFile("", "", "");

    public Color? ApplyTheme(Color parentBack) { BackColor = ThemeManager.P.LogBack; Invalidate(); return null; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);
        int pad = ThemeManager.Scale(this, 16);

        if (_ext.Length == 0 && _name.Length == 0)
        {
            TextRenderer.DrawText(g, "Exports appear here as they land", ThemeManager.Small,
                ClientRectangle, p.TextDim,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        var badgeSize = TextRenderer.MeasureText(_ext, ThemeManager.Big);
        var badge = new Rectangle(pad, pad, badgeSize.Width + pad, badgeSize.Height + pad / 2);
        ThemeManager.FillRound(g, badge, ThemeManager.Scale(this, 8), p.AccentSoft, Palette.Blend(p.Accent, p.Surface, 0.5));
        TextRenderer.DrawText(g, _ext, ThemeManager.Big, badge, p.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        int y = badge.Bottom + pad;
        var nameRect = new Rectangle(pad, y, Width - pad * 2, ThemeManager.Scale(this, 40));
        TextRenderer.DrawText(g, _name, ThemeManager.Mono, nameRect, p.Text,
            TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        var infoRect = new Rectangle(pad, nameRect.Bottom + ThemeManager.Scale(this, 4), Width - pad * 2, ThemeManager.Scale(this, 20));
        TextRenderer.DrawText(g, _info, ThemeManager.Small, infoRect, p.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Top bar: app mark, name and version on the left; actions on the right.</summary>
internal sealed class HeaderBar : Panel, IThemed
{
    private readonly FlowLayoutPanel _actions;

    public HeaderBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 56;
        Margin = new Padding(0, 0, 0, 10);
        _actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 11, 0, 0),
        };
        Controls.Add(_actions);
    }

    public void AddAction(Control c)
    {
        c.Margin = new Padding(6, 0, 0, 0);
        _actions.Controls.Add(c);
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        Invalidate();
        return parentBack;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);

        // App mark: red cog emblem.
        int s = ThemeManager.Scale(this, 34);
        var mark = new Rectangle(0, (Height - s) / 2, s, s);
        DrawCog(g, mark, p.Accent, BackColor);

        int x = mark.Right + ThemeManager.Scale(this, 12);
        var titleSize = TextRenderer.MeasureText(AppInfo.Name, ThemeManager.AppTitle);
        int blockH = titleSize.Height + ThemeManager.Scale(this, 16);
        int y = (Height - blockH) / 2;
        TextRenderer.DrawText(g, AppInfo.Name, ThemeManager.AppTitle, new Point(x, y), p.Text, TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, $"v{AppInfo.Version} · unofficial · Gears of War: E-Day beta",
            ThemeManager.Small, new Point(x + 1, y + titleSize.Height - ThemeManager.Scale(this, 2)), p.TextMuted, TextFormatFlags.NoPrefix);
    }

    /// <summary>6-tooth cog ring with hex hub — same geometry as the embedded app icon.</summary>
    internal static void DrawCog(Graphics g, Rectangle b, Color cog, Color bg)
    {
        var mode = g.SmoothingMode;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float cx = b.X + b.Width / 2f, cy = b.Y + b.Height / 2f, R = Math.Min(b.Width, b.Height) / 2f;
        using (var brush = new SolidBrush(cog))
        using (var back = new SolidBrush(bg))
        {
            const int teeth = 6;
            for (int i = 0; i < teeth; i++)
            {
                double ang = 2 * Math.PI * i / teeth - Math.PI / 2, half = Math.PI / teeth * 0.62;
                g.FillPolygon(brush, new[]
                {
                    Polar(cx, cy, R * 0.70f, (float)(ang - half)),
                    Polar(cx, cy, R * 0.95f, (float)(ang - half * 0.55)),
                    Polar(cx, cy, R * 0.95f, (float)(ang + half * 0.55)),
                    Polar(cx, cy, R * 0.70f, (float)(ang + half)),
                });
            }
            g.FillEllipse(brush, cx - R * 0.82f, cy - R * 0.82f, R * 1.64f, R * 1.64f);
            g.FillEllipse(back, cx - R * 0.62f, cy - R * 0.62f, R * 1.24f, R * 1.24f);
            var hex = new PointF[6];
            for (int k = 0; k < 6; k++) hex[k] = Polar(cx, cy, R * 0.30f, (float)(Math.PI / 3 * k));
            g.FillPolygon(brush, hex);
            g.FillEllipse(back, cx - R * 0.135f, cy - R * 0.135f, R * 0.27f, R * 0.27f);
        }
        g.SmoothingMode = mode;
    }

    private static PointF Polar(float cx, float cy, float r, float a) => new(cx + r * MathF.Cos(a), cy + r * MathF.Sin(a));
}
