using GedayGui.Controls;
using GedayGui.Core;
using GedayGui.Theme;

namespace GedayGui.Forms;

/// <summary>Settings with a side navigation. Every change applies and saves immediately.</summary>
internal sealed class SettingsForm : ThemedForm
{
    private readonly MainForm _owner;
    private readonly GuiSettings _s;
    private readonly ListBox _nav = new();
    private readonly Panel _pageHost = new() { Dock = DockStyle.Fill };
    private readonly Dictionary<string, Control> _pages = new();

    public SettingsForm(MainForm owner)
    {
        _owner = owner;
        _s = owner.Settings;
        SuspendLayout();
        Text = "Settings";
        ClientSize = new Size(760, 500);
        MinimumSize = new Size(640, 440);
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        Padding = new Padding(16);

        _pages["Appearance"] = PageAppearance();
        _pages["Output"] = PageOutput();
        _pages["Performance"] = PagePerformance();
        _pages["Preview cache"] = PageCache();
        _pages["About"] = PageAbout();

        var navCard = new Card { Dock = DockStyle.Left, Width = 190, Padding = new Padding(8), Margin = Padding.Empty };
        _nav.Dock = DockStyle.Fill;
        _nav.BorderStyle = BorderStyle.None;
        _nav.IntegralHeight = false;
        _nav.DrawMode = DrawMode.OwnerDrawFixed;
        _nav.ItemHeight = 34;
        _nav.Font = ThemeManager.UiFont;
        _nav.DrawItem += DrawNavItem;
        foreach (var k in _pages.Keys) _nav.Items.Add(k);
        _nav.SelectedIndexChanged += (_, _) => ShowPage(_nav.SelectedItem as string);
        navCard.Controls.Add(_nav);

        var gap = new Panel { Dock = DockStyle.Left, Width = 12 };
        var pageCard = new Card { Dock = DockStyle.Fill, Margin = Padding.Empty };
        pageCard.Controls.Add(_pageHost);
        foreach (var p in _pages.Values)
        {
            p.Dock = DockStyle.Fill;
            p.Visible = false;
            _pageHost.Controls.Add(p);
        }

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 12, 0, 0),
        };
        var done = new FlatButton("Done", ButtonKind.Primary) { DialogResult = DialogResult.OK, Margin = Padding.Empty };
        buttons.Controls.Add(done);
        AcceptButton = done;
        CancelButton = done;

        Controls.Add(pageCard);
        Controls.Add(gap);
        Controls.Add(navCard);
        Controls.Add(buttons);

        _nav.SelectedIndex = 0;
        ResumeLayout(false);
        PerformLayout();
    }

    private void ShowPage(string? key)
    {
        if (key is null) return;
        _pageHost.SuspendLayout();
        foreach (var p in _pages.Values) p.Visible = false;
        if (_pages.TryGetValue(key, out var page)) { page.Visible = true; page.BringToFront(); }
        _pageHost.ResumeLayout();
    }

    private void DrawNavItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var p = ThemeManager.P;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(p.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
        var r = Rectangle.Inflate(e.Bounds, 0, -2);
        if (sel)
        {
            ThemeManager.FillRound(e.Graphics, r, ThemeManager.Scale(_nav, 6), p.AccentSoft);
            using var accent = new SolidBrush(p.Accent);
            int h = r.Height / 2;
            e.Graphics.FillRectangle(accent, r.X, r.Y + (r.Height - h) / 2, ThemeManager.Scale(_nav, 3), h);
        }
        var text = _nav.Items[e.Index]?.ToString() ?? "";
        var tr = new Rectangle(r.X + ThemeManager.Scale(_nav, 14), r.Y, r.Width - ThemeManager.Scale(_nav, 14), r.Height);
        TextRenderer.DrawText(e.Graphics, text, sel ? ThemeManager.UiBold : ThemeManager.UiFont, tr,
            sel ? p.Text : p.TextMuted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    // ------------------------------------------------------------------ page helpers

    private static (Panel page, TableLayoutPanel body) PageShell(string title, string subtitle)
    {
        var page = new Panel { AutoScroll = true, Padding = new Padding(4, 0, 4, 0) };
        var body = new TableLayoutPanel
        {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1, Margin = Padding.Empty,
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var h = new Label { Text = title, Font = ThemeManager.CardTitle, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        var sub = new MutedLabel(subtitle) { Margin = new Padding(0, 0, 0, 14), MaximumSize = new Size(480, 0) };
        Add(body, h);
        Add(body, sub);
        page.Controls.Add(body);
        return (page, body);
    }

    private static void Add(TableLayoutPanel body, Control c)
    {
        body.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        body.Controls.Add(c, 0, body.RowStyles.Count - 1);
    }

    private static MutedLabel Hint(string text) =>
        new(text) { MaximumSize = new Size(480, 0), Margin = new Padding(0, 2, 0, 14) };

    // ------------------------------------------------------------------ pages

    private Control PageAppearance()
    {
        var (page, body) = PageShell("Appearance", "Dark is the default; light is there for bright rooms and screenshots.");
        Add(body, new FieldLabel("THEME"));
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        var dark = new ChipToggle("Dark", _s.Theme == ThemeChoice.Dark) { Dock = DockStyle.None };
        var light = new ChipToggle("Light", _s.Theme == ThemeChoice.Light) { Dock = DockStyle.None };
        dark.Width = light.Width = 110;
        row.Controls.Add(dark);
        row.Controls.Add(light);
        Add(body, row);
        Add(body, Hint("Scrollbars and other parts Windows draws itself fully switch after a restart."));

        void Pick(ThemeChoice choice)
        {
            dark.Checked = choice == ThemeChoice.Dark;
            light.Checked = choice == ThemeChoice.Light;
            if (_s.Theme == choice) return;
            _s.Theme = choice;
            _s.Save();
            ThemeManager.Set(choice);
        }
        // Behave like radio buttons: clicking the active one keeps it active.
        dark.Click += (_, _) => Pick(ThemeChoice.Dark);
        light.Click += (_, _) => Pick(ThemeChoice.Light);
        return page;
    }

    private Control PageOutput()
    {
        var (page, body) = PageShell("Output", "Where runs are written. Every run gets its own timestamped subfolder.");
        Add(body, new FieldLabel("DEFAULT OUTPUT FOLDER"));
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Margin = new Padding(0, 0, 0, 14) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var dir = new InputBox(Paths.DefaultOutputDir) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 8, 0) };
        dir.Inner.Text = _s.OutputDir;
        var browse = new FlatButton("Browse…") { Margin = Padding.Empty };
        grid.Controls.Add(dir, 0, 0);
        grid.Controls.Add(browse, 1, 0);
        Add(body, grid);
        browse.Click += (_, _) =>
        {
            using var f = Compat.NewFolderDialog("Default output folder");
            if (Directory.Exists(dir.Inner.Text)) f.SelectedPath = dir.Inner.Text;
            if (f.ShowDialog(this) == DialogResult.OK) dir.Inner.Text = f.SelectedPath;
        };
        dir.Inner.TextChanged += (_, _) =>
        {
            _s.OutputDir = dir.Inner.Text.Trim();
            _owner.SetOutputDir(string.IsNullOrEmpty(_s.OutputDir) ? Paths.DefaultOutputDir : _s.OutputDir);
            _s.Save();
        };

        Add(body, new FieldLabel("TEXTURES INSIDE EXPORTED MESHES"));
        var texRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        var texChoices = new (string Label, int Size)[] { ("1024", 1024), ("2048", 2048), ("Full", 0), ("None", -1) };
        var texChips = new List<ChipToggle>();
        foreach (var (label, size) in texChoices)
        {
            var chip = new ChipToggle(label, _s.MeshTextureSize == size) { Dock = DockStyle.None, Width = 80 };
            chip.Click += (_, _) =>
            {
                for (var i = 0; i < texChips.Count; i++)
                    texChips[i].Checked = texChoices[i].Size == size;
                _s.MeshTextureSize = size;
                _s.Save();
            };
            texChips.Add(chip);
            texRow.Controls.Add(chip);
        }
        Add(body, texRow);
        Add(body, Hint("Each .glb carries its own copy of the base color and normal map, so the 3D preview shows the " +
                       "real look. Full size can be 25 MB+ per part; 2048 makes 4K-textured parts about a quarter of that. " +
                       "Texture exports always write full-size PNGs."));

        Add(body, new FieldLabel("WEAPON SKIN TEXTURES"));
        var weapRow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 4) };
        var weapChoices = new (string Label, int Size)[] { ("1024", 1024), ("2048", 2048), ("4096", 4096), ("Full", 0) };
        var weapChips = new List<ChipToggle>();
        foreach (var (label, size) in weapChoices)
        {
            var chip = new ChipToggle(label, _s.WeaponTextureSize == size) { Dock = DockStyle.None, Width = 80 };
            chip.Click += (_, _) =>
            {
                for (var i = 0; i < weapChips.Count; i++)
                    weapChips[i].Checked = weapChoices[i].Size == size;
                _s.WeaponTextureSize = size;
                _s.Save();
            };
            weapChips.Add(chip);
            weapRow.Controls.Add(chip);
        }
        Add(body, weapRow);
        Add(body, Hint("Sharpness of the weapon skin preview (the \"Skin:\" dropdown on a GeometryCollection weapon). " +
                       "The general mesh-texture size above doesn't reach this preview, so pick here. 4096 is crisp but " +
                       "heavy; Full can be 50 MB+ per gun."));

        var nanite = new ToggleSwitch("Export high-detail (Nanite) meshes", _s.NaniteMeshes);
        nanite.CheckedChanged += (_, _) => { _s.NaniteMeshes = nanite.Checked; _s.Save(); };
        Add(body, nanite);
        Add(body, Hint("When a mesh has Nanite geometry, the full-detail version is exported instead of the " +
                       "low-poly game LOD. Files are noticeably bigger; untick to get the classic LOD meshes. " +
                       "Meshes without Nanite are exported the same way either way."));

        var animHq = new ToggleSwitch("High-detail animation preview", _s.AnimPreviewHighQuality);
        animHq.CheckedChanged += (_, _) => { _s.AnimPreviewHighQuality = animHq.Checked; _s.Save(); };
        Add(body, animHq);
        Add(body, Hint("When you preview an animation on a character, bake the full-detail mesh with larger textures. " +
                       "Sharper but slower to load and switch. Off uses a lighter, quicker preview."));

        var audioNames = new ToggleSwitch("Also name audio after its game events (AudioByEvent folder)", _s.AudioNames);
        audioNames.CheckedChanged += (_, _) => { _s.AudioNames = audioNames.Checked; _s.Save(); };
        Add(body, audioNames);
        Add(body, Hint("Audio files are numbered by Wwise ID. This adds names like Play_Gnasher_Fire_PLYR in their event folders. " +
                       "Files are hard links where possible, so they take no extra disk space."));

        var open = new ToggleSwitch("Open the run folder in Explorer when an export finishes", _s.OpenAfterExport);
        open.CheckedChanged += (_, _) => { _s.OpenAfterExport = open.Checked; _s.Save(); };
        Add(body, open);
        return page;
    }

    private Control PagePerformance()
    {
        var (page, body) = PageShell("Performance", "How many textures and meshes are decoded in parallel.");
        Add(body, new FieldLabel("DECODE THREADS"));
        var num = new NumericUpDown
        {
            Minimum = 0, Maximum = 32, Width = 90, BorderStyle = BorderStyle.FixedSingle,
            Value = Math.Min(32, _s.Parallelism), Margin = new Padding(0, 0, 0, 4),
        };
        num.ValueChanged += (_, _) => { _s.Parallelism = (int)num.Value; _s.Save(); };
        Add(body, num);
        Add(body, Hint(
            $"0 = automatic (min(4, {Environment.ProcessorCount} cores)). Only texture and mesh conversion gets faster, " +
            "raw, map and audio runs are limited by the disk. Higher values use a lot more memory; the export " +
            "log prints the effective value at the start of each run."));
        Add(body, new MutedLabel($"{Environment.ProcessorCount} logical processors detected."));
        return page;
    }

    private Control PageCache()
    {
        var (page, body) = PageShell("Preview cache", "Thumbnails generated by the pak browser are kept so folders open instantly next time.");

        var size = new MutedLabel();
        var enabled = new ToggleSwitch("Keep preview thumbnails between sessions", _s.CacheEnabled);
        var num = new NumericUpDown
        {
            Minimum = 0, Maximum = 16384, Increment = 128, Width = 110, BorderStyle = BorderStyle.FixedSingle,
            Value = Math.Min(16384, Math.Max(0, _s.CacheLimitMb)), Margin = new Padding(0, 0, 0, 4),
        };
        var clear = new FlatButton("Clear cache", ButtonKind.Danger) { Margin = new Padding(0, 8, 0, 0) };

        void UpdateSize()
        {
            var (mb, count) = Paths.CacheStats();
            size.Text = $"{count:N0} files · {mb:F1} MB on disk" +
                        (!enabled.Checked ? " · caching is off, previews last for one session"
                         : num.Value > 0 ? $" · oldest removed past {num.Value} MB" : " · no size limit");
        }

        enabled.CheckedChanged += (_, _) =>
        {
            _s.CacheEnabled = enabled.Checked;
            _s.Save();
            if (!enabled.Checked) Paths.ClearCache();
            UpdateSize();
        };
        num.ValueChanged += (_, _) => { _s.CacheLimitMb = (int)num.Value; _s.Save(); UpdateSize(); };
        clear.Click += (_, _) => { Paths.ClearCache(); UpdateSize(); };

        Add(body, enabled);
        Add(body, new FieldLabel("SIZE LIMIT (MB, 0 = NO LIMIT)"));
        Add(body, num);
        Add(body, new FieldLabel("LOCATION"));
        Add(body, new MutedLabel(AppInfo.CacheDir) { MaximumSize = new Size(480, 0), Margin = new Padding(0, 0, 0, 4) });
        Add(body, size);
        Add(body, clear);
        UpdateSize();
        return page;
    }

    private Control PageAbout()
    {
        var (page, body) = PageShell(AppInfo.Name, $"Version {AppInfo.Version}");
        Add(body, Hint(
            "An unofficial, fan-made tool for exploring the Gears of War: E-Day multiplayer beta files you have installed. " +
            "Not affiliated with or endorsed by Microsoft, Xbox Game Studios or The Coalition. " +
            "Use it only with a copy of the game you own, and respect the game's terms."));
        Add(body, new FieldLabel("BUILT WITH"));
        Add(body, Hint("CUE4Parse (Apache-2.0) for reading Unreal Engine containers · vgmstream (ISC) for audio decoding."));
        Add(body, new FieldLabel("FILES"));
        Add(body, Hint($"Settings: {AppInfo.SettingsPath}\nLogs: {AppInfo.LogDir}\nCache: {AppInfo.CacheDir}"));
        var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        var logs = new FlatButton("Open logs folder");
        logs.Click += (_, _) => { Directory.CreateDirectory(AppInfo.LogDir); Paths.OpenInExplorer(AppInfo.LogDir); };
        row.Controls.Add(logs);
        Add(body, row);
        return page;
    }
}
