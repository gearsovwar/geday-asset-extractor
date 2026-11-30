using Geday.Shared;
using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Theme;

namespace GedayGui.Forms;

/// <summary>
/// "What changed in this patch": take snapshots of the install (one before each game
/// update), compare any two, browse the differences by folder, save a CSV report, and
/// export only what's new or changed.
/// </summary>
internal sealed class BuildsForm : ThemedForm
{
    private sealed record SnapItem(string Path, BuildSnapshot Header)
    {
        public override string ToString() => $"{Header.Label}  ({Header.FileCount:N0} files)";
    }

    private const string CurrentInstall = "Current install (takes a snapshot now)";

    // Group by 4 levels ("FairlightConcept/Content/Characters/Hero") — the first two are the
    // same for nearly every file, so they're hidden in the label.
    private const int FolderDepth = 4;

    private readonly MainForm _owner;
    private readonly ListView _snaps = new() { Dock = DockStyle.Fill, MultiSelect = false, HideSelection = false };
    private readonly ComboBox _older = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 330 };
    private readonly ComboBox _newer = new() { DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 330 };
    private readonly FlatButton _btnSnapshot = new("Snapshot current install", ButtonKind.Primary);
    private readonly FlatButton _btnDelete = new("Delete");
    private readonly FlatButton _btnCompare = new("Compare", ButtonKind.Primary);
    private readonly FlatButton _btnReport = new("Save report…") { Enabled = false };
    private readonly FlatButton _btnExport = new("Export new + changed", ButtonKind.Primary) { Enabled = false };
    private readonly Card _results = new("Changes");
    private readonly ListView _folders = new() { Dock = DockStyle.Fill, MultiSelect = false, HideSelection = false };
    private readonly ListView _changes = new() { Dock = DockStyle.Fill, VirtualMode = true, HideSelection = false };
    private readonly InputBox _filter = new("Filter paths…");
    private readonly ChipToggle _showAdded = new("Added", true);
    private readonly ChipToggle _showChanged = new("Changed", true);
    private readonly ChipToggle _showRemoved = new("Removed", true);
    private readonly StatusBanner _status = new();

    private BuildSnapshot? _olderSnap, _newerSnap;
    private string? _olderPath;
    private bool _newerIsInstall;
    private SnapshotDiff? _diff;
    private List<FileChange> _view = new();
    private string? _folder; // null = all folders
    private bool _busy;

    public BuildsForm(MainForm owner)
    {
        _owner = owner;
        SuspendLayout();
        Text = "Compare builds";
        ClientSize = new Size(1120, 780);
        MinimumSize = new Size(820, 600);
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        Padding = new Padding(16);
        MainForm.TrySetIcon(this);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        root.Controls.Add(BuildSnapshotsCard(), 0, 0);
        root.Controls.Add(BuildCompareCard(), 0, 1);
        root.Controls.Add(BuildResultsCard(), 0, 2);
        root.Controls.Add(BuildBottom(), 0, 3);

        ResumeLayout(false);
        PerformLayout();

        Load += (_, _) =>
        {
            RefreshSnapshots();
            ShowIntro();
        };
        FormClosing += (_, e) =>
        {
            if (_busy && _owner.Runner.IsRunning) _owner.Runner.Stop();
        };
    }

    /// <summary>Set when the user chose "Export new + changed": the older snapshot to diff against.</summary>
    public string? ExportSincePath { get; private set; }

    private static string SnapshotDir => Path.Combine(AppInfo.LocalDir, "snapshots");

    // ------------------------------------------------------------------ layout

    private Card BuildSnapshotsCard()
    {
        var card = new Card("Snapshots") { Dock = DockStyle.Fill, Note = "Take one before each game update, then compare after it." };
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var well = new Well { Dock = DockStyle.Fill, Padding = new Padding(4), Margin = new Padding(0, 0, 12, 0) };
        _snaps.Columns.Add("Build", 140);
        _snaps.Columns.Add("Taken", 170);
        _snaps.Columns.Add("Files", 110, HorizontalAlignment.Right);
        _snaps.Columns.Add("File", 360);
        ListStyling.Apply(_snaps);
        well.Controls.Add(_snaps);
        t.Controls.Add(well, 0, 0);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false, Margin = Padding.Empty,
        };
        var open = new FlatButton("Open folder", ButtonKind.Ghost);
        foreach (var b in new Control[] { _btnSnapshot, _btnDelete, open })
        {
            b.Width = 210;
            b.Margin = new Padding(0, 0, 0, 8);
            buttons.Controls.Add(b);
        }
        t.Controls.Add(buttons, 1, 0);
        card.Controls.Add(t);

        _btnSnapshot.Click += async (_, _) => await GuardAsync(async () => { await TakeSnapshotAsync(); });
        _btnDelete.Click += (_, _) => DeleteSelected();
        open.Click += (_, _) => { Directory.CreateDirectory(SnapshotDir); Paths.OpenInExplorer(SnapshotDir); };
        _snaps.SelectedIndexChanged += (_, _) => _btnDelete.Enabled = !_busy && _snaps.SelectedItems.Count > 0;
        return card;
    }

    private Card BuildCompareCard()
    {
        var card = new Card { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
        Label Caption(string s) => new FieldLabel(s) { Margin = new Padding(0, 9, 10, 0) };
        _older.Margin = new Padding(0, 4, 16, 0);
        _newer.Margin = new Padding(0, 4, 16, 0);
        _btnCompare.Margin = Padding.Empty;
        row.Controls.AddRange(new Control[] { Caption("OLDER"), _older, Caption("NEWER"), _newer, _btnCompare });
        card.Controls.Add(row);
        _btnCompare.Click += async (_, _) => await GuardAsync(CompareAsync);
        return card;
    }

    private Card BuildResultsCard()
    {
        _results.Dock = DockStyle.Fill;
        var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var filterRow = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 0, 0, 10) };
        filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) filterRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _filter.Dock = DockStyle.Fill;
        _filter.Margin = new Padding(0, 0, 12, 0);
        filterRow.Controls.Add(_filter, 0, 0);
        int col = 1;
        foreach (var chip in new[] { _showAdded, _showChanged, _showRemoved })
        {
            chip.Margin = new Padding(0, 1, col == 3 ? 0 : 8, 0);
            filterRow.Controls.Add(chip, col++, 0);
            chip.CheckedChanged += (_, _) => ApplyView();
        }
        _filter.Inner.TextChanged += (_, _) => ApplyView();
        t.Controls.Add(filterRow, 0, 0);

        var split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 12 };
        split.Size = new Size(1000, 300);
        split.SplitterDistance = 380;
        split.Panel1MinSize = 220;
        split.Panel2MinSize = 300;

        var leftWell = new Well { Dock = DockStyle.Fill, Padding = new Padding(4) };
        _folders.Columns.Add("Folder", 230);
        _folders.Columns.Add("+", 56, HorizontalAlignment.Right);
        _folders.Columns.Add("~", 56, HorizontalAlignment.Right);
        _folders.Columns.Add("−", 56, HorizontalAlignment.Right);
        ListStyling.Apply(_folders, (row, c) => c switch
        {
            1 => ThemeManager.P.Success,
            2 => ThemeManager.P.Warning,
            3 => ThemeManager.P.Error,
            _ => null,
        });
        leftWell.Controls.Add(_folders);
        split.Panel1.Controls.Add(leftWell);

        var rightWell = new Well { Dock = DockStyle.Fill, Padding = new Padding(4) };
        _changes.Columns.Add("Change", 90);
        _changes.Columns.Add("Path", 520);
        _changes.Columns.Add("Old size", 90, HorizontalAlignment.Right);
        _changes.Columns.Add("New size", 90, HorizontalAlignment.Right);
        ListStyling.Apply(_changes, (row, c) =>
        {
            if (c != 0 || row < 0 || row >= _view.Count) return null;
            return _view[row].Kind switch
            {
                ChangeKind.Added => ThemeManager.P.Success,
                ChangeKind.Changed => ThemeManager.P.Warning,
                _ => ThemeManager.P.Error,
            };
        });
        _changes.RetrieveVirtualItem += (_, e) =>
        {
            var c = e.ItemIndex >= 0 && e.ItemIndex < _view.Count ? _view[e.ItemIndex] : null;
            e.Item = c is null
                ? new ListViewItem(new[] { "", "", "", "" })
                : new ListViewItem(new[]
                {
                    c.Kind.ToString(), c.Path,
                    c.OldSize < 0 ? "" : Paths.FormatSize(c.OldSize),
                    c.NewSize < 0 ? "" : Paths.FormatSize(c.NewSize),
                });
        };
        rightWell.Controls.Add(_changes);
        split.Panel2.Controls.Add(rightWell);
        t.Controls.Add(split, 0, 1);

        _folders.SelectedIndexChanged += (_, _) =>
        {
            _folder = _folders.SelectedItems.Count > 0 ? _folders.SelectedItems[0].Tag as string : null;
            ApplyView();
        };

        _results.Controls.Add(t);
        Load += (_, _) =>
        {
            try { split.SplitterDistance = Math.Max(split.Panel1MinSize, ThemeManager.Scale(this, 400)); }
            catch (InvalidOperationException) { /* tiny window */ }
        };
        return _results;
    }

    private Control BuildBottom()
    {
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, Padding = new Padding(0, 12, 0, 0), Margin = Padding.Empty,
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _status.Dock = DockStyle.Fill;
        _status.Margin = new Padding(0, 0, 16, 0);
        t.Controls.Add(_status, 0, 0);

        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        var close = new FlatButton("Close") { DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
        buttons.Controls.AddRange(new Control[] { _btnReport, _btnExport, close });
        t.Controls.Add(buttons, 1, 0);
        CancelButton = close;

        _btnReport.Click += (_, _) => SaveReport();
        _btnExport.Click += (_, _) =>
        {
            if (_olderPath is null || !_newerIsInstall) return;
            ExportSincePath = _olderPath;
            DialogResult = DialogResult.OK;
            Close();
        };
        return t;
    }

    // ------------------------------------------------------------------ snapshots

    private void ShowIntro()
    {
        var count = _snaps.Items.Count;
        _status.Show(count == 0
            ? "No snapshots yet. Take one now; after the next game update, compare it with the current install."
            : count == 1
                ? "Compare your snapshot with the current install to see what changed since it was taken."
                : "Pick two builds and press Compare.", StatusKind.Neutral);
    }

    private void RefreshSnapshots(string? select = null)
    {
        var items = new List<SnapItem>();
        try
        {
            if (Directory.Exists(SnapshotDir))
                foreach (var f in Directory.EnumerateFiles(SnapshotDir, "*" + BuildSnapshot.FileExtension))
                {
                    try { items.Add(new SnapItem(f, BuildSnapshot.ReadHeader(f))); }
                    catch (Exception ex) { AppLog.Warn($"Unreadable snapshot {f}: {ex.Message}"); }
                }
        }
        catch (IOException ex)
        {
            AppLog.Warn("Snapshot folder unreadable: " + ex.Message);
        }
        items.Sort((a, b) => b.Header.CreatedUtc.CompareTo(a.Header.CreatedUtc)); // newest first

        _snaps.BeginUpdate();
        _snaps.Items.Clear();
        foreach (var s in items)
        {
            var row = new ListViewItem(new[]
            {
                s.Header.Build, s.Header.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                s.Header.FileCount.ToString("N0"), Path.GetFileName(s.Path),
            }) { Tag = s.Path };
            _snaps.Items.Add(row);
            if (s.Path == select) row.Selected = true;
        }
        _snaps.EndUpdate();
        _btnDelete.Enabled = _snaps.SelectedItems.Count > 0;

        // Older: saved snapshots (default the newest). Newer: the install, then saved ones.
        var keepOlder = (_older.SelectedItem as SnapItem)?.Path;
        _older.Items.Clear();
        _newer.Items.Clear();
        _newer.Items.Add(CurrentInstall);
        foreach (var s in items)
        {
            _older.Items.Add(s);
            _newer.Items.Add(s);
        }
        var olderIx = items.FindIndex(s => s.Path == keepOlder);
        if (_older.Items.Count > 0) _older.SelectedIndex = olderIx >= 0 ? olderIx : 0;
        _newer.SelectedIndex = 0;
        _btnCompare.Enabled = !_busy && _older.Items.Count > 0;
    }

    private async Task<string?> TakeSnapshotAsync()
    {
        if (_owner.Runner.IsRunning) { _status.Show("Another run is active — stop it first.", StatusKind.Warning); return null; }
        var paks = Paths.ResolvePaksDir(_owner.InstallDir);
        if (paks is null) { _status.Show("Pick the game install folder in the main window first.", StatusKind.Error); return null; }

        Directory.CreateDirectory(SnapshotDir);
        var file = Path.Combine(SnapshotDir, $"snapshot_{DateTime.Now:yyyy-MM-dd_HHmmss}{BuildSnapshot.FileExtension}");
        SetBusy(true);
        _status.Show("Taking a snapshot of the install (reads the container tables; usually under a minute)…", StatusKind.Busy);
        RunResult r;
        try
        {
            r = await _owner.Runner.RunAsync(new[] { "--snapshot", file, "--game", paks });
        }
        finally
        {
            SetBusy(false);
        }
        if (IsDisposed) return null;
        if (!r.Started) { _status.Show(r.StartError!, StatusKind.Error); return null; }
        if (r.Cancelled) { _status.Show("Snapshot cancelled.", StatusKind.Neutral); return null; }
        if (r.ExitCode != 0 || !File.Exists(file))
        {
            _status.Show($"The snapshot failed (exit code {r.ExitCode}). See the main window's Activity log.", StatusKind.Error);
            return null;
        }
        RefreshSnapshots(select: file);
        _status.Show("Snapshot saved: " + Path.GetFileName(file), StatusKind.Success);
        return file;
    }

    private void DeleteSelected()
    {
        if (_snaps.SelectedItems.Count == 0 || _snaps.SelectedItems[0].Tag is not string path) return;
        var ok = MessageBox.Show(this, $"Delete the snapshot {Path.GetFileName(path)}?", "Delete snapshot",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (ok != DialogResult.Yes) return;
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Show("Couldn't delete it: " + ex.Message, StatusKind.Error);
            return;
        }
        RefreshSnapshots();
        ShowIntro();
    }

    // ------------------------------------------------------------------ compare

    private async Task CompareAsync()
    {
        if (_older.SelectedItem is not SnapItem older) { _status.Show("Take a snapshot first.", StatusKind.Warning); return; }

        string? newerPath;
        var useInstall = _newer.SelectedItem is string;
        if (useInstall)
        {
            newerPath = await TakeSnapshotAsync();
            if (newerPath is null) return;
        }
        else
        {
            newerPath = (_newer.SelectedItem as SnapItem)?.Path;
        }
        if (newerPath is null) return;
        if (string.Equals(newerPath, older.Path, StringComparison.OrdinalIgnoreCase))
        {
            _status.Show("Pick two different builds.", StatusKind.Warning);
            return;
        }

        SetBusy(true);
        _status.Show("Comparing…", StatusKind.Busy);
        try
        {
            var olderPath = older.Path;
            var (o, n, d) = await Task.Run(() =>
            {
                var o = BuildSnapshot.Read(olderPath);
                var n = BuildSnapshot.Read(newerPath);
                return (o, n, SnapshotDiff.Compare(o, n));
            });
            if (IsDisposed) return;
            (_olderSnap, _newerSnap, _diff, _olderPath, _newerIsInstall) = (o, n, d, olderPath, useInstall);
        }
        catch (InvalidDataException ex)
        {
            _status.Show("A snapshot file is damaged: " + ex.Message, StatusKind.Error);
            return;
        }
        finally
        {
            SetBusy(false);
        }

        ShowDiff();
    }

    private void ShowDiff()
    {
        if (_diff is null || _olderSnap is null || _newerSnap is null) return;
        _results.Note = $"{_olderSnap.Label}  →  {_newerSnap.Label}";

        _folders.BeginUpdate();
        _folders.Items.Clear();
        _folders.Items.Add(new ListViewItem(new[] { "All folders", $"{_diff.Added:N0}", $"{_diff.Changed:N0}", $"{_diff.Removed:N0}" }) { Tag = null });
        foreach (var f in _diff.ByFolder(FolderDepth))
            _folders.Items.Add(new ListViewItem(new[] { ShortFolder(f.Folder), $"{f.Added:N0}", $"{f.Changed:N0}", $"{f.Removed:N0}" }) { Tag = f.Folder });
        _folders.EndUpdate();
        _folder = null;
        ApplyView();

        var total = _diff.Changes.Count;
        if (total == 0)
        {
            _status.Show("No differences — these two builds have identical files.", StatusKind.Success);
        }
        else
        {
            var exportHint = _newerIsInstall
                ? " Export new + changed extracts just those, using the asset types ticked in the main window."
                : " To export them, compare against the current install.";
            _status.Show($"{_diff.Added:N0} added, {_diff.Changed:N0} changed, {_diff.Removed:N0} removed." + exportHint,
                StatusKind.Success);
        }
        UpdateButtons();
    }

    private void ApplyView()
    {
        if (_diff is null) return;
        var needle = _filter.Inner.Text.Trim();
        _view = _diff.Changes.Where(c =>
                (c.Kind != ChangeKind.Added || _showAdded.Checked) &&
                (c.Kind != ChangeKind.Changed || _showChanged.Checked) &&
                (c.Kind != ChangeKind.Removed || _showRemoved.Checked) &&
                (_folder is null || SnapshotDiff.FolderKey(c.Path, FolderDepth).Equals(_folder, StringComparison.OrdinalIgnoreCase)) &&
                (needle.Length == 0 || c.Path.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _changes.VirtualListSize = _view.Count;
        _changes.Invalidate();
        var shown = _view.Count == _diff.Changes.Count ? "" : $" · showing {_view.Count:N0}";
        _results.Note = $"{_olderSnap?.Label}  →  {_newerSnap?.Label}{shown}";
    }

    /// <summary>"FairlightConcept/Content/Characters/Hero" → "Characters/Hero".</summary>
    private static string ShortFolder(string folder)
    {
        var i = folder.IndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
        return i > 0 && i + 9 < folder.Length ? folder[(i + 9)..] : folder;
    }

    private void SaveReport()
    {
        if (_diff is null || _olderSnap is null || _newerSnap is null) return;
        using var dlg = new SaveFileDialog
        {
            Title = "Save change report",
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"changes_{_olderSnap.Build}_to_{_newerSnap.Build}.csv",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            _diff.WriteCsv(dlg.FileName, _olderSnap, _newerSnap);
            _status.Show("Report saved: " + dlg.FileName, StatusKind.Success);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Show("Couldn't save the report: " + ex.Message, StatusKind.Error);
        }
    }

    // ------------------------------------------------------------------ state

    private void SetBusy(bool busy)
    {
        if (IsDisposed) return;
        _busy = busy;
        _btnSnapshot.Enabled = !busy;
        _btnCompare.Enabled = !busy && _older.Items.Count > 0;
        _btnDelete.Enabled = !busy && _snaps.SelectedItems.Count > 0;
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        _btnReport.Enabled = !_busy && _diff is not null && _diff.Changes.Count > 0;
        _btnExport.Enabled = !_busy && _diff is not null && _newerIsInstall &&
                             _diff.Changes.Any(c => c.Kind != ChangeKind.Removed);
    }

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppLog.Error("Compare builds action failed", ex);
            _status.Show("Something went wrong: " + ex.Message, StatusKind.Error);
            SetBusy(false);
        }
    }
}
