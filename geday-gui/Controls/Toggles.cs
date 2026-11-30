using System.Drawing.Drawing2D;
using GedayGui.Theme;

namespace GedayGui.Controls;

/// <summary>Pill-shaped toggle used for asset categories ("chips"). Still a CheckBox.</summary>
internal sealed class ChipToggle : CheckBox, IThemed
{
    private bool _hover;

    public ChipToggle(string text, bool isChecked = false)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = text;
        Checked = isChecked;
        AutoSize = false;
        Cursor = Cursors.Hand;
        Font = ThemeManager.UiFont;
        Size = new Size(FlatButton.DesignWidth(text, Font, this) + 44, 32);
        Margin = new Padding(0, 0, 8, 8);
    }

    public Color? ApplyTheme(Color parentBack) { BackColor = parentBack; Invalidate(); return null; }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);

        var on = Checked;
        var fill = on ? p.AccentSoft : _hover && Enabled ? p.Hover : p.Input;
        var border = on ? p.Accent : _hover && Enabled ? p.BorderStrong : p.Border;
        if (Focused && ShowFocusCues) border = p.Accent;
        ThemeManager.FillRound(g, ClientRectangle, Height / 2, fill, border);

        // Leading indicator: filled check disc when on, hollow ring when off.
        int d = ThemeManager.Scale(this, 14);
        int x = ThemeManager.Scale(this, 11);
        var disc = new Rectangle(x, (Height - d) / 2, d, d);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (on)
        {
            using (var b = new SolidBrush(p.Accent)) g.FillEllipse(b, disc);
            using var pen = new Pen(p.OnAccent, Math.Max(1.5f, d / 8f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(disc.X + d * 0.28f, disc.Y + d * 0.52f),
                new PointF(disc.X + d * 0.44f, disc.Y + d * 0.68f),
                new PointF(disc.X + d * 0.73f, disc.Y + d * 0.34f),
            });
        }
        else
        {
            using var pen = new Pen(p.BorderStrong, Math.Max(1f, d / 10f));
            g.DrawEllipse(pen, disc);
        }
        g.SmoothingMode = SmoothingMode.Default;

        var textRect = new Rectangle(disc.Right + ThemeManager.Scale(this, 7), 0,
            Width - disc.Right - ThemeManager.Scale(this, 12), Height);
        var color = !Enabled ? p.TextDim : on ? p.Text : p.TextMuted;
        TextRenderer.DrawText(g, Text, Font, textRect, color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>On/off switch with a label, for settings. Still a CheckBox.</summary>
internal sealed class ToggleSwitch : CheckBox, IThemed
{
    public ToggleSwitch(string text, bool isChecked = false)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Text = text;
        Checked = isChecked;
        AutoSize = false;
        Cursor = Cursors.Hand;
        Font = ThemeManager.UiFont;
        Size = new Size(FlatButton.DesignWidth(text, Font, this) + 60, 28);
    }

    public Color? ApplyTheme(Color parentBack) { BackColor = parentBack; Invalidate(); return null; }

    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);

        int w = ThemeManager.Scale(this, 36), h = ThemeManager.Scale(this, 20);
        var track = new Rectangle(0, (Height - h) / 2, w, h);
        ThemeManager.FillRound(g, track, h / 2, Checked ? p.Accent : p.Input,
            Checked ? p.Accent : (Focused && ShowFocusCues ? p.Accent : p.BorderStrong));

        int k = h - ThemeManager.Scale(this, 8);
        int kx = Checked ? track.Right - k - ThemeManager.Scale(this, 4) : track.X + ThemeManager.Scale(this, 4);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(Checked ? p.OnAccent : p.TextMuted))
            g.FillEllipse(b, kx, track.Y + (h - k) / 2f, k, k);
        g.SmoothingMode = SmoothingMode.Default;

        var textRect = new Rectangle(track.Right + ThemeManager.Scale(this, 10), 0, Width - track.Right, Height);
        TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? p.Text : p.TextDim,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }
}
