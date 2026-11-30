using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Theme;

namespace GedayGui.Forms;

/// <summary>Large preview: fit-to-window, wheel zoom, drag to pan.</summary>
internal sealed class ImageViewerForm : ThemedForm
{
    private readonly Image? _img;
    private readonly PictureBox _pic = new() { SizeMode = PictureBoxSizeMode.Zoom };
    private readonly Panel _host = new() { Dock = DockStyle.Fill, AutoScroll = true };
    private readonly MutedLabel _info = new();
    private double _zoom; // 0 = fit

    public ImageViewerForm(string asset, string pngPath, string source, string outDir)
    {
        SuspendLayout();
        Text = "Preview — " + Path.GetFileNameWithoutExtension(asset);
        ClientSize = new Size(1000, 720);
        MinimumSize = new Size(560, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(16);
        MainForm.TrySetIcon(this);

        try
        {
            // Load through a copy so the file isn't locked while the window is open.
            using var fs = File.OpenRead(pngPath);
            using var tmp = Image.FromStream(fs);
            _img = new Bitmap(tmp);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OutOfMemoryException)
        {
            AppLog.Warn("Preview could not be opened: " + ex.Message);
        }
        _pic.Image = _img;

        var well = new Well { Dock = DockStyle.Fill, Padding = new Padding(1) };
        well.Controls.Add(_host);
        _host.Controls.Add(_pic);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(0, 12, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var px = _img is null ? "could not be decoded" : $"{_img.Width} × {_img.Height} px";
        _info.Text = $"{Path.GetFileNameWithoutExtension(asset)}  ·  {px}" +
                     (source.Length > 0 ? "  ·  " + source : "") + "  ·  scroll to zoom, drag to pan";
        _info.Anchor = AnchorStyles.Left;
        _info.AutoEllipsis = true;
        bottom.Controls.Add(_info, 0, 0);

        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        var fit = new FlatButton("Fit");
        var actual = new FlatButton("100%");
        var folder = new FlatButton("Show folder");
        var close = new FlatButton("Close", ButtonKind.Primary) { DialogResult = DialogResult.OK };
        close.Margin = Padding.Empty;
        buttons.Controls.AddRange(new Control[] { fit, actual, folder, close });
        bottom.Controls.Add(buttons, 1, 0);

        Controls.Add(well);
        Controls.Add(bottom);
        AcceptButton = close;
        CancelButton = close;

        fit.Click += (_, _) => SetZoom(0);
        actual.Click += (_, _) => SetZoom(1);
        folder.Click += (_, _) => Paths.OpenInExplorer(Directory.Exists(outDir) ? outDir : Path.GetDirectoryName(pngPath) ?? "");

        MouseEventHandler wheel = (_, e) =>
        {
            if (_img is null) return;
            double z = _zoom == 0 ? FitScale() : _zoom;
            z *= e.Delta > 0 ? 1.2 : 1 / 1.2;
            SetZoom(Math.Clamp(z, 0.05, 16));
        };
        _pic.MouseWheel += wheel;
        _host.MouseWheel += wheel;
        _host.Resize += (_, _) => { if (_zoom == 0) SetZoom(0); };

        // drag to pan when zoomed in
        Point? dragStart = null;
        Point origin = Point.Empty;
        _pic.MouseDown += (_, _) =>
        {
            if (_zoom == 0) return;
            dragStart = Cursor.Position;
            origin = _host.AutoScrollPosition;
            _pic.Focus();
            _pic.Cursor = Cursors.SizeAll;
        };
        _pic.MouseMove += (_, _) =>
        {
            if (dragStart is not { } start) return;
            _host.AutoScrollPosition = new Point(-origin.X - (Cursor.Position.X - start.X), -origin.Y - (Cursor.Position.Y - start.Y));
        };
        _pic.MouseUp += (_, _) => { dragStart = null; _pic.Cursor = Cursors.Default; };

        ResumeLayout(false);
        PerformLayout();
        Shown += (_, _) => SetZoom(0);
    }

    private double FitScale() =>
        _img is null ? 1 : Math.Min(_host.ClientSize.Width / (double)_img.Width, _host.ClientSize.Height / (double)_img.Height);

    private void SetZoom(double level)
    {
        _zoom = level;
        if (_img is null) return;
        if (_zoom <= 0)
        {
            _pic.Location = Point.Empty;
            _pic.Size = _host.ClientSize;
            _host.AutoScrollMinSize = Size.Empty;
        }
        else
        {
            var size = new Size((int)(_img.Width * _zoom), (int)(_img.Height * _zoom));
            _pic.Size = size;
            _host.AutoScrollMinSize = size;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _pic.Image = null;
            _img?.Dispose();
        }
        base.Dispose(disposing);
    }
}
