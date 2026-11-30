using System.Drawing.Drawing2D;
using GedayGui.Theme;

namespace GedayGui.Controls;

/// <summary>Thin rounded progress bar with an animated "busy" sweep for unknown totals.</summary>
internal sealed class SlimProgressBar : Control, IThemed
{
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 30 };
    private long _max = 1, _value;
    private bool _busy;
    private float _phase;

    public SlimProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Height = 24;
        _anim.Tick += (_, _) =>
        {
            _phase = (_phase + 0.018f) % 1.4f;
            Invalidate();
        };
    }

    public void SetProgress(long value, long max)
    {
        _max = Math.Max(1, max);
        _value = Math.Clamp(value, 0, _max);
        Invalidate();
    }

    /// <summary>When busy and nothing is counted yet, a sweep shows work is happening.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Busy
    {
        get => _busy;
        set
        {
            if (_busy == value) return;
            _busy = value;
            _anim.Enabled = value;
            Invalidate();
        }
    }

    public Color? ApplyTheme(Color parentBack) { BackColor = parentBack; Invalidate(); return null; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);

        int h = ThemeManager.Scale(this, 6);
        var track = new Rectangle(0, (Height - h) / 2, Width, h);
        ThemeManager.FillRound(g, track, h / 2, p.Input, p.Border);

        bool indeterminate = _busy && _value == 0;
        if (indeterminate)
        {
            int seg = Math.Max(h * 4, Width / 4);
            int x = (int)((_phase - 0.2f) * Width);
            var clip = g.Clip;
            using (var path = ThemeManager.RoundRect(track, h / 2f)) g.SetClip(path);
            ThemeManager.FillRound(g, new Rectangle(x, track.Y, seg, h), h / 2, p.Accent);
            g.Clip = clip;
        }
        else if (_value > 0)
        {
            int w = (int)Math.Round(Width * (double)_value / _max);
            if (w > 0) ThemeManager.FillRound(g, new Rectangle(0, track.Y, Math.Max(w, h), h), h / 2, p.Accent);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }
}

internal enum StatusKind { Neutral, Busy, Success, Warning, Error }

/// <summary>
/// One-glance status strip: tinted background, colored edge, wrapped message.
/// Grows to fit multi-line messages (e.g. the mappings verification report).
/// </summary>
internal sealed class StatusBanner : Control, IThemed
{
    private StatusKind _kind = StatusKind.Neutral;

    public StatusBanner()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Font = ThemeManager.UiFont;
        Height = 40;
        Margin = new Padding(0, 10, 0, 0);
    }

    public StatusKind Kind => _kind;

    public void Show(string text, StatusKind kind)
    {
        _kind = kind;
        Text = text ?? "";
        AccessibleName = "Status: " + Text;
        UpdateHeight();
        Invalidate();
    }

    public Color? ApplyTheme(Color parentBack) { BackColor = parentBack; Invalidate(); return null; }

    private Rectangle TextBounds(int width) => new(
        ThemeManager.Scale(this, 16), ThemeManager.Scale(this, 9),
        Math.Max(10, width - ThemeManager.Scale(this, 28)), int.MaxValue / 4);

    private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.Top |
        TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = proposedSize.Width > 0 && proposedSize.Width < int.MaxValue / 2 ? proposedSize.Width : Width;
        var tb = TextBounds(width);
        var measured = TextRenderer.MeasureText(Text.Length == 0 ? " " : Text, Font, new Size(tb.Width, tb.Height), Flags);
        return new Size(width, Math.Max(ThemeManager.Scale(this, 38), measured.Height + ThemeManager.Scale(this, 18)));
    }

    private void UpdateHeight()
    {
        var h = GetPreferredSize(new Size(Width, 0)).Height;
        if (h != Height) Height = h;
        Parent?.PerformLayout();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // Width changes re-wrap the text; re-measure after the current layout pass.
        var h = GetPreferredSize(new Size(Width, 0)).Height;
        if (h != Height && IsHandleCreated) BeginInvoke(new Action(UpdateHeight));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);

        var edge = _kind switch
        {
            StatusKind.Busy => p.Accent,
            StatusKind.Success => p.Success,
            StatusKind.Warning => p.Warning,
            StatusKind.Error => p.Error,
            _ => p.BorderStrong,
        };
        var fill = _kind == StatusKind.Neutral
            ? p.Input
            : Palette.Blend(edge, p.Surface, p.IsDark ? 0.10 : 0.07);
        int r = ThemeManager.Scale(this, 8);
        ThemeManager.FillRound(g, ClientRectangle, r, fill, Palette.Blend(edge, fill, 0.35));

        // colored edge
        int bar = ThemeManager.Scale(this, 3);
        var clip = g.Clip;
        using (var path = ThemeManager.RoundRect(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), r)) g.SetClip(path);
        using (var b = new SolidBrush(edge)) g.FillRectangle(b, 0, 0, bar, Height);
        g.Clip = clip;

        var color = _kind is StatusKind.Error ? Palette.Blend(p.Error, p.Text, 0.55)
                  : _kind is StatusKind.Warning ? Palette.Blend(p.Warning, p.Text, 0.45)
                  : p.Text;
        var tb = TextBounds(Width);
        tb.Height = Math.Max(1, Height - tb.Y); // draw into the real client area, never a huge rect
        TextRenderer.DrawText(g, Text, Font, tb, color, Flags);
    }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
}

/// <summary>A small colored dot followed by muted text — e.g. "● Found 14 containers".</summary>
internal sealed class DotLabel : Control, IThemed
{
    private StatusKind _kind = StatusKind.Neutral;

    public DotLabel()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        Font = ThemeManager.Small;
        Height = 22;
    }

    public void Set(string text, StatusKind kind)
    {
        _kind = kind;
        Text = text;
        Invalidate();
    }

    public Color? ApplyTheme(Color parentBack) { BackColor = parentBack; Invalidate(); return null; }

    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);
        var dot = _kind switch
        {
            StatusKind.Success => p.Success,
            StatusKind.Warning => p.Warning,
            StatusKind.Error => p.Error,
            StatusKind.Busy => p.Accent,
            _ => p.TextDim,
        };
        int d = ThemeManager.Scale(this, 7);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var b = new SolidBrush(dot)) g.FillEllipse(b, 1, (Height - d) / 2f, d, d);
        g.SmoothingMode = SmoothingMode.Default;
        var rect = new Rectangle(d + ThemeManager.Scale(this, 8), 0, Width - d - 8, Height);
        TextRenderer.DrawText(g, Text, Font, rect, p.TextMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
    }
}
