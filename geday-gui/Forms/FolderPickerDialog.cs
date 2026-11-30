using GedayGui.Controls;
using GedayGui.Theme;

namespace GedayGui.Forms;

/// <summary>
/// Pick one directory out of the pak's (tens of thousands of) asset folders. Tree nodes are
/// created lazily on expand, so the full tree never exists as widgets.
/// </summary>
internal sealed class FolderPickerDialog : ThemedForm
{
    private const int MaxSearchResults = 300;

    private readonly IReadOnlyList<string> _dirs;
    private readonly Dictionary<string, SortedSet<string>> _children = new(StringComparer.OrdinalIgnoreCase);
    private readonly TreeView _tree = new()
    {
        Dock = DockStyle.Fill, HideSelection = false, ItemHeight = 24, BorderStyle = BorderStyle.None,
        ShowLines = false, FullRowSelect = true,
    };
    private readonly InputBox _search = new("Type to search folders…");
    private readonly MutedLabel _hint = new();

    public FolderPickerDialog(IReadOnlyList<string> dirs)
    {
        _dirs = dirs;
        SuspendLayout();
        Text = "Choose a folder to extract";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 640);
        MinimumSize = new Size(480, 420);
        ShowInTaskbar = false;
        MinimizeBox = false;
        Padding = new Padding(16);

        foreach (var d in dirs)
        {
            var cur = "";
            foreach (var seg in d.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                var parent = cur;
                cur = cur.Length == 0 ? seg : cur + "/" + seg;
                if (!_children.TryGetValue(parent, out var set))
                    _children[parent] = set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(seg);
            }
        }

        var card = new Card($"{dirs.Count:N0} asset folders") { Dock = DockStyle.Fill };
        var well = new Well { Dock = DockStyle.Fill, Padding = new Padding(6) };
        well.Controls.Add(_tree);
        _search.Dock = DockStyle.Top;
        _hint.Dock = DockStyle.Top;
        _hint.AutoSize = false;
        _hint.Height = 28;
        _hint.TextAlign = ContentAlignment.MiddleLeft;
        _hint.Text = "Double-click or press Enter to use a folder.";
        card.Controls.Add(well);
        card.Controls.Add(_hint);
        card.Controls.Add(_search);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 12, 0, 0),
        };
        var ok = new FlatButton("Use this folder", ButtonKind.Primary);
        var cancel = new FlatButton("Cancel") { DialogResult = DialogResult.Cancel };
        ok.Margin = Padding.Empty;
        buttons.Controls.Add(ok);
        buttons.Controls.Add(cancel);

        Controls.Add(card);
        Controls.Add(buttons);
        AcceptButton = ok;
        CancelButton = cancel;

        ok.Click += (_, _) => Accept();
        _tree.DoubleClick += (_, _) => Accept();
        _tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Accept();
        };
        _tree.BeforeExpand += (_, e) => Materialize(e.Node);
        _search.Inner.TextChanged += (_, _) => ApplySearch(_search.Inner.Text.Trim());

        ShowRoots();
        ThemeManager.StyleTree(_tree);
        ResumeLayout(false);
        PerformLayout();
        Shown += (_, _) => _search.Inner.Focus();
    }

    public string? SelectedPath { get; private set; }

    private void Accept()
    {
        if (_tree.SelectedNode?.Tag is string t && t.Length > 0)
        {
            SelectedPath = t;
            DialogResult = DialogResult.OK;
        }
    }

    private TreeNode MakeNode(string segment, string full)
    {
        var n = new TreeNode(segment) { Tag = full };
        if (_children.ContainsKey(full)) n.Nodes.Add(new TreeNode { Tag = "" }); // placeholder → shows the expander
        return n;
    }

    private void Materialize(TreeNode? n)
    {
        if (n is null || n.Nodes.Count != 1 || (string?)n.Nodes[0].Tag != "") return;
        n.Nodes.Clear();
        var full = (string)n.Tag!;
        if (_children.TryGetValue(full, out var kids))
            foreach (var seg in kids) n.Nodes.Add(MakeNode(seg, full + "/" + seg));
    }

    private void ShowRoots()
    {
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        if (_children.TryGetValue("", out var roots))
            foreach (var seg in roots) _tree.Nodes.Add(MakeNode(seg, seg));
        _tree.EndUpdate();
    }

    private void ApplySearch(string q)
    {
        if (q.Length == 0)
        {
            ShowRoots();
            _hint.Text = "Double-click or press Enter to use a folder.";
            return;
        }
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        int shown = 0;
        foreach (var d in _dirs)
        {
            if (!d.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            if (++shown > MaxSearchResults) break;
            var parent = _tree.Nodes;
            var cur = "";
            foreach (var seg in d.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                cur = cur.Length == 0 ? seg : cur + "/" + seg;
                TreeNode? next = null;
                foreach (TreeNode existing in parent)
                    if (existing.Tag is string t && t.Equals(cur, StringComparison.OrdinalIgnoreCase)) { next = existing; break; }
                if (next is null)
                {
                    next = new TreeNode(seg) { Tag = cur };
                    parent.Add(next);
                }
                parent = next.Nodes;
            }
        }
        _tree.ExpandAll();
        _tree.EndUpdate();
        _hint.Text = shown > MaxSearchResults
            ? $"Showing the first {MaxSearchResults} matches — type more to narrow it down."
            : $"{shown:N0} matching folders.";
    }
}
