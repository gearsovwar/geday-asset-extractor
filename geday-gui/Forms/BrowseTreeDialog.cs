using Geday.Shared;
using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Preview;
using GedayGui.Theme;

namespace GedayGui.Forms;

/// <summary>
/// A file browser inside the pak: folder tree on the left, the folder's assets on the right
/// with check boxes for export, thumbnails, and a larger single-file preview.
/// The index comes from ONE `--list-files` pass (container records only, no loads) and is
/// kept in memory, so browsing after that is instant.
/// </summary>
internal sealed class BrowseTreeDialog : ThemedForm
{
    private readonly record struct AssetItem(string Path, string Name, long Size);

    private const int ExportBatchSize = 100;
    private const int MaxThumbsPerFolder = 250;
    private static readonly string[] FileCats = { "--textures", "--meshes", "--animations", "--audio", "--maps", "--images" };

    private readonly MainForm _owner;
    private readonly TreeView _tree = new()
    {
        Dock = DockStyle.Fill, HideSelection = false, ItemHeight = 24, BorderStyle = BorderStyle.None,
        ShowLines = false, FullRowSelect = true,
    };
    private readonly ListView _files = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false,
        BorderStyle = BorderStyle.None, OwnerDraw = true,
    };
    private readonly InputBox _txtJump = new("Jump to folder…");
    private readonly InputBox _txtFind = new("Filter files in this folder…");
    private readonly MutedLabel _lblInfo = new();
    private readonly StatusBanner _status = new();
    private readonly FlatButton _btnExport = new("Export checked", ButtonKind.Primary);
    private readonly FlatButton _btnPreview = new("Preview larger");
    private readonly FlatButton _btnClose = new("Close") { DialogResult = DialogResult.Cancel };
    private readonly SlimProgressBar _progress = new();
    private readonly System.Windows.Forms.Timer _ticker = new() { Interval = 300 };

    private readonly Dictionary<string, SortedSet<string>> _children = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<AssetItem>> _index = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _idxLock = new();

    // Thumbnails: the exporter's --thumbs stream feeds a 32px image list; results persist
    // in the cache folder so revisiting a folder paints instantly.
    private readonly ImageList _thumbs = new() { ColorDepth = System.Windows.Forms.ColorDepth.Depth32Bit, ImageSize = new Size(32, 32) };
    private readonly Dictionary<string, int> _kindImg = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _thumbImg = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ListViewItem> _shown = new(StringComparer.OrdinalIgnoreCase);
    // Checked pak paths. Kept outside the ListView so ticks survive switching folders and
    // the owner-drawn check boxes never fight the native ones.
    private readonly HashSet<string> _checked = new(StringComparer.OrdinalIgnoreCase);
    private string _thumbDir = "";
    private bool _thumbRun;
    private string? _sessionCacheDir;

    private int _indexedCount;  // FILE lines parsed so far (interlocked)
    private int _shownCount;
    private bool _indexed;
    private bool _busy;
    private string _paks = "";
    private string _curDir = "";

    public BrowseTreeDialog(MainForm owner)
    {
        _owner = owner;
        SuspendLayout();
        Text = "Browse pak";
        ClientSize = new Size(1120, 700);
        MinimumSize = new Size(760, 480);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(16);
        MainForm.TrySetIcon(this);

        // ---- left: folder tree
        var treeCard = new Card("Folders") { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var treeWell = new Well { Dock = DockStyle.Fill, Padding = new Padding(4) };
        treeWell.Controls.Add(_tree);
        _txtJump.Dock = DockStyle.Top;
        var jumpGap = new Panel { Dock = DockStyle.Top, Height = 10 };
        treeCard.Controls.Add(treeWell);
        treeCard.Controls.Add(jumpGap);
        treeCard.Controls.Add(_txtJump);

        // ---- right: file list
        var filesCard = new Card("Files") { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var filesWell = new Well { Dock = DockStyle.Fill, Padding = new Padding(4) };
        filesWell.Controls.Add(_files);
        _txtFind.Dock = DockStyle.Top;
        _lblInfo.Dock = DockStyle.Top;
        _lblInfo.AutoSize = false;
        _lblInfo.Height = 30;
        _lblInfo.TextAlign = ContentAlignment.MiddleLeft;
        _lblInfo.Text = "Reading the pak index…";
        filesCard.Controls.Add(filesWell);
        filesCard.Controls.Add(_lblInfo);
        filesCard.Controls.Add(_txtFind);

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 12 };
        split.Size = new Size(1080, 520);
        split.SplitterDistance = 340;
        split.Panel1MinSize = 200;
        split.Panel2MinSize = 360;
        split.Panel1.Controls.Add(treeCard);
        split.Panel2.Controls.Add(filesCard);

        // ---- bottom: status + actions
        var bottom = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(0, 12, 0, 0),
        };
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _progress.Dock = DockStyle.Fill;
        _progress.Margin = new Padding(0, 5, 16, 5);
        bottom.Controls.Add(_progress, 0, 0);
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.Add(_btnExport);
        buttons.Controls.Add(_btnPreview);
        buttons.Controls.Add(_btnClose);
        _btnClose.Margin = Padding.Empty;
        bottom.Controls.Add(buttons, 1, 0);
        _status.Dock = DockStyle.Fill;
        bottom.Controls.Add(_status, 0, 1);
        bottom.SetColumnSpan(_status, 2);

        Controls.Add(split);
        Controls.Add(bottom);
        CancelButton = _btnClose;

        SetupFileList();

        _btnExport.Click += async (_, _) => await GuardAsync(ExportSelectedAsync);
        _btnPreview.Click += async (_, _) => await GuardAsync(PreviewLargerAsync);
        _files.DoubleClick += async (_, _) => await GuardAsync(PreviewLargerAsync);
        _btnClose.Click += (_, _) => Close();

        _tree.BeforeExpand += (_, e) =>
        {
            if (e.Node is not { } n || n.Nodes.Count != 1 || (string?)n.Nodes[0].Tag != "") return;
            n.Nodes.Clear();
            var full = (string)n.Tag!;
            if (_children.TryGetValue(full, out var kids))
                foreach (var seg in kids) n.Nodes.Add(MakeNode(seg, full + "/" + seg));
        };
        _tree.AfterSelect += (_, e) =>
        {
            if (_busy) return;
            if (e.Node?.Tag is string t && t.Length > 0) { _curDir = t; ShowFiles(t); }
        };
        _txtFind.Inner.TextChanged += (_, _) => { if (!_busy) ShowFiles(_curDir); };
        _txtJump.Inner.TextChanged += (_, _) => ShowJumpDirs(_txtJump.Inner.Text.Trim());
        _ticker.Tick += (_, _) =>
        {
            int n = Interlocked.Exchange(ref _indexedCount, 0) + _shownCount;
            if (n != _shownCount) { _shownCount = n; _lblInfo.Text = $"Reading the pak index… {n:N0} files"; }
        };

        ThemeManager.StyleTree(_tree);
        ResumeLayout(false);
        PerformLayout();

        Load += async (_, _) => await GuardAsync(BuildIndexAsync);
        FormClosing += (_, _) =>
        {
            _ticker.Stop();
            if (_busy || _thumbRun) _owner.Runner.Stop();
            if (_sessionCacheDir is not null) Paths.TryDeleteDir(_sessionCacheDir);
        };
    }

    // Permanent cache when enabled; otherwise a session folder wiped when the dialog closes.
    private string CacheDir => _owner.Settings.CacheEnabled
        ? AppInfo.CacheDir
        : _sessionCacheDir ??= Path.Combine(AppInfo.TempDir, "thumbs-" + DateTime.Now.Ticks);

    private void SetupFileList()
    {
        _files.SmallImageList = _thumbs;
        _files.Columns.Add("File", 460);
        _files.Columns.Add("Kind", 110);
        _files.Columns.Add("Size", 90, HorizontalAlignment.Right);

        // System-blue selection and white headers fight the dark theme, so the list
        // paints itself. Item.Selected is authoritative (e.ItemState lies during bulk updates).
        _files.DrawItem += (_, _) => { };
        _files.DrawColumnHeader += (_, e) =>
        {
            var p = ThemeManager.P;
            using (var b = new SolidBrush(p.LogBack)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(p.Border)) e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            var r = Rectangle.Inflate(e.Bounds, -8, 0);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                        (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", ThemeManager.SmallBold, r, p.TextMuted, flags);
        };
        _files.DrawSubItem += (_, e) =>
        {
            var p = ThemeManager.P;
            var it = e.Item;
            if (it is null) return;
            var b = e.Bounds;
            bool sel = it.Selected;
            var bg = sel ? p.Selection : p.LogBack;
            using (var br = new SolidBrush(bg)) e.Graphics.FillRectangle(br, b);
            int x = b.X;
            if (e.ColumnIndex == 0)
            {
                // check box
                int cb = ThemeManager.Scale(_files, 16);
                var box = new Rectangle(x + 6, b.Y + (b.Height - cb) / 2, cb, cb);
                bool on = IsChecked(it);
                ThemeManager.FillRound(e.Graphics, box, ThemeManager.Scale(_files, 4),
                    on ? p.Accent : p.Input, on ? p.Accent : p.BorderStrong);
                if (on)
                {
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using var pen = new Pen(p.OnAccent, 2f);
                    e.Graphics.DrawLines(pen, new[]
                    {
                        new PointF(box.X + cb * 0.25f, box.Y + cb * 0.52f),
                        new PointF(box.X + cb * 0.43f, box.Y + cb * 0.70f),
                        new PointF(box.X + cb * 0.76f, box.Y + cb * 0.32f),
                    });
                    e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
                }
                x = box.Right + 6;
                if (it.ImageIndex >= 0 && it.ImageIndex < _thumbs.Images.Count)
                {
                    var img = _thumbs.Images[it.ImageIndex];
                    int ih = Math.Min(img.Height, b.Height - 2);
                    e.Graphics.DrawImage(img, x, b.Y + (b.Height - ih) / 2, ih, ih);
                    x += ih + 6;
                }
            }
            var text = e.SubItem?.Text ?? it.Text;
            var rect = new Rectangle(x + 2, b.Y, Math.Max(0, b.Right - x - 8), b.Height);
            var color = e.ColumnIndex == 0 ? p.Text : p.TextMuted;
            var align = e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, text, _files.Font, rect, color, bg,
                align | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        // Check boxes: click the box, or select rows and press Space (Ctrl+A selects all).
        _files.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || _busy) return;
            var hit = _files.HitTest(e.Location);
            if (hit.Item is null) return;
            int cbRight = hit.Item.Bounds.X + 6 + ThemeManager.Scale(_files, 16) + 4;
            if (e.X <= cbRight) Toggle(new[] { hit.Item });
        };
        _files.KeyDown += (_, e) =>
        {
            if (_busy) return;
            if (e.KeyCode == Keys.Space)
            {
                e.SuppressKeyPress = true;
                Toggle(_files.SelectedItems.Cast<ListViewItem>().ToList());
            }
            else if (e.KeyCode == Keys.A && e.Control)
            {
                e.SuppressKeyPress = true;
                _files.BeginUpdate();
                foreach (ListViewItem i in _files.Items) i.Selected = true;
                _files.EndUpdate();
            }
        };
    }

    private bool IsChecked(ListViewItem item) => item.Tag is string p && _checked.Contains(p);

    /// <summary>Toggles a set of rows together: if any is unchecked, all become checked.</summary>
    private void Toggle(IReadOnlyCollection<ListViewItem> items)
    {
        if (items.Count == 0) return;
        bool check = items.Any(i => !IsChecked(i));
        foreach (var i in items)
        {
            if (i.Tag is not string p) continue;
            if (check) _checked.Add(p); else _checked.Remove(p);
            _files.Invalidate(i.Bounds);
        }
        InfoSummary();
    }

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppLog.Error("Browse dialog action failed", ex);
            _status.Show("Something went wrong: " + ex.Message, StatusKind.Error);
            SetUiBusy(false);
        }
    }

    private TreeNode MakeNode(string seg, string full)
    {
        var n = new TreeNode(seg) { Tag = full };
        if (_children.ContainsKey(full)) n.Nodes.Add(new TreeNode { Tag = "" });
        return n;
    }

    // ------------------------------------------------------------------ index

    private async Task BuildIndexAsync()
    {
        if (_owner.Runner.IsRunning)
        {
            _status.Show("An export is already running, stop it first, then reopen this window.", StatusKind.Warning);
            return;
        }
        _paks = Paths.ResolvePaksDir(_owner.InstallDir) ?? "";
        if (_paks.Length == 0)
        {
            _status.Show("Pick the game install folder in the main window first.", StatusKind.Error);
            return;
        }

        _ticker.Start();
        SetUiBusy(true);
        _status.Show("Reading the container index (no assets are loaded, this takes a moment)…", StatusKind.Busy);
        RunResult r;
        try
        {
            r = await _owner.Runner.RunAsync(new[] { "--list-files", "--game", _paks }, line =>
            {
                if (!line.StartsWith("FILE|", StringComparison.Ordinal)) return;
                var p1 = line.IndexOf('|');
                var p2 = line.LastIndexOf('|');
                if (p2 <= p1) return;
                var path = line[(p1 + 1)..p2];
                if (!long.TryParse(line[(p2 + 1)..], out var size)) size = 0;
                var slash = path.LastIndexOf('/');
                var dir = slash < 0 ? "" : path[..slash];
                var name = slash < 0 ? path : path[(slash + 1)..];
                lock (_idxLock)
                {
                    if (!_index.TryGetValue(dir, out var lst)) _index[dir] = lst = new List<AssetItem>();
                    lst.Add(new AssetItem(path, name, size));
                }
                Interlocked.Increment(ref _indexedCount);
            });
        }
        finally
        {
            _ticker.Stop();
            SetUiBusy(false);
        }
        if (IsDisposed) return;

        if (!r.Started || r.ExitCode != 0 || _index.Count == 0)
        {
            _status.Show(r.StartError ?? $"Could not read the pak listing (exporter exit code {r.ExitCode}).", StatusKind.Error);
            return;
        }

        long total;
        lock (_idxLock)
        {
            foreach (var (dir, lst) in _index)
            {
                lst.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
                var cur = "";
                foreach (var seg in dir.Split('/', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parent = cur;
                    cur = cur.Length == 0 ? seg : cur + "/" + seg;
                    if (!_children.TryGetValue(parent, out var set))
                        _children[parent] = set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                    set.Add(seg);
                }
            }
            total = _index.Values.Sum(l => (long)l.Count);
        }

        _indexed = true;
        ShowRoots();
        _status.Show($"Indexed {total:N0} files in {_index.Count:N0} folders. Pick a folder, tick files, then export or preview.", StatusKind.Neutral);
        _lblInfo.Text = "Select a folder on the left.";
    }

    private void ShowRoots()
    {
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        if (_children.TryGetValue("", out var roots))
            foreach (var seg in roots) _tree.Nodes.Add(MakeNode(seg, seg));
        _tree.EndUpdate();
    }

    // Flat search results, capped, clicking a result is as good as the tree.
    private void ShowJumpDirs(string needle)
    {
        if (needle.Length == 0) { ShowRoots(); return; }
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        int shown = 0;
        List<string> keys;
        lock (_idxLock) keys = _index.Keys.ToList();
        foreach (var dir in keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (!dir.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
            _tree.Nodes.Add(new TreeNode(dir) { Tag = dir });
            if (++shown >= 300) break;
        }
        _tree.EndUpdate();
    }

    private void ShowFiles(string dir)
    {
        _files.BeginUpdate();
        _files.Items.Clear();
        List<AssetItem> items;
        lock (_idxLock) items = _index.TryGetValue(dir, out var lst) ? lst : new List<AssetItem>();

        var needle = _txtFind.Inner.Text.Trim();
        _shown.Clear();
        foreach (var it in items)
        {
            if (needle.Length > 0 && !it.Name.Contains(needle, StringComparison.OrdinalIgnoreCase)) continue;
            var item = new ListViewItem(new[] { it.Name, KindFromPath(it.Path), Paths.FormatSize(it.Size) }) { Tag = it.Path };
            item.ImageIndex = PaintThumb(it.Path);
            _files.Items.Add(item);
            _shown[it.Path] = item;
        }
        _files.EndUpdate();
        if (_files.SelectedIndices.Count > 0) _files.SelectedIndices.Clear();
        InfoSummary();
        _ = GuardAsync(() => RunThumbsAsync(dir));
    }

    // "412 files · 21.7 MB, 3 checked"
    private void InfoSummary()
    {
        int listed = _files.Items.Count, selected = _checked.Count;
        long total = 0;
        lock (_idxLock)
            if (_index.TryGetValue(_curDir, out var lst))
                foreach (var it in lst) total += it.Size;
        _lblInfo.Text = listed == 0
            ? "Empty folder"
            : $"{_curDir}, {listed:N0} files · {Paths.FormatSize(total)}" +
              (selected > 0 ? $" · {selected:N0} checked in total" : " · click a box or press Space to check files");
    }

    private static string KindFromPath(string p)
    {
        var ext = Path.GetExtension(p).ToLowerInvariant();
        if (ext == ".umap") return "map";
        if (ext is ".ogg" or ".wav" or ".wem" or ".bnk") return "audio";
        if (p.Contains("/Meshes/", StringComparison.OrdinalIgnoreCase) ||
            p.Contains("/Geometry/", StringComparison.OrdinalIgnoreCase)) return "mesh source";
        return ext == ".uasset" ? "asset" : "file";
    }

    // ------------------------------------------------------------------ thumbnails

    private int PaintThumb(string path)
    {
        if (_thumbImg.TryGetValue(path, out var hit)) return hit;
        var name = Paths.ThumbName(path);
        var small = Path.Combine(CacheDir, name + "_64.png");
        var full = Path.Combine(CacheDir, name + ".png");
        var src = File.Exists(small) ? small : File.Exists(full) ? full : null;
        if (src is not null && TryAddThumb(path, src, full) is { } ix) return ix;
        return KindIcon(KindFromPath(path));
    }

    /// <summary>Loads <paramref name="src"/> into the image list. When only the 192px file
    /// exists, a 64px copy is written next to it so later visits read ~2 KB.</summary>
    private int? TryAddThumb(string path, string src, string fullFile)
    {
        try
        {
            using var raw = new Bitmap(src);
            if (src == fullFile) Ensure64(path, raw);
            var ix = _thumbs.Images.Count;
            _thumbs.Images.Add(new Bitmap(raw, new Size(32, 32)));
            _thumbImg[path] = ix;
            return ix;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OutOfMemoryException)
        {
            return null; // unreadable cache file: fall back to the kind icon
        }
    }

    private void Ensure64(string path, Bitmap from)
    {
        try
        {
            var small = Path.Combine(CacheDir, Paths.ThumbName(path) + "_64.png");
            if (File.Exists(small)) return;
            using var b = new Bitmap(from, new Size(64, 64));
            b.Save(small, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            // cache write is an optimisation only
        }
    }

    private int KindIcon(string kind)
    {
        if (_kindImg.TryGetValue(kind, out var idx)) return idx;
        var color = kind switch
        {
            "texture" => Color.FromArgb(58, 134, 196),
            "mesh" or "mesh source" => Color.FromArgb(140, 104, 196),
            "material" => Color.FromArgb(112, 118, 136),
            "audio" => Color.FromArgb(214, 142, 52),
            "map" => Color.FromArgb(70, 160, 104),
            "animation" => Color.FromArgb(196, 90, 104),
            "blueprint" => Color.FromArgb(80, 112, 196),
            _ => Color.FromArgb(96, 100, 108),
        };
        var glyph = kind switch
        {
            "texture" => "T", "mesh" or "mesh source" => "M", "material" => "m", "audio" => "♪",
            "map" => "W", "animation" => "A", "blueprint" => "B", "unloaded" => "?", _ => "•",
        };
        var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            ThemeManager.FillRound(g, new Rectangle(3, 3, 26, 26), 7, Palette.Blend(color, Color.Black, 0.85));
            using var font = new Font(ThemeManager.UiBold.FontFamily, 12f, FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, glyph, font, new Rectangle(3, 3, 26, 26), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        _kindImg[kind] = _thumbs.Images.Count;
        _thumbs.Images.Add(bmp);
        return _kindImg[kind];
    }

    private static string KindLabel(string kind) => kind == "unloaded" ? "unreadable" : kind;

    // One --thumbs run for the folder on screen: streams THUMB lines back and each one
    // repaints its row as it lands. Cached thumbnails are never re-requested.
    private async Task RunThumbsAsync(string dir)
    {
        if (!_indexed || _owner.Runner.IsRunning && !_thumbRun) return;
        var uncached = _shown.Keys
            .Where(p => p.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase) &&
                        !File.Exists(Path.Combine(CacheDir, Paths.ThumbName(p) + ".png")))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Take(MaxThumbsPerFolder)
            .ToList();
        if (_thumbRun && _thumbDir == dir) return;
        if (_thumbRun)
        {
            // A different folder is still generating: cancel it, this one wins.
            _owner.Runner.Stop();
            for (int i = 0; i < 40 && _owner.Runner.IsRunning; i++) await Task.Delay(50);
            if (_owner.Runner.IsRunning) return;
        }
        if (uncached.Count == 0) return;

        _thumbDir = dir;
        _thumbRun = true;
        try
        {
            Directory.CreateDirectory(CacheDir);
            if (_owner.Settings.CacheEnabled) Paths.PruneCache(_owner.Settings.CacheLimitMb);

            var args = new List<string> { "--thumbs", "--game", _paks, "--out", CacheDir, "--thumb-size", "192" };
            if (File.Exists(_owner.MappingsPath)) { args.Add("--mappings"); args.Add(_owner.MappingsPath); }
            foreach (var p in uncached) { args.Add("--filter"); args.Add(p); }

            await _owner.Runner.RunAsync(args, line =>
            {
                if (!line.StartsWith("THUMB|", StringComparison.Ordinal)) return;
                var parts = line.Split('|', 5);
                if (parts.Length < 4) return;
                var (path, png, kind) = (parts[1], parts[2], parts[3]);
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke(new Action(() => ApplyThumb(path, png, kind)));
                }
                catch (InvalidOperationException)
                {
                    // window closed mid-run
                }
            });
        }
        finally
        {
            // If the folder changed while we were running, the newer run owns the flag.
            if (_thumbDir == dir) _thumbRun = false;
        }
    }

    private void ApplyThumb(string path, string png, string kind)
    {
        if (IsDisposed || !_shown.TryGetValue(path, out var row) || row.Index < 0) return;
        int ix = -1;
        if (png.Length > 0 && File.Exists(png))
            ix = _thumbImg.TryGetValue(path, out var known) ? known : TryAddThumb(path, png, png) ?? -1;
        row.ImageIndex = ix >= 0 ? ix : KindIcon(kind);
        if (row.SubItems.Count > 1) row.SubItems[1].Text = KindLabel(kind);
    }

    // ------------------------------------------------------------------ export / preview

    private List<string> CheckedPaths() => _checked.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

    private List<string> BaseArgs(string outDir)
    {
        var args = new List<string> { "--game", _paks, "--out", outDir };
        if (File.Exists(_owner.MappingsPath)) { args.Add("--mappings"); args.Add(_owner.MappingsPath); }
        args.AddRange(FileCats);
        return args;
    }

    private async Task ExportSelectedAsync()
    {
        var paths = CheckedPaths();
        if (paths.Count == 0) { _status.Show("Check at least one file in the list (click its box or press Space).", StatusKind.Warning); return; }
        if (_owner.Runner.IsRunning && !_thumbRun) { _status.Show("Stop the other run first.", StatusKind.Warning); return; }
        if (_thumbRun) { _owner.Runner.Stop(); for (int i = 0; i < 40 && _owner.Runner.IsRunning; i++) await Task.Delay(50); }

        string runOut;
        try { runOut = Paths.CreateRunFolder(_owner.OutputDir, "browse"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _status.Show("Can't create the output folder: " + ex.Message, StatusKind.Error);
            return;
        }

        SetUiBusy(true);
        int done = 0, failedBatches = 0, batch = 0, nBatches = (paths.Count + ExportBatchSize - 1) / ExportBatchSize;
        bool cancelled = false;
        try
        {
            for (int i = 0; i < paths.Count && !IsDisposed; i += ExportBatchSize)
            {
                batch++;
                var args = BaseArgs(runOut);
                var slice = paths.GetRange(i, Math.Min(ExportBatchSize, paths.Count - i));
                foreach (var p in slice) { args.Add("--filter"); args.Add(p); }
                _status.Show($"Exporting checked files, batch {batch} of {nBatches} (the pak remounts for each batch)…", StatusKind.Busy);
                _progress.SetProgress(done, paths.Count);
                var r = await _owner.Runner.RunAsync(args);
                if (!r.Started) { _status.Show(r.StartError!, StatusKind.Error); return; }
                if (r.Cancelled) { cancelled = true; break; }
                if (r.ExitCode != 0) failedBatches++;
                done += slice.Count;
            }
        }
        finally
        {
            SetUiBusy(false);
        }
        if (IsDisposed) return;
        _progress.SetProgress(done, Math.Max(1, paths.Count));

        if (cancelled)
            _status.Show($"Stopped after {done} files. Output: {runOut}", StatusKind.Warning);
        else if (failedBatches > 0)
            _status.Show($"Exported {done} files; {failedBatches} batch(es) reported errors, see the main window's Activity log. Output: {runOut}", StatusKind.Error);
        else
            _status.Show($"Done, {done} files exported to {runOut}", StatusKind.Success);
        if (_owner.Settings.OpenAfterExport && failedBatches == 0 && !cancelled)
            Paths.OpenInExplorer(runOut);
    }

    private async Task PreviewLargerAsync()
    {
        var path = _files.SelectedItems.Cast<ListViewItem>().FirstOrDefault()?.Tag as string
                   ?? _files.FocusedItem?.Tag as string
                   ?? CheckedPaths().FirstOrDefault();
        if (path is null) { _status.Show("Select or tick one file to preview.", StatusKind.Warning); return; }
        if (_owner.Runner.IsRunning && !_thumbRun) { _status.Show("Stop the other run first.", StatusKind.Warning); return; }
        if (_thumbRun) { _owner.Runner.Stop(); for (int i = 0; i < 40 && _owner.Runner.IsRunning; i++) await Task.Delay(50); }

        var bigOut = Path.Combine(AppInfo.TempDir, "preview-" + DateTime.Now.Ticks);
        Directory.CreateDirectory(bigOut);
        SetUiBusy(true);
        _status.Show("Rendering a full-size preview…", StatusKind.Busy);
        RunResult r;
        try
        {
            var args = BaseArgs(bigOut);
            // Preview animations as a playable animated-skeleton .glb (the viewer can't show
            // a .ueanim). Harmless for non-animation assets.
            args.Add("--anim-preview");
            AddWeaponTextureSize(args, path);
            args.Add("--filter");
            args.Add(path);
            r = await _owner.Runner.RunAsync(args);
        }
        finally
        {
            SetUiBusy(false);
        }
        if (IsDisposed) return;

        // Show the most useful thing the export produced: a model (with its textures), else
        // the biggest image, else audio. Fall back to the cached thumbnail.
        string? file = null, source = "";
        if (Directory.Exists(bigOut))
        {
            file = PreviewItem.BestOf(Directory.EnumerateFiles(bigOut, "*", SearchOption.AllDirectories)
                .Where(f => !f.EndsWith(".log", StringComparison.OrdinalIgnoreCase)));
            if (file is not null) source = "full export";
        }
        if (file is null)
        {
            var cached = Path.Combine(CacheDir, Paths.ThumbName(path) + ".png");
            if (File.Exists(cached)) { file = cached; source = "small mip (full export produced no file)"; }
        }

        if (file is null)
        {
            // Animations export as .ueanim (for Blender) and can't be shown in the viewer.
            // Give a useful note instead of a blank "nothing previewable".
            bool producedAnim = Directory.Exists(bigOut) &&
                Directory.EnumerateFiles(bigOut, "*", SearchOption.AllDirectories)
                    .Any(f => f.EndsWith(".ueanim", StringComparison.OrdinalIgnoreCase)
                           || f.EndsWith(".psa", StringComparison.OrdinalIgnoreCase));
            if (producedAnim)
            {
                _status.Show("This is an animation. Animations can't be previewed here, " +
                             "tick it and use Export to save the .ueanim (for Blender).", StatusKind.Neutral);
                return;
            }
            var note = !r.Started ? r.StartError! : r.ExitCode != 0
                ? "The export failed, see the main window's Activity log."
                : "This asset produced nothing previewable.";
            _status.Show("Nothing to preview. " + note, r.ExitCode != 0 ? StatusKind.Error : StatusKind.Neutral);
            return;
        }

        var item = PreviewItem.FromFile(file);
        _status.Show($"Preview open: {item.Name}", StatusKind.Neutral);

        // If this is an animation (the preview glb carries a clip), offer a "View as:" dropdown
        // to play it on a bare skeleton or on a chosen character body mesh.
        if (item.Kind == PreviewKind.Model && GlbHasAnimation(file))
        {
            var choices = BuildAnimMeshChoices(path);
            PreviewForm.Open(this, item, bigOut, $"{Path.GetFileNameWithoutExtension(path)} · animation",
                choices, mesh => RebuildAnimPreviewAsync(path, mesh, bigOut));
        }
        // GeometryCollection weapons (destruction meshes): offer a "Skin:" dropdown of the real
        // Versus weapon skins (Golden, Acidic, Eclipse, ...) that swap the weapon's materials.
        else if (item.Kind == PreviewKind.Model && IsGeometryCollection(path)
                 && BuildGcSkinChoices(path) is { Count: > 1 } skinChoices)
        {
            PreviewForm.Open(this, item, bigOut, $"{Path.GetFileNameWithoutExtension(path)} · {source}",
                skinChoices, skin => RebuildGcSkinAsync(path, skin, bigOut), "Skin:");
        }
        else
        {
            PreviewForm.Open(this, item, bigOut, $"{Path.GetFileNameWithoutExtension(path)} · {source}");
        }
    }

    private static bool IsGeometryCollection(string path) =>
        path.Contains("GeometryCollection", StringComparison.OrdinalIgnoreCase);

    /// <summary>Pin the weapon-skin preview texture size from the dedicated setting. BaseArgs omits
    /// --mesh-texture-size (that setting is for batch exports), so weapon GC previews would otherwise
    /// use the exporter's 2048 default. 0 = full size, which the exporter accepts.</summary>
    private void AddWeaponTextureSize(List<string> args, string path)
    {
        if (!IsGeometryCollection(path)) return;
        args.Add("--mesh-texture-size");
        args.Add(_owner.Settings.WeaponTextureSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The Versus weapon skins for this weapon, as a preview "Skin:" list. Skins live at
    /// ".../Weapons/Skins/&lt;Skin&gt;/WS_&lt;Weapon&gt;_&lt;Skin&gt;"; the weapon token is the GC's
    /// weapon folder (e.g. "Shotgun"). First entry is the default (no skin). Index-only, no loading.</summary>
    private List<PreviewForm.AnimMeshChoice> BuildGcSkinChoices(string gcPath)
    {
        var choices = new List<PreviewForm.AnimMeshChoice> { new("Default (as shipped)", null) };

        // GC lives in ".../Weapons/<Faction>/<Weapon>/<Variant>/<file>"; the weapon folder is two up.
        var dir = gcPath.Contains('/') ? gcPath[..gcPath.LastIndexOf('/')] : gcPath;
        if (!dir.Contains('/')) return choices;
        var weaponDir = dir[..dir.LastIndexOf('/')];
        var token = weaponDir.Contains('/') ? weaponDir[(weaponDir.LastIndexOf('/') + 1)..] : weaponDir;
        if (token.Length == 0) return choices;

        var prefix = "WS_" + token + "_";
        var skins = _index.Values.SelectMany(v => v)
            .Where(a => a.Path.Contains("/Weapons/Skins/", StringComparison.OrdinalIgnoreCase)
                        && a.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                        && a.Name.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var s in skins)
        {
            var name = Path.GetFileNameWithoutExtension(s);
            var label = name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name[prefix.Length..] : name;
            choices.Add(new PreviewForm.AnimMeshChoice(label,
                s.EndsWith(".uasset", StringComparison.OrdinalIgnoreCase) ? s[..^7] : s));
        }
        return choices;
    }

    private async Task<PreviewItem?> RebuildGcSkinAsync(string gcPath, string? skinPath, string outDir)
    {
        if (_owner.Runner.IsRunning && !_thumbRun) return null;
        if (_thumbRun) { _owner.Runner.Stop(); for (int i = 0; i < 40 && _owner.Runner.IsRunning; i++) await Task.Delay(50); }

        Directory.CreateDirectory(outDir);
        try
        {
            foreach (var old in Directory.EnumerateFiles(outDir, "*.glb", SearchOption.AllDirectories))
                try { File.Delete(old); } catch { /* may be locked by the viewer; ignore */ }
        }
        catch { }

        var args = BaseArgs(outDir);
        args.Add("--filter"); args.Add(gcPath);
        AddWeaponTextureSize(args, gcPath);
        if (!string.IsNullOrEmpty(skinPath)) { args.Add("--gc-skin"); args.Add(skinPath); }

        var r = await _owner.Runner.RunAsync(args);
        if (!r.Started || r.ExitCode != 0 || !Directory.Exists(outDir)) return null;
        var glb = PreviewItem.BestOf(Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)));
        return glb is null ? null : PreviewItem.FromFile(glb);
    }

    private static bool GlbHasAnimation(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var br = new BinaryReader(fs);
            if (br.ReadUInt32() != 0x46546C67u) return false; // "glTF"
            br.ReadUInt32(); br.ReadUInt32();                 // version, total length
            uint chunkLen = br.ReadUInt32(); br.ReadUInt32();  // JSON chunk length + type
            var json = System.Text.Encoding.UTF8.GetString(br.ReadBytes((int)Math.Min(chunkLen, 8 * 1024 * 1024)));
            return json.Contains("\"animations\"", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    private const int MaxAnimMeshChoices = 120;

    /// <summary>Meshes to offer in the preview "View as:" list for the given animation. Prefers the
    /// skeleton index (only meshes that actually share the clip's skeleton, doors/props included);
    /// falls back to the character-body name heuristic when the index hasn't been built yet.</summary>
    private List<PreviewForm.AnimMeshChoice> BuildAnimMeshChoices(string animPath)
    {
        var choices = new List<PreviewForm.AnimMeshChoice> { new("Skeleton only", null) };

        var idx = SkeletonIndexFile.Load(SkeletonIndexFile.PathIn(AppInfo.CacheDir));
        if (idx is not null)
        {
            // Index built: trust it. An empty result means nothing shares the skeleton, so the
            // list is just "Skeleton only" rather than a pile of meshes that would T-pose.
            foreach (var m in idx.CompatibleMeshes(animPath).Take(MaxAnimMeshChoices))
                choices.Add(new PreviewForm.AnimMeshChoice(Path.GetFileNameWithoutExtension(m.Name), m.Path));
            return choices;
        }

        // No index yet: fall back to the old name heuristic so the feature still works. Build the
        // skeleton index (header button) for accurate, update-proof matches.
        var bodies = _index.Values.SelectMany(v => v)
            .Where(IsCharacterBodyMesh)
            .Select(a => a.Path)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Take(MaxAnimMeshChoices)
            .ToList();
        foreach (var b in bodies)
            choices.Add(new PreviewForm.AnimMeshChoice(Path.GetFileNameWithoutExtension(b), b));
        return choices;
    }

    // Reuse the ORIGINAL preview folder (already mapped to a working virtual host) for every
    // re-bake. Mapping a brand-new folder after the page has loaded is what caused WebView2 to
    // report "failed to fetch" for the mesh glb. Only the filename changes; the host stays good.
    // Sub-parts, non-skeletal assets and non-biped creatures that shouldn't be preview targets.
    private static readonly string[] BodyExclude =
    {
        "GeometryCollection", "GoreSkel", "GoreSettings", "GoreCollection", "MeshCapCollection",
        "CtrlRig", "Skeleton", "_PPBP", "Hair", "Armor", "Chains", "_Guns", "ShoulderPad",
        "Weakspot", "Geo_Crowd", "_Turret", "_Cine", "ProtoGP01",
        // non-biped creatures (their skeletons won't match a biped clip)
        "Brumak", "Corpser", "Reaver", "Nemacyst", "Nemecyst", "Ticker", "Wretch", "Seeder",
        "Spore", "Flooder", "Snatcher", "Leviathan", "Kryll", "Bloodmount", "Serapede",
        "Rockworm", "Polyp", "BroodShifter", "Animal", "Crow", "Rat",
    };

    /// <summary>True for a character skeletal mesh body worth offering as a preview target.
    /// Covers COG/Hero/Civilian ("...Body_GP01") and biped Locust ("Locust_..._GP01"), by name and
    /// size only (no loading). The real skeleton-compatibility check happens at bake time.</summary>
    private static bool IsCharacterBodyMesh(AssetItem a)
    {
        if (a.Size <= 500_000 || !a.Path.Contains("/characters/", StringComparison.OrdinalIgnoreCase))
            return false;
        var n = a.Name;
        foreach (var ex in BodyExclude)
            if (n.Contains(ex, StringComparison.OrdinalIgnoreCase)) return false;
        // CamelCase "Body" = the humanoid body meshes; "_body_d/_nmr" lower-case names are textures.
        if (n.Contains("Body", StringComparison.Ordinal)) return true;
        // Locust characters are a single "Locust_<name>_GP01" skeletal mesh (no separate Body).
        if (n.StartsWith("Locust_", StringComparison.OrdinalIgnoreCase)
            && n.EndsWith("_GP01.uasset", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private async Task<PreviewItem?> RebuildAnimPreviewAsync(string animPath, string? meshPath, string outDir)
    {
        if (_owner.Runner.IsRunning && !_thumbRun) return null;
        if (_thumbRun) { _owner.Runner.Stop(); for (int i = 0; i < 40 && _owner.Runner.IsRunning; i++) await Task.Delay(50); }

        Directory.CreateDirectory(outDir);
        // Clear old preview glbs so there's exactly one to pick afterwards.
        try
        {
            foreach (var old in Directory.EnumerateFiles(outDir, "*.glb", SearchOption.AllDirectories))
                try { File.Delete(old); } catch { /* may be locked by the viewer; ignore */ }
        }
        catch { }

        var args = BaseArgs(outDir);
        args.Add("--anim-preview");
        if (!string.IsNullOrEmpty(meshPath))
        {
            args.Add("--anim-mesh"); args.Add(meshPath);
            args.Add("--anim-quality"); args.Add(_owner.Settings.AnimPreviewHighQuality ? "high" : "fast");
        }
        args.Add("--filter");
        args.Add(animPath);

        var r = await _owner.Runner.RunAsync(args);
        if (!r.Started || r.ExitCode != 0 || !Directory.Exists(outDir)) return null;
        var glb = PreviewItem.BestOf(Directory.EnumerateFiles(outDir, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)));
        return glb is null ? null : PreviewItem.FromFile(glb);
    }

    private void SetUiBusy(bool b)
    {
        if (IsDisposed) return;
        _busy = b;
        _btnExport.Enabled = !b;
        _btnPreview.Enabled = !b;
        _tree.Enabled = !b;
        _files.Enabled = !b;
        _progress.Busy = b;
        _files.Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _ticker.Dispose();
            _thumbs.Dispose();
        }
        base.Dispose(disposing);
    }
}
