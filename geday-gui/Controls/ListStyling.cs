using GedayGui.Theme;

namespace GedayGui.Controls;

/// <summary>
/// Paints a details-view ListView in the current palette (headers, rows, selection), which
/// the native control can't do in dark mode. Works with virtual lists too.
/// </summary>
internal static class ListStyling
{
    /// <param name="textColor">Optional per-cell text color (row index, column index); null = default.</param>
    public static void Apply(ListView lv, Func<int, int, Color?>? textColor = null)
    {
        lv.OwnerDraw = true;
        lv.View = View.Details;
        lv.FullRowSelect = true;
        lv.BorderStyle = BorderStyle.None;

        lv.DrawColumnHeader += (_, e) =>
        {
            var p = ThemeManager.P;
            using (var b = new SolidBrush(p.LogBack)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(p.Border))
                e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                        (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", ThemeManager.SmallBold,
                Rectangle.Inflate(e.Bounds, -8, 0), p.TextMuted, flags);
        };
        lv.DrawItem += (_, _) => { };
        lv.DrawSubItem += (_, e) =>
        {
            var p = ThemeManager.P;
            if (e.Item is null) return;
            var bg = e.Item.Selected ? p.Selection : p.LogBack;
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, e.Bounds);
            var color = textColor?.Invoke(e.ItemIndex, e.ColumnIndex) ?? (e.ColumnIndex == 0 ? p.Text : p.TextMuted);
            var align = e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? e.Item.Text, lv.Font,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 14), e.Bounds.Height),
                color, bg, align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
    }
}
