using System.Text;
using Geday.Shared;
using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Preview;
using GedayGui.Theme;

namespace GedayGui.Forms;

internal sealed class MainForm : ThemedForm
{
    // Category chip -> exporter flag. Order = display order.
    private readonly ChipToggle _chkTextures = new("Textures");
    private readonly ChipToggle _chkMeshes = new("Meshes");
    private readonly ChipToggle _chkAnimations = new("Animations");
    private readonly ChipToggle _chkAudio = new("Audio");
    private readonly ChipToggle _chkMaps = new("Maps");
    private readonly ChipToggle _chkText = new("Text");
    private readonly ChipToggle _chkRaw = new("Raw .uasset");
    private readonly ChipToggle _chkImages = new("Images only");

    private readonly InputBox _inInstall = new("Folder that contains the game (or its Paks folder)");
    private readonly InputBox _inMappings = new("Mappings.usmap or .jmap for this build");
    private readonly InputBox _inOut = new();
    private readonly InputBox _inFilter = new("e.g. characters/hero/, empty = everything");
    private readonly DotLabel _paksStatus = new();

    private readonly FlatButton _btnVerify = new("Verify mappings");
    private readonly FlatButton _btnExtract = new("Extract", ButtonKind.Primary);
    private readonly FlatButton _btnStop = new("Stop", ButtonKind.Danger) { Enabled = false };
    private readonly SlimProgressBar _progress = new();
    private readonly MutedLabel _lblProgress = new();
    private readonly StatusBanner _status = new();

    private readonly Card _logCard = new("Activity");
    private readonly Card _previewCard = new("Latest export");
    private readonly RichTextBox _log = new();
    private readonly PreviewPane _preview = new(compact: true) { Dock = DockStyle.Fill };
    private readonly FlatButton _btnOpenPreview = new("Open larger", ButtonKind.Ghost) { Enabled = false };
    private readonly SplitContainer _split = new();
    private readonly ToolTip _tips = new() { InitialDelay = 400, AutoPopDelay = 12000 };

    private readonly GuiSettings _settings;
    private readonly ExporterRunner _runner;
    private readonly System.Windows.Forms.Timer _uiTimer = new() { Interval = 65 };

    // Lines currently shown in the log, so a theme switch can repaint them in new colors.
    private readonly Queue<string> _shownLines = new();
    private const int MaxShownLines = 4000;

    private long _previewSwapTick = -10_000;

    // Verification is tied to the exact install + mappings pair it was run against.
    private string? _verifiedKey;

    public MainForm(GuiSettings settings)
    {
        _settings = settings;
        _runner = new ExporterRunner(() => _settings.Parallelism);
        _runner.BusyChanged += SetBusy;

        SuspendLayout();
        Text = $"{AppInfo.Name} {AppInfo.Version}";
        ClientSize = new Size(1100, 800);
        MinimumSize = new Size(920, 700);
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(20, 10, 20, 18);
        KeyPreview = true;
        TrySetIcon(this);

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);

        root.Controls.Add(BuildHeader(), 0, 0);

        var top = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2, RowCount = 1, Margin = Padding.Empty,
        };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var source = BuildSourceCard();
        source.Margin = new Padding(0, 0, 6, 12);
        var selection = BuildSelectionCard();
        selection.Margin = new Padding(6, 0, 0, 12);
        top.Controls.Add(source, 0, 0);
        top.Controls.Add(selection, 1, 0);
        root.Controls.Add(top, 0, 1);

        root.Controls.Add(BuildRunCard(), 0, 2);
        root.Controls.Add(BuildOutputArea(), 0, 3);

        // Signature line: small, right-aligned, can't be missed when you want it.
        var footer = new MutedLabel("made by gearsovwar")
        {
            Dock = DockStyle.Fill,
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight,
            Margin = new Padding(0, 2, 0, 0),
        };
        root.Controls.Add(footer, 0, 4);

        ResumeLayout(false);
        PerformLayout();

        LoadFromSettings();
        _uiTimer.Tick += OnUiTick;
        _uiTimer.Start();
        Shown += (_, _) => RefreshInstallStatus(save: false);
        Shown += (_, _) => WarnIfBundleIncomplete();
    }

    // One-time startup check for the files the exporter needs (Oodle you supply, the rest ship in
    // the zip). Warn, don't block: the user can still use whatever does work.
    private void WarnIfBundleIncomplete()
    {
        var missing = RuntimeCheck.Scan();
        if (missing.Count == 0) return;

        var blocks = missing.Select(m => $"- {m.File}\n    {m.Impact}\n    {m.Fix}");
        MessageBox.Show(this,
            "Some files the exporter needs are missing:\n\n" + string.Join("\n\n", blocks),
            "Missing files", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ------------------------------------------------------------------ layout

    private Control BuildHeader()
    {
        var header = new HeaderBar { Dock = DockStyle.Fill };
        var builds = new FlatButton("Compare builds", ButtonKind.Ghost);
        builds.Click += (_, _) => OpenBuilds();
        _tips.SetToolTip(builds, "Snapshot the install, see what a patch changed, export only the new files (Ctrl+D)");
        header.AddAction(builds);
        var skel = new FlatButton("Build skeleton index", ButtonKind.Ghost);
        skel.Click += async (_, _) => await GuardAsync(RunSkeletonIndexAsync);
        _tips.SetToolTip(skel, "Scan skeletal meshes + animations so the animation preview only offers " +
            "characters that can play a clip. Re-run after a game update to pick up new characters.");
        header.AddAction(skel);
        var browse = new FlatButton("Browse pak…", ButtonKind.Ghost);
        browse.Click += (_, _) => OpenBrowser();
        var settings = new FlatButton("Settings", ButtonKind.Ghost);
        settings.Click += (_, _) => OpenSettings();
        _tips.SetToolTip(browse, "Explore the pak file by file, preview and export single assets (Ctrl+B)");
        _tips.SetToolTip(settings, "Theme, threads, preview cache (Ctrl+,)");
        header.AddAction(browse);
        header.AddAction(settings);
        return header;
    }

    private static TableLayoutPanel FieldGrid()
    {
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return t;
    }

    /// <summary>Caption row, then the input with its buttons to the right. Each input row
    /// is its own little grid so every field stretches right up to its own buttons.</summary>
    private static void AddField(TableLayoutPanel t, string caption, Control input, params Control[] buttons)
    {
        AddSpanning(t, new FieldLabel(caption));

        var row = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1 + buttons.Length, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        input.Dock = DockStyle.Fill;
        input.Margin = new Padding(0, 0, buttons.Length > 0 ? 8 : 0, 0);
        row.Controls.Add(input, 0, 0);
        for (int i = 0; i < buttons.Length; i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            buttons[i].Margin = new Padding(0, 0, i == buttons.Length - 1 ? 0 : 6, 0);
            row.Controls.Add(buttons[i], i + 1, 0);
        }
        AddSpanning(t, row);
    }

    private static void AddSpanning(TableLayoutPanel t, Control c)
    {
        int row = t.RowStyles.Count;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        c.Dock = DockStyle.Fill;
        t.Controls.Add(c, 0, row);
    }

    private Card BuildSourceCard()
    {
        var card = new Card("Source") { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var t = FieldGrid();

        var browseInstall = new FlatButton("Browse…");
        browseInstall.Click += (_, _) => PickFolder(_inInstall, "Select the game install folder", () => RefreshInstallStatus(save: true));
        AddField(t, "GAME INSTALL", _inInstall, browseInstall);
        _paksStatus.Margin = new Padding(2, 6, 0, 2);
        AddSpanning(t, _paksStatus);

        var browseMappings = new FlatButton("Browse…");
        browseMappings.Click += (_, _) => PickMappings();
        AddField(t, "MAPPINGS", _inMappings, browseMappings);

        var browseOut = new FlatButton("Browse…");
        browseOut.Click += (_, _) => PickFolder(_inOut, "Select the output folder", SaveFields);
        var openOut = new FlatButton("Open", ButtonKind.Ghost);
        openOut.Click += (_, _) => Paths.OpenInExplorer(_inOut.Inner.Text);
        _tips.SetToolTip(openOut, "Open the output folder in Explorer");
        AddField(t, "OUTPUT FOLDER", _inOut, browseOut, openOut);

        _inInstall.Inner.Leave += (_, _) => RefreshInstallStatus(save: true);
        _inMappings.Inner.Leave += (_, _) => SaveFields();
        _inOut.Inner.Leave += (_, _) => SaveFields();

        card.Controls.Add(t);
        return card;
    }

    private Card BuildSelectionCard()
    {
        var card = new Card("What to extract") { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        var t = FieldGrid();

        var caption = new FieldLabel("ASSET TYPES");
        AddSpanning(t, caption);

        var chips = new TableLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, RowCount = 3, Margin = new Padding(0, 0, 0, 2),
        };
        for (int i = 0; i < 3; i++) chips.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
        var all = AllChips();
        for (int i = 0; i < all.Length; i++)
        {
            all[i].Dock = DockStyle.Fill;
            all[i].Margin = new Padding(0, 0, i % 3 == 2 ? 0 : 8, 8);
            chips.Controls.Add(all[i], i % 3, i / 3);
        }
        AddSpanning(t, chips);

        _tips.SetToolTip(_chkTextures, "Textures and materials → PNG (materials also get a JSON description)");
        _tips.SetToolTip(_chkMeshes, "Static and skeletal meshes → glTF 2.0 (.glb)");
        _tips.SetToolTip(_chkAnimations, "Skeletal animations → .ueanim (needs CUE4Parse-Natives next to the exe; see the README)");
        _tips.SetToolTip(_chkAudio, "Wwise audio → .wav via vgmstream (English by default)");
        _tips.SetToolTip(_chkMaps, "Level files → raw .umap copies");
        _tips.SetToolTip(_chkText, "In-game text (item, weapon, map, achievement names) → one CSV per language");
        _tips.SetToolTip(_chkRaw, "Every package as a raw .uasset copy (large)");
        _tips.SetToolTip(_chkImages, "Only image textures → PNG. Fastest way to get pictures; turns the other types off.");

        // "Images only" is exclusive: combining --images with --textures silently re-adds
        // every material JSON the user asked to skip.
        MakeExclusive(_chkImages, _chkTextures, _chkMeshes, _chkAnimations, _chkAudio, _chkMaps, _chkRaw);

        var pick = new FlatButton("Pick…");
        pick.Click += async (_, _) => await GuardAsync(PickFilterFolderAsync);
        _tips.SetToolTip(pick, "Choose a folder from the pak's directory tree");
        var clear = new FlatButton("Clear", ButtonKind.Ghost);
        clear.Click += (_, _) => _inFilter.Inner.Clear();
        AddField(t, "PATH FILTER", _inFilter, pick, clear);
        AddSpanning(t, new MutedLabel("Only paths containing this text are extracted. Pick… lists the pak's folders.")
        {
            Margin = new Padding(0, 6, 0, 0),
        });

        card.Controls.Add(t);
        return card;
    }

    private Card BuildRunCard()
    {
        var card = new Card { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        card.Margin = new Padding(0, 0, 0, 12);
        var t = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3, Margin = Padding.Empty,
        };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            Margin = new Padding(0, 0, 16, 0),
        };
        _btnExtract.Width = 120;
        buttons.Controls.Add(_btnExtract);
        buttons.Controls.Add(_btnVerify);
        buttons.Controls.Add(_btnStop);
        _btnStop.Margin = Padding.Empty;
        t.Controls.Add(buttons, 0, 0);

        _progress.Dock = DockStyle.Fill;
        _progress.Margin = new Padding(0, 5, 12, 5);
        t.Controls.Add(_progress, 1, 0);

        _lblProgress.Anchor = AnchorStyles.Right;
        _lblProgress.Margin = Padding.Empty;
        _lblProgress.Text = "Idle";
        t.Controls.Add(_lblProgress, 2, 0);

        _status.Dock = DockStyle.Fill;
        t.Controls.Add(_status, 0, 1);
        t.SetColumnSpan(_status, 3);

        _tips.SetToolTip(_btnExtract, "Start extracting into a new timestamped folder (Ctrl+E)");
        _tips.SetToolTip(_btnVerify, "Check that the mappings file parses this game build (F5)");
        _btnVerify.Click += async (_, _) => await GuardAsync(RunVerifyAsync);
        _btnExtract.Click += async (_, _) => await GuardAsync(RunExtractAsync);
        _btnStop.Click += (_, _) => _runner.Stop();

        card.Controls.Add(t);
        return card;
    }

    private Control BuildOutputArea()
    {
        // NB: give the SplitContainer real geometry before touching the MinSizes,
        // setting a MinSize above the default SplitterDistance throws.
        _split.Dock = DockStyle.Fill;
        _split.Size = new Size(1000, 320);
        _split.SplitterDistance = 680;
        _split.Panel1MinSize = 320;
        _split.Panel2MinSize = 240;
        _split.FixedPanel = FixedPanel.Panel2;
        _split.SplitterWidth = 12;
        _split.Margin = Padding.Empty;

        _logCard.Dock = DockStyle.Fill;
        _logCard.Margin = Padding.Empty;
        var logWell = new Well { Dock = DockStyle.Fill };
        _log.Dock = DockStyle.Fill;
        _log.ReadOnly = true;
        _log.BorderStyle = BorderStyle.None;
        _log.Font = ThemeManager.Mono;
        _log.WordWrap = false;
        _log.DetectUrls = false;
        _log.HideSelection = false;
        logWell.Controls.Add(_log);
        _logCard.Controls.Add(logWell);
        _split.Panel1.Controls.Add(_logCard);

        _previewCard.Dock = DockStyle.Fill;
        _previewCard.Margin = Padding.Empty;
        var previewWell = new Well { Dock = DockStyle.Fill, Padding = new Padding(1) };
        previewWell.Controls.Add(_preview);
        _btnOpenPreview.Dock = DockStyle.Bottom;
        _btnOpenPreview.Margin = Padding.Empty;
        _tips.SetToolTip(_btnOpenPreview, "Open the latest export in a large viewer (zoom, channels, orbit, play)");
        _btnOpenPreview.Click += (_, _) =>
        {
            if (_preview.Current.Kind != PreviewKind.Empty)
                PreviewForm.Open(this, _preview.Current);
        };
        var gap = new Panel { Dock = DockStyle.Bottom, Height = 8 };
        _previewCard.Controls.Add(previewWell);
        _previewCard.Controls.Add(gap);
        _previewCard.Controls.Add(_btnOpenPreview);
        _split.Panel2.Controls.Add(_previewCard);

        Load += (_, _) =>
        {
            // Preview rail ~300px wide at any window size.
            try { _split.SplitterDistance = Math.Max(_split.Panel1MinSize, _split.Width - ThemeManager.Scale(this, 312)); }
            catch (InvalidOperationException) { /* window smaller than both minimums */ }
        };
        return _split;
    }

    private ChipToggle[] AllChips() => new[] { _chkTextures, _chkMeshes, _chkAnimations, _chkAudio, _chkMaps, _chkText, _chkRaw, _chkImages };

    private static readonly string[] ChipFlags = { "textures", "meshes", "animations", "audio", "maps", "text", "raw", "images" };

    private static void MakeExclusive(CheckBox leader, params CheckBox[] followers)
    {
        var busy = false;
        leader.CheckedChanged += (_, _) =>
        {
            if (busy) return;
            busy = true;
            if (leader.Checked) foreach (var f in followers) f.Checked = false;
            busy = false;
        };
        foreach (var f in followers)
            f.CheckedChanged += (_, _) =>
            {
                if (busy) return;
                busy = true;
                if (f.Checked) leader.Checked = false;
                busy = false;
            };
    }

    // ------------------------------------------------------------------ settings <-> fields

    internal GuiSettings Settings => _settings;
    internal ExporterRunner Runner => _runner;
    internal string InstallDir => _inInstall.Inner.Text.Trim();
    internal string MappingsPath => _inMappings.Inner.Text.Trim();
    internal string OutputDir => string.IsNullOrWhiteSpace(_inOut.Inner.Text) ? Paths.DefaultOutputDir : _inOut.Inner.Text.Trim();

    internal void SetOutputDir(string dir) => _inOut.Inner.Text = dir;

    internal void SetFilter(string filter)
    {
        _inFilter.Inner.Text = filter;
        ShowStatus($"Filter set to {filter}, extraction covers this subtree only.", StatusKind.Neutral);
    }

    private void LoadFromSettings()
    {
        _inInstall.Inner.Text = _settings.InstallDir;
        _inMappings.Inner.Text = _settings.MappingsPath;
        _inOut.Inner.Text = string.IsNullOrEmpty(_settings.OutputDir) ? Paths.DefaultOutputDir : _settings.OutputDir;
        var chips = AllChips();
        for (int i = 0; i < chips.Length; i++)
            chips[i].Checked = _settings.Categories.Contains(ChipFlags[i], StringComparer.OrdinalIgnoreCase);
        ShowStatus("Pick your game install and a mappings file, then Verify and Extract.", StatusKind.Neutral);
    }

    private void SaveFields()
    {
        _settings.InstallDir = InstallDir;
        _settings.MappingsPath = MappingsPath;
        _settings.OutputDir = _inOut.Inner.Text.Trim();
        var chips = AllChips();
        _settings.Categories = Enumerable.Range(0, chips.Length).Where(i => chips[i].Checked).Select(i => ChipFlags[i]).ToList();
        _settings.Save();
    }

    private void RefreshInstallStatus(bool save)
    {
        var raw = InstallDir;
        if (raw.Length == 0)
            _paksStatus.Set("No install selected", StatusKind.Neutral);
        else if (Paths.ResolvePaksDir(raw) is { } paks)
            _paksStatus.Set($"{Paths.CountContainers(paks)} containers in {paks}", StatusKind.Success);
        else
            _paksStatus.Set("No pakchunk*.utoc containers found here, pick the game's install folder", StatusKind.Error);
        if (save) SaveFields();
    }

    // ------------------------------------------------------------------ pickers

    private void PickFolder(InputBox box, string description, Action after)
    {
        using var dlg = Compat.NewFolderDialog(description);
        if (Directory.Exists(box.Inner.Text)) dlg.SelectedPath = box.Inner.Text;
        if (dlg.ShowDialog(this) == DialogResult.OK) box.Inner.Text = dlg.SelectedPath;
        after();
    }

    private void PickMappings()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Select the mappings file",
            Filter = "Mappings (*.usmap;*.jmap)|*.usmap;*.jmap|All files (*.*)|*.*",
        };
        if (File.Exists(MappingsPath)) dlg.FileName = MappingsPath;
        if (dlg.ShowDialog(this) == DialogResult.OK) _inMappings.Inner.Text = dlg.FileName;
        SaveFields();
    }

    private async Task PickFilterFolderAsync()
    {
        if (_runner.IsRunning) { ShowStatus("Stop the current run before browsing the pak tree.", StatusKind.Warning); return; }
        var paks = Paths.ResolvePaksDir(InstallDir);
        if (paks is null) { ShowStatus("Pick your game install folder first.", StatusKind.Error); return; }

        ShowStatus("Reading the pak directory listing…", StatusKind.Busy);
        var dirs = new List<string>();
        var r = await _runner.RunAsync(new[] { "--list-dirs", "--game", paks }, line =>
        {
            if (line.StartsWith("DIR ", StringComparison.Ordinal))
                lock (dirs) dirs.Add(line[4..].Trim().TrimEnd('/'));
        });
        if (!r.Started) { ShowStatus(r.StartError!, StatusKind.Error); return; }
        if (r.ExitCode != 0 || dirs.Count == 0)
        {
            ShowStatus($"Could not list the pak contents (exporter exit code {r.ExitCode}). See the Activity log.", StatusKind.Error);
            return;
        }
        ShowStatus($"{dirs.Count:N0} asset folders found.", StatusKind.Neutral);

        using var dlg = new FolderPickerDialog(dirs);
        if (dlg.ShowDialog(this) == DialogResult.OK && dlg.SelectedPath is { Length: > 0 } sel)
            SetFilter(sel.TrimEnd('/') + "/");
    }

    private void OpenBrowser()
    {
        if (_runner.IsRunning) { ShowStatus("Stop the current run before browsing the pak.", StatusKind.Warning); return; }
        var dlg = new BrowseTreeDialog(this);
        dlg.FormClosed += (_, _) => dlg.Dispose();
        dlg.Show(this);
    }

    private void OpenBuilds()
    {
        if (_runner.IsRunning) { ShowStatus("Stop the current run before comparing builds.", StatusKind.Warning); return; }
        string? since;
        using (var dlg = new BuildsForm(this))
        {
            dlg.ShowDialog(this);
            since = dlg.ExportSincePath;
        }
        if (since is not null)
            _ = GuardAsync(() => RunExtractAsync(new[] { "--changed-since", since }, "changed-"));
    }

    private void OpenSettings()
    {
        using var dlg = new SettingsForm(this);
        dlg.ShowDialog(this);
        _inOut.Inner.Text = string.IsNullOrEmpty(_settings.OutputDir) ? Paths.DefaultOutputDir : _settings.OutputDir;
    }

    // ------------------------------------------------------------------ verify

    private string VerifyKey(string paks) => paks + "|" + MappingsPath;

    private async Task RunVerifyAsync()
    {
        if (_runner.IsRunning) { ShowStatus("A run is already active, stop it first.", StatusKind.Warning); return; }
        var paks = Paths.ResolvePaksDir(InstallDir);
        if (paks is null) { ShowStatus("Pick your game install folder first (it must contain pakchunk*.utoc containers).", StatusKind.Error); return; }
        if (!File.Exists(MappingsPath)) { ShowStatus("Select a mappings file (.usmap or .jmap) first.", StatusKind.Error); return; }

        SaveFields();
        ShowStatus("Verifying mappings against this install…", StatusKind.Busy);
        var r = await _runner.RunAsync(new[] { "--validate", "--game", paks, "--mappings", MappingsPath });
        if (!r.Started) { ShowStatus(r.StartError!, StatusKind.Error); return; }
        ShowValidateResult(r, paks);
    }

    private void ShowValidateResult(RunResult r, string paks)
    {
        string? Get(string k) => r.Values.TryGetValue(k, out var v) ? v : null;
        static long L(string? s) => long.TryParse(s, out var v) ? v : 0;
        static string Short(string? s) => string.IsNullOrEmpty(s) ? "?" : s.Length > 12 ? s[..12] : s;

        var verdict = Get("verdict");
        var detail = Get("detail");
        var b = new StringBuilder();
        b.AppendLine($"Build {FormatBuild(Get("build"))} · {L(Get("mounted_files")):N0} files mounted · " +
                     $"mappings {Path.GetFileName(MappingsPath)} (sha1 {Short(Get("mappings_sha1"))})");
        b.Append($"Parse tests: {L(Get("sentinel_ok"))} passed, {L(Get("sentinel_fail"))} failed, {L(Get("sentinel_missing"))} missing");
        if (detail is not null) b.AppendLine().Append(detail);

        if (verdict == "OK")
        {
            _verifiedKey = VerifyKey(paks);
            ShowStatus("Mappings verified. " + b, StatusKind.Success);
            return;
        }

        _verifiedKey = null;
        if (r.Cancelled) { ShowStatus("Verification stopped.", StatusKind.Neutral); return; }
        if (verdict == "STALE_OR_WRONG_MAPPINGS")
            ShowStatus(b + Environment.NewLine +
                "This mappings file does not match this game build. Mappings are not shipped with this tool, " +
                "generate a Mappings.usmap against your own install with a runtime dumper.", StatusKind.Error);
        else
            ShowStatus(b + Environment.NewLine + (r.ExitCode != 0 && detail is null
                ? "The mappings file failed to load (wrong format or corrupt). See the Activity log."
                : "Verification failed, see the Activity log."), StatusKind.Error);
    }

    private static string FormatBuild(string? s) =>
        string.IsNullOrEmpty(s) ? "unknown" : s.StartsWith("26", StringComparison.Ordinal) ? "Steam " + s : s;

    // ------------------------------------------------------------------ extract

    private Task RunExtractAsync() => RunExtractAsync(extraArgs: null, tagPrefix: "");

    /// <param name="extraArgs">Extra exporter arguments, e.g. --changed-since &lt;snapshot&gt;.</param>
    /// <param name="tagPrefix">Prefix for the run folder name, e.g. "changed-".</param>
    private async Task RunExtractAsync(IReadOnlyList<string>? extraArgs, string tagPrefix)
    {
        if (_runner.IsRunning) { ShowStatus("A run is already active, stop it first.", StatusKind.Warning); return; }
        var paks = Paths.ResolvePaksDir(InstallDir);
        if (paks is null) { ShowStatus("Pick your game install folder first.", StatusKind.Error); return; }

        var cats = AllChips().Select((c, i) => (c, i)).Where(x => x.c.Checked).Select(x => ChipFlags[x.i]).ToList();
        if (cats.Count == 0) { ShowStatus("Turn on at least one asset type.", StatusKind.Warning); return; }

        if (_verifiedKey != VerifyKey(paks))
        {
            var answer = MessageBox.Show(this,
                "These mappings haven't been verified against this install yet. Extracting with the wrong mappings " +
                "produces corrupt or missing files.\n\nVerify now before extracting?",
                "Verify mappings first?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (answer == DialogResult.Cancel) return;
            if (answer == DialogResult.Yes)
            {
                await RunVerifyAsync();
                if (_verifiedKey != VerifyKey(paks)) return;
            }
        }

        string runOut;
        try
        {
            runOut = Paths.CreateRunFolder(OutputDir, tagPrefix + string.Join("", cats));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowStatus("Can't create the output folder: " + ex.Message, StatusKind.Error);
            return;
        }
        SaveFields();

        var args = new List<string> { "--game", paks, "--out", runOut };
        if (File.Exists(MappingsPath)) { args.Add("--mappings"); args.Add(MappingsPath); }
        args.AddRange(cats.Select(c => "--" + c));
        var filter = _inFilter.Inner.Text.Trim();
        if (filter.Length > 0) { args.Add("--filter"); args.Add(filter); }
        if (cats.Contains("meshes"))
        {
            if (_settings.MeshTextureSize < 0) { args.Add("--mesh-textures"); args.Add("none"); }
            else { args.Add("--mesh-texture-size"); args.Add(_settings.MeshTextureSize.ToString()); }
            if (!_settings.NaniteMeshes) { args.Add("--nanite"); args.Add("off"); }
        }
        if (cats.Contains("audio") && !_settings.AudioNames) args.Add("--no-audio-names");
        if (extraArgs is not null) args.AddRange(extraArgs);

        ResetPreview();
        ShowStatus("Extracting into " + runOut + ", large selections can take a long time.", StatusKind.Busy);
        _previewCard.Note = "";
        var r = await _runner.RunAsync(args);
        if (!r.Started) { ShowStatus(r.StartError!, StatusKind.Error); return; }

        var complete = _runner.Progress.CompleteLine;
        if (r.Cancelled)
            ShowStatus("Stopped. Files written so far are in " + runOut, StatusKind.Warning);
        else if (complete is not null && r.ExitCode == 0)
        {
            _progress.SetProgress(1, 1);
            ShowStatus("Done, " + complete.Split("] ")[^1] + Environment.NewLine + runOut, StatusKind.Success);
        }
        else
            ShowStatus($"Finished with errors (exit code {r.ExitCode}). See the Activity log and export.log in " + runOut, StatusKind.Error);

        if (_settings.OpenAfterExport && !r.Cancelled && r.ExitCode == 0)
            Paths.OpenInExplorer(runOut);
    }

    // Scans every package to map skeletal meshes + animations to their skeletons, so the animation
    // preview's "View as:" list offers only compatible characters. User-triggered because it's a
    // full read of the paks; the progress bar and the note below set expectations.
    private async Task RunSkeletonIndexAsync()
    {
        if (_runner.IsRunning) { ShowStatus("A run is already active, stop it first.", StatusKind.Warning); return; }
        var paks = Paths.ResolvePaksDir(InstallDir);
        if (paks is null) { ShowStatus("Pick your game install folder first.", StatusKind.Error); return; }

        var answer = MessageBox.Show(this,
            "This scans every package to find which characters, doors and props each animation can play on.\n\n" +
            "It reads the whole pak set once and may take several minutes - longer on a slower computer. " +
            "A progress bar shows how far along it is. You only need to run it again after a game update.\n\n" +
            "Build the skeleton index now?",
            "Build skeleton index", MessageBoxButtons.OKCancel, MessageBoxIcon.Information);
        if (answer != DialogResult.OK) return;

        try { Directory.CreateDirectory(AppInfo.CacheDir); }
        catch (Exception ex) { ShowStatus("Can't create the cache folder: " + ex.Message, StatusKind.Error); return; }

        var args = new List<string> { "--game", paks, "--out", AppInfo.CacheDir, "--skeleton-index" };
        if (File.Exists(MappingsPath)) { args.Add("--mappings"); args.Add(MappingsPath); }

        _progress.SetProgress(0, 1);
        ShowStatus("Building the skeleton index - this may take a while depending on computer performance.", StatusKind.Busy);
        var r = await _runner.RunAsync(args);
        if (!r.Started) { ShowStatus(r.StartError!, StatusKind.Error); return; }

        if (r.Cancelled)
            ShowStatus("Skeleton index scan stopped. The animation preview will use its basic list until you rebuild it.", StatusKind.Warning);
        else if (r.ExitCode == 0)
        {
            _progress.SetProgress(1, 1);
            var idx = SkeletonIndexFile.Load(SkeletonIndexFile.PathIn(AppInfo.CacheDir));
            int meshes = idx?.Assets.Count(a => a.Kind == "mesh") ?? 0;
            int anims = idx?.Assets.Count(a => a.Kind == "anim") ?? 0;
            ShowStatus($"Skeleton index built: {meshes:N0} meshes, {anims:N0} animations. " +
                "The animation preview now offers only compatible characters.", StatusKind.Success);
        }
        else
            ShowStatus($"Skeleton index finished with errors (exit code {r.ExitCode}). See the Activity log.", StatusKind.Error);
    }

    // ------------------------------------------------------------------ status / busy

    internal void ShowStatus(string text, StatusKind kind) => _status.Show(text.TrimEnd(), kind);

    private void SetBusy(bool busy)
    {
        if (IsDisposed) return; // a run can end after the window closed (Stop on exit)
        _btnVerify.Enabled = !busy;
        _btnExtract.Enabled = !busy;
        _btnStop.Enabled = busy;
        _progress.Busy = busy;
        if (busy)
        {
            _progress.SetProgress(0, 1);
            _lblProgress.Text = "Starting…";
        }
        else
        {
            _lblProgress.Text = "Idle";
        }
    }

    /// <summary>Runs a UI action and turns any unexpected exception into a visible error
    /// instead of crashing (async void event handlers would otherwise tear the app down).</summary>
    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            AppLog.Error("Unhandled error in UI action", ex);
            ShowStatus("Something went wrong: " + ex.Message + $" (details in {AppLog.FilePath})", StatusKind.Error);
        }
    }

    // ------------------------------------------------------------------ log + progress pump

    // Drain queued exporter lines in bounded batches and refresh progress once per tick,
    // keeps the message pump responsive at any exporter throughput.
    private void OnUiTick(object? sender, EventArgs e)
    {
        var q = _runner.Pending;
        if (!q.IsEmpty)
        {
            int budget = 400, n = 0;
            while (budget-- > 0 && q.TryDequeue(out var line))
            {
                if (IsNoise(line)) continue;
                AppendLog(line, scroll: false);
                n++;
            }
            if (n > 0) ScrollLogToEnd();
        }

        MaybeSwapPreview();

        var p = _runner.Progress;
        if (!p.Updated || !_runner.IsRunning) return;
        p.Updated = false;

        long done = Interlocked.Read(ref p.Done), total = Interlocked.Read(ref p.Total);
        _progress.SetProgress(done, total);
        long pakTotal = Interlocked.Read(ref p.PakTotal), pakDone = Interlocked.Read(ref p.PakDone);
        long foundTotal = Interlocked.Read(ref p.PakFoundTotal), foundDone = Interlocked.Read(ref p.PakFoundDone);
        _lblProgress.Text = $"{done:N0} / {total:N0}  ·  {(total > 0 ? 100.0 * done / total : 0):F1}%";

        string status;
        if (p.ReadingActive)
            status = $"Reading packages, {done:N0} of {total:N0} scanned, {Interlocked.Read(ref p.ReadingWritten):N0} exported";
        else if (p.ScanMode)
            status = $"Scanning packages (class check), {done:N0} of {total:N0}";
        else if (p.AudioMode)
            status = $"Converting audio via vgmstream, {done:N0} of {total:N0} media files";
        else
            status = $"Extracting, {done:N0} of {total:N0} assets" +
                     (foundTotal > 0 ? $" · {foundDone:N0}/{foundTotal:N0} images found in pak {pakDone}/{pakTotal}"
                      : pakTotal > 0 ? $" · pak {pakDone}/{pakTotal} ({p.PakName})" : "");
        ShowStatus(status, StatusKind.Busy);
    }

    // Routine Serilog pak-mount chatter adds nothing to the readable log.
    private static bool IsNoise(string line) =>
        line.Length > 14 && line[2] == ':' && (line.Contains("] Pak ") || line.Contains("] IoStore "));

    private Color ColorFor(string line)
    {
        var p = ThemeManager.P;
        if (line.Contains("[ERR]") || line.Contains("[FTL]") || line.Contains("Exception")) return p.Error;
        if (line.Contains("[WRN]")) return p.Warning;
        if (line.Contains("Wrote ")) return p.Success;
        if (line.Contains("Export complete")) return p.Text;
        return Palette.Blend(p.Text, p.LogBack, 0.78);
    }

    private void AppendLog(string line, bool scroll = true)
    {
        if (_log.TextLength > 300_000)
        {
            _log.Clear();
            _shownLines.Clear();
        }
        _shownLines.Enqueue(line);
        while (_shownLines.Count > MaxShownLines) _shownLines.Dequeue();

        _log.SelectionStart = _log.TextLength;
        _log.SelectionLength = 0;
        _log.SelectionColor = ColorFor(line);
        _log.AppendText(line + "\n");
        if (scroll) ScrollLogToEnd();
    }

    private void ScrollLogToEnd()
    {
        _log.SelectionStart = _log.TextLength;
        _log.ScrollToCaret();
    }

    protected override void OnThemeApplied()
    {
        // Re-color what is on screen; RichTextBox keeps per-run colors otherwise.
        var lines = _shownLines.ToArray();
        _shownLines.Clear();
        _log.Clear();
        foreach (var l in lines) AppendLog(l, scroll: false);
        ScrollLogToEnd();
    }

    // ------------------------------------------------------------------ live preview

    private void ResetPreview()
    {
        _preview.Show(PreviewItem.Empty);
        _btnOpenPreview.Enabled = false;
    }

    // Show the newest written file at most twice a second (3D models every 3 s, loading a
    // mesh is far heavier than an image, and a run can write several per second).
    private void MaybeSwapPreview()
    {
        var p = _runner.Progress;
        if (!p.PreviewDirty) return;
        var path = p.PreviewPath;
        if (path is null) { p.PreviewDirty = false; return; }

        var item = PreviewItem.FromFile(path, p.PreviewSize ?? "");
        var minGap = item.Kind == PreviewKind.Model && _preview.Current.Kind == PreviewKind.Model ? 3000 : 500;
        if (Environment.TickCount64 - _previewSwapTick < minGap) return;
        p.PreviewDirty = false;
        _previewSwapTick = Environment.TickCount64;

        _preview.Show(item);
        _previewCard.Note = item.Name + (string.IsNullOrEmpty(p.PreviewSize) ? "" : " · " + p.PreviewSize);
        _btnOpenPreview.Enabled = true;
    }

    // ------------------------------------------------------------------ keys / close

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Control | Keys.E:
                _ = GuardAsync(RunExtractAsync);
                return true;
            case Keys.F5:
                _ = GuardAsync(RunVerifyAsync);
                return true;
            case Keys.Control | Keys.B:
                OpenBrowser();
                return true;
            case Keys.Control | Keys.D:
                OpenBuilds();
                return true;
            case Keys.Control | Keys.Oemcomma:
            case Keys.Control | Keys.OemPeriod:
                OpenSettings();
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_runner.IsRunning && e.CloseReason == CloseReason.UserClosing)
        {
            var answer = MessageBox.Show(this, "An export is still running. Stop it and exit?",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }
        _runner.Stop();
        SaveFields();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _uiTimer.Dispose();
            _tips.Dispose();
        }
        base.Dispose(disposing);
    }

    internal static void TrySetIcon(Form f)
    {
        try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch { /* default icon */ }
    }
}
