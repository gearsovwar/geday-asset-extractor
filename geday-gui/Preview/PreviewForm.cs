using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Forms;
using GedayGui.Theme;

namespace GedayGui.Preview;

/// <summary>Large, resizable preview window for one file (image, audio, 3D model).</summary>
internal sealed class PreviewForm : ThemedForm
{
    private readonly PreviewPane _pane = new(compact: false) { Dock = DockStyle.Fill };
    private readonly ProgressBar _busy = new()
    {
        Dock = DockStyle.Top, Height = 5, Style = ProgressBarStyle.Marquee,
        MarqueeAnimationSpeed = 28, Visible = false,
    };

    /// <summary>Options for the "view animation on..." dropdown: a label and the mesh path to bake
    /// onto (null = bare skeleton). Paired with a rebuild callback that re-exports and returns the
    /// new preview item.</summary>
    public sealed record AnimMeshChoice(string Label, string? MeshPath);

    private PreviewForm(PreviewItem item, string? folder, string? note,
        IReadOnlyList<AnimMeshChoice>? animChoices, Func<string?, Task<PreviewItem?>>? rebuild,
        string dropdownLabel)
    {
        SuspendLayout();
        Text = "Preview, " + item.Name;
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
        if (animChoices is { Count: > 0 } && rebuild is not null)
        {
            var combo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 240, DropDownWidth = 460,
                Margin = new Padding(0, 0, 8, 0), FlatStyle = FlatStyle.Flat,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 20,
                BackColor = ThemeManager.P.Input, ForeColor = ThemeManager.P.Text,
            };
            // Owner-draw so the item text is readable on the dark theme (a plain DropDownList
            // renders its list items with system colors and they come out invisible / as blobs).
            combo.DrawItem += (_, e) =>
            {
                if (e.Index < 0) return;
                var selected = (e.State & DrawItemState.Selected) != 0;
                using var bg = new SolidBrush(selected ? ThemeManager.P.Accent : ThemeManager.P.Input);
                e.Graphics.FillRectangle(bg, e.Bounds);
                using var fg = new SolidBrush(selected ? ThemeManager.P.OnAccent : ThemeManager.P.Text);
                e.Graphics.DrawString(combo.Items[e.Index].ToString(), e.Font ?? combo.Font, fg,
                    e.Bounds.X + 4, e.Bounds.Y + 2);
            };
            foreach (var c in animChoices) combo.Items.Add(c.Label);
            combo.SelectedIndex = 0;
            combo.SelectedIndexChanged += async (_, _) =>
            {
                if (_rebuilding) return;
                _rebuilding = true;
                combo.Enabled = false;
                var choice = animChoices[combo.SelectedIndex];
                var prevText = Text;
                Text = "Preview, rendering " + choice.Label + "…";
                _busy.Visible = true;
                try
                {
                    var next = await rebuild(choice.MeshPath);
                    if (!IsDisposed && next is not null) _pane.Show(next);
                    else if (!IsDisposed)
                        MessageBox.Show(this, "Couldn't render " + choice.Label +
                            ". It may be incompatible, or the exporter is busy. See the main window's Activity log.",
                            "Preview", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { AppLog.Warn("anim preview rebuild failed: " + ex.Message); }
                finally { if (!IsDisposed) { combo.Enabled = true; Text = prevText; _busy.Visible = false; } _rebuilding = false; }
            };
            buttons.Controls.Add(new MutedLabel(dropdownLabel) { Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 6, 0) });
            buttons.Controls.Add(combo);
        }
        var show = new FlatButton("Show in folder");
        var close = new FlatButton("Close", ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = Padding.Empty };
        buttons.Controls.Add(show);
        buttons.Controls.Add(close);
        bottom.Controls.Add(buttons, 1, 0);

        Controls.Add(well);
        Controls.Add(bottom);
        Controls.Add(_busy);
        CancelButton = close;
        close.Click += (_, _) => Close();
        show.Click += (_, _) => ShowInFolder(item.Path, folder);

        ResumeLayout(false);
        PerformLayout();
        Shown += (_, _) => _pane.Show(item);
    }

    private bool _rebuilding;

    /// <summary>Opens a preview window. Without the WebView2 runtime, images use the simple
    /// image viewer instead. Non-modal: exports keep running while it's open. When
    /// <paramref name="animChoices"/>/<paramref name="rebuild"/> are given, a "View as:" dropdown
    /// lets the user play an animation on a bare skeleton or on a chosen character mesh.</summary>
    public static void Open(IWin32Window owner, PreviewItem item, string? folder = null, string? note = null,
        IReadOnlyList<AnimMeshChoice>? animChoices = null, Func<string?, Task<PreviewItem?>>? rebuild = null,
        string dropdownLabel = "View as:")
    {
        if (!WebPreviewHost.RuntimeAvailable && item.Kind == PreviewKind.Image)
        {
            var legacy = new ImageViewerForm(item.Name, item.Path, note ?? "", folder ?? Path.GetDirectoryName(item.Path) ?? "");
            legacy.FormClosed += (_, _) => legacy.Dispose();
            legacy.Show(owner);
            return;
        }
        var f = new PreviewForm(item, folder, note, animChoices, rebuild, dropdownLabel);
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
