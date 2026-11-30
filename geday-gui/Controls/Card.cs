using GedayGui.Theme;

namespace GedayGui.Controls;

/// <summary>
/// Rounded surface with an optional title and a muted note on the right of the header.
/// Replaces the GroupBox look. Children go in the padded content area.
/// </summary>
internal sealed class Card : Panel, IThemed
{
    private const int HeaderHeight = 40;
    private string _note = "";

    public Card(string title = "")
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Title = title;
        // 96-dpi design units; the form's auto-scaling scales Padding with everything else.
        Padding = new Padding(16, string.IsNullOrEmpty(title) ? 14 : HeaderHeight, 16, 14);
        Margin = new Padding(0, 0, 0, 12);
    }

    public string Title { get; }

    /// <summary>Muted text right-aligned in the header (e.g. the current file name).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string Note
    {
        get => _note;
        set
        {
            if (_note == value) return;
            _note = value ?? "";
            Invalidate(new Rectangle(0, 0, Width, Padding.Top));
        }
    }

    public Color? ApplyTheme(Color parentBack)
    {
        BackColor = parentBack;
        Invalidate();
        return ThemeManager.P.Surface;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.P;
        var g = e.Graphics;
        g.Clear(BackColor);
        ThemeManager.FillRound(g, ClientRectangle, ThemeManager.Scale(this, 10), p.Surface, p.Border);

        if (string.IsNullOrEmpty(Title)) return;

        var header = new Rectangle(Padding.Left, 0, Width - Padding.Horizontal, Padding.Top);
        var titleSize = TextRenderer.MeasureText(Title, ThemeManager.CardTitle);
        TextRenderer.DrawText(g, Title, ThemeManager.CardTitle, header, p.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        if (_note.Length > 0)
        {
            var gap = ThemeManager.Scale(this, 16);
            var noteRect = new Rectangle(header.X + titleSize.Width + gap, 0,
                Math.Max(0, header.Width - titleSize.Width - gap), Padding.Top);
            TextRenderer.DrawText(g, _note, ThemeManager.Small, noteRect, p.TextMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }
}
