using GedayGui.Theme;

namespace GedayGui.Controls;

internal enum ButtonKind
{
    /// <summary>Neutral filled button.</summary>
    Secondary,
    /// <summary>The one main action on a surface (crimson).</summary>
    Primary,
    /// <summary>Destructive / stop actions (outlined red).</summary>
    Danger,
    /// <summary>Borderless, for toolbars and low-emphasis actions.</summary>
    Ghost,
}

/// <summary>
/// Flat, rounded, theme-aware button. Still a real <see cref="Button"/> underneath, so
/// keyboard activation, AcceptButton/CancelButton and DialogResult all keep working.
/// </summary>
internal sealed class FlatButton : Button, IThemed
{
    private bool _hover;
    private bool _down;
    private ButtonKind _kind;

    public FlatButton(string text, ButtonKind kind = ButtonKind.Secondary)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        Cursor = Cursors.Hand;
        Text = text;
        _kind = kind;
        Font = kind == ButtonKind.Primary ? ThemeManager.UiBold : ThemeManager.UiFont;
        Size = new Size(Math.Max(88, DesignWidth(text, Font, this) + 32), 34);
        Margin = new Padding(0, 0, 8, 0);
    }

    /// <summary>Text width in 96-dpi design units. Sizes set before the form auto-scales
    /// get scaled again, so measuring at the real DPI would double-count it.</summary>
    internal static int DesignWidth(string text, Font font, Control c) =>
        (int)Math.Ceiling(TextRenderer.MeasureText(text, font).Width * 96.0 / Math.Max(96, Core.Compat.Dpi(c)));

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public ButtonKind Kind
    {
        get => _kind;
        set { _kind = value; Invalidate(); }
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        Invalidate();
        return null;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); }
        base.OnMouseDown(e);
    }

    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { _hover = _down = false; Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);

        Color fill, border, text;
        switch (_kind)
        {
            case ButtonKind.Primary:
                fill = !Enabled ? Palette.Blend(p.Accent, BackColor, 0.35)
                     : _down ? p.AccentPressed : _hover ? p.AccentHover : p.Accent;
                border = fill;
                text = Enabled ? p.OnAccent : Palette.Blend(p.OnAccent, fill, 0.55);
                break;
            case ButtonKind.Danger:
                fill = !Enabled ? BackColor
                     : _down ? Palette.Blend(p.Error, BackColor, 0.28)
                     : _hover ? Palette.Blend(p.Error, BackColor, 0.16) : BackColor;
                border = Enabled ? Palette.Blend(p.Error, BackColor, 0.7) : p.Border;
                text = Enabled ? p.Error : p.TextDim;
                break;
            case ButtonKind.Ghost:
                fill = !Enabled ? BackColor : _down ? p.BorderStrong : _hover ? p.Hover : BackColor;
                border = fill;
                text = !Enabled ? p.TextDim : _hover ? p.Text : p.TextMuted;
                break;
            default:
                fill = !Enabled ? Palette.Blend(p.Input, BackColor, 0.5)
                     : _down ? p.BorderStrong : _hover ? p.Hover : p.Input;
                border = Enabled && _hover ? p.BorderStrong : p.Border;
                text = Enabled ? p.Text : p.TextDim;
                break;
        }

        var radius = ThemeManager.Scale(this, 6);
        ThemeManager.FillRound(g, ClientRectangle, radius, fill, border);

        if (Focused && ShowFocusCues)
        {
            var ring = Rectangle.Inflate(ClientRectangle, -2, -2);
            ThemeManager.FillRound(g, ring, radius - 1, Color.Transparent,
                _kind == ButtonKind.Primary ? p.OnAccent : p.Accent);
        }

        TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }
}
