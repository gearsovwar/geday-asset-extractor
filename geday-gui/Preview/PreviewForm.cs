using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Forms;
using GedayGui.Theme;

namespace GedayGui.Preview;

/// <summary>Large, resizable preview window for one file (image, audio, 3D model).</summary>
internal sealed class PreviewForm : ThemedForm
{
    private readonly PreviewPane _pane = new(compact: false) { Dock = DockStyle.Fill };

    private PreviewForm(PreviewItem item, string? folder, string? note)
    {
        SuspendLayout();
        Text = "Preview — " + item.Name;
        ClientSize = new Size(1080, 760);
        MinimumSize = new Size(560, 420);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(16);
        MainForm.TrySetIcon(this);

        var well = new Well { Dock = DockStyle.Fill, Padding = new Padding(1) };
        well.Controls.Add(_pane);

        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(0, 12, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var hint = item.Kind switch
        {
            PreviewKind.Model => "Drag to orbit · right-drag to pan · scroll to zoom · F frame · W wireframe · Space play/pause",
            PreviewKind.Image => "Scroll to zoom · drag to pan · double-click to fit · R G B A buttons isolate channels",
            PreviewKind.Audio => "Click the waveform to seek · Space play/pause",
            _ => "",
        };
        var info = new MutedLabel(string.Join("  ·  ", new[] { note, hint }.Where(s => !string.IsNullOrEmpty(s))))
        {
            Anchor = AnchorStyles.Left, AutoEllipsis = true,
        };
        bottom.Controls.Add(info, 0, 0);

        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        var show = new FlatButton("Show in folder");
        var close = new FlatButton("Close", ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = Padding.Empty };
        buttons.Controls.Add(show);
        buttons.Controls.Add(close);
        bottom.Controls.Add(buttons, 1, 0);

        Controls.Add(well);
        Controls.Add(bottom);
        CancelButton = close;
        close.Click += (_, _) => Close();
        show.Click += (_, _) => ShowInFolder(item.Path, folder);

        ResumeLayout(false);
        PerformLayout();
        Shown += (_, _) => _pane.Show(item);
    }

    /// <summary>Opens a preview window. Without the WebView2 runtime, images use the simple
    /// image viewer instead. Non-modal: exports keep running while it's open.</summary>
    public static void Open(IWin32Window owner, PreviewItem item, string? folder = null, string? note = null)
    {
        if (!WebPreviewHost.RuntimeAvailable && item.Kind == PreviewKind.Image)
        {
            var legacy = new ImageViewerForm(item.Name, item.Path, note ?? "", folder ?? Path.GetDirectoryName(item.Path) ?? "");
            legacy.FormClosed += (_, _) => legacy.Dispose();
            legacy.Show(owner);
            return;
        }
        var f = new PreviewForm(item, folder, note);
        f.FormClosed += (_, _) => f.Dispose();
        f.Show(owner);
    }

    private static void ShowInFolder(string path, string? folder)
    {
        try
        {
            if (OperatingSystem.IsWindows() && File.Exists(path))
                System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
            else
                Paths.OpenInExplorer(folder ?? Path.GetDirectoryName(path) ?? "");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Show in folder failed: " + ex.Message);
        }
    }
}
