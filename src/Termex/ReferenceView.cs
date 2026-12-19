using System.Text;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Termex.Lsp;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

internal sealed class ReferenceView : View
{
    private sealed class Node(string key, string name, int index = -1)
    {
        public string Key = key;
        public string Name = name;
        public int Index = index;
        public List<Node> Children = [];
        public int Count;
    }

    private readonly string _root;
    private readonly IReadOnlyList<CodeLocation> _items;
    private readonly string[] _previews;
    private readonly int[]? _offsets;
    private readonly List<(int Index, string Text)> _rows = [];
    private readonly List<(Node Node, int Depth)> _shown = [];
    private readonly HashSet<string> _collapsed = [];
    private readonly List<Node> _tree;
    private readonly HintsLine _hints;
    private string _filter = "";
    private string? _selection, _selectionBeforeFilter;
    private int _selected = -1, _top, _left, _count;
    private bool _detached;
    private static readonly Attribute Selected = new(TabBar.SelectedText, TabBar.SelectedBackground);
    private static readonly Attribute Inactive = new(BarColors.TargetText, BarColors.TargetBackground);

    public ReferenceView(string root, IReadOnlyList<CodeLocation> items, string[] previews, int[]? offsets = null)
    {
        _root = root;
        _items = items;
        _previews = previews;
        _offsets = offsets;
        CanFocus = true;
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.MouseEvent += (_, mouse) =>
        {
            if (mouse.IsPressed || mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) SetFocus();
        };
        base.Add(_hints);
        UpdateHints();
        HasFocusChanged += (_, _) => SetNeedsDraw();
        _tree = BuildTree();
        if (items.Count > 0) _selection = MatchKey(0);
        Rebuild();
    }

    public event Action<CodeLocation>? Jump;
    internal void Open(CodeLocation location) => Jump?.Invoke(location);
    public event Action<CodeLocation>? PreviewRequested;
    private string? _symbol;
    public string? Symbol { get => _symbol; set { _symbol = value; SetNeedsDraw(); } }
    public event Action? Detach;
    public event Action? FocusEditor;
    public event Action? Close;
    public bool Detached { get => _detached; set { _detached = value; UpdateHints(); SetNeedsDraw(); } }
    public void RefreshPreviews() => Rebuild();
    internal IReadOnlyList<(int Index, string Text)> Rows => _rows;
    internal int SelectedIndex => _selected;
    internal bool HandleKey(Key key) => OnKeyDown(key);

    private static string MatchKey(int index) => $"m:{index}";
    private List<Node> BuildTree()
    {
        // The protocol parser already orders by file and position. Share one
        // directory path across all matches in a file and stream them to PathRuns.
        IEnumerable<PathItem<int>> Paths()
        {
            string? previous = null;
            List<PathStep> steps = [];
            for (int i = 0; i < _items.Count; i++)
            {
                string path = _items[i].Path;
                if (!PathComparison.Comparer.Equals(path, previous))
                {
                    previous = path;
                    steps = [];
                    string full = _root;
                    foreach (string part in Path.GetRelativePath(_root, path).Split(Path.DirectorySeparatorChar).SkipLast(1))
                    {
                        full = Path.Combine(full, part);
                        steps.Add(new PathStep(part, full));
                    }
                }
                yield return new PathItem<int>(i, steps, i, false);
            }
        }
        return Nodes(PathRuns.Build(Paths()));
    }

    private List<Node> Nodes(IReadOnlyList<PathRunEntry<int>> entries)
    {
        var result = new List<Node>();
        Node? file = null;
        foreach (var entry in entries)
        {
            if (entry is PathRunGroup<int> group)
            {
                file = null;
                var dir = new Node($"d:{group.FullPath}:{group.Ordinal}", group.Name);
                dir.Children.AddRange(Nodes(group.Entries));
                result.Add(dir);
            }
            else if (entry is PathRunItem<int> item)
            {
                string path = _items[item.Value].Path;
                string key = "f:" + path;
                if (file == null || file.Key != key)
                {
                    file = new Node(key, item.Directory + Path.GetFileName(path));
                    result.Add(file);
                }
                file.Children.Add(new Node(MatchKey(item.Value), "", item.Value));
            }
        }
        return result;
    }

    private void Rebuild()
    {
        _shown.Clear();
        _rows.Clear();
        _count = _tree.Sum(CountMatches);
        foreach (Node node in _tree) AddRow(node, 0);
        int selectedRow = _shown.FindIndex(r => r.Node.Key == _selection);
        if (selectedRow < 0)
        {
            selectedRow = _shown.FindIndex(r => r.Node.Index >= 0);
            if (selectedRow < 0 && _shown.Count > 0) selectedRow = 0;
            _selection = selectedRow >= 0 ? _shown[selectedRow].Node.Key : null;
        }
        _selected = selectedRow >= 0 ? _shown[selectedRow].Node.Index : -1;
        EnsureVisible();
        SetNeedsDraw();
    }

    // Compute counts once per refresh, including matches hidden by collapsed folders.
    private int CountMatches(Node node)
    {
        if (node.Index < 0) return node.Count = node.Children.Sum(CountMatches);
        bool match = _filter.Length == 0
            || _previews[node.Index].Contains(_filter, StringComparison.OrdinalIgnoreCase)
            || Path.GetRelativePath(_root, _items[node.Index].Path).Contains(_filter, StringComparison.OrdinalIgnoreCase);
        return node.Count = match ? 1 : 0;
    }

    private void AddRow(Node node, int depth)
    {
        if (node.Count == 0) return;
        string text = node.Index >= 0
            ? $"{new string(' ', depth * 2)}{_items[node.Index].Start.Line + 1}:{_items[node.Index].Start.Character + 1}  {_previews[node.Index]}"
            : $"{new string(' ', depth * 2)}{(_collapsed.Contains(node.Key) && _filter.Length == 0 ? "▸" : "▾")} {node.Name} ({node.Count})";
        _shown.Add((node, depth));
        _rows.Add((node.Index, text));
        if (node.Index < 0 && (_filter.Length > 0 || !_collapsed.Contains(node.Key)))
            foreach (Node child in node.Children) AddRow(child, depth + 1);
    }

    private int Row => _shown.FindIndex(r => r.Node.Key == _selection);
    private int BodyHeight => Math.Max(0, Viewport.Height - 2);
    private void EnsureVisible()
    {
        int row = Row;
        if (row >= 0 && row < _top) _top = row;
        if (row >= 0 && BodyHeight > 0 && row >= _top + BodyHeight) _top = row - BodyHeight + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, _rows.Count - Math.Max(1, BodyHeight)));
    }
    private void Select(int row)
    {
        if (row < 0 || row >= _shown.Count) return;
        _selection = _shown[row].Node.Key;
        _selected = _shown[row].Node.Index;
        EnsureVisible();
        SetNeedsDraw();
    }
    private void Toggle(Node node)
    {
        if (_filter.Length > 0) return;
        if (!_collapsed.Add(node.Key)) _collapsed.Remove(node.Key);
        Rebuild();
    }
    private void Activate()
    {
        int row = Row;
        if (row < 0) return;
        Node node = _shown[row].Node;
        if (node.Index >= 0) Open(_items[node.Index]);
        else Toggle(node);
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            if (_filter.Length > 0) { _filter = ""; _selection = _selectionBeforeFilter; _selectionBeforeFilter = null; Rebuild(); }
            else Close?.Invoke();
            return true;
        }
        if (key == Key.F6 && !Detached) { FocusEditor?.Invoke(); return true; }
        if (key == Key.T.WithCtrl && !Detached) { Detach?.Invoke(); return true; }
        if (key == Key.Enter) { Activate(); return true; }
        if (key == Key.Home || key == Key.End) { Select(key == Key.Home ? 0 : _shown.Count - 1); return true; }
        if (key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown)
        {
            int direction = key == Key.CursorUp || key == Key.PageUp ? -1 : 1;
            int distance = key == Key.PageUp || key == Key.PageDown ? Math.Max(1, BodyHeight) : 1;
            Select(Math.Clamp(Row + direction * distance, 0, Math.Max(0, _shown.Count - 1)));
            return true;
        }
        if (key == Key.CursorLeft.WithShift || key == Key.CursorRight.WithShift)
        {
            int widest = _rows.Select(r => TextWidth.Columns(TextWidth.Clean(r.Text))).DefaultIfEmpty(0).Max();
            _left = Math.Clamp(_left + (key == Key.CursorLeft.WithShift ? -4 : 4), 0, Math.Max(0, widest - Math.Max(1, Viewport.Width)));
            SetNeedsDraw(); return true;
        }
        int current = Row;
        if (key == Key.CursorLeft && current >= 0)
        {
            var (node, depth) = _shown[current];
            if (node.Index < 0 && !_collapsed.Contains(node.Key) && _filter.Length == 0) Toggle(node);
            else
            {
                for (int i = current - 1; i >= 0; i--)
                {
                    if (_shown[i].Depth >= depth) continue;
                    Select(i);
                    break;
                }
            }
            return true;
        }
        if (key == Key.CursorRight && current >= 0)
        {
            Node node = _shown[current].Node;
            if (node.Index >= 0) PreviewRequested?.Invoke(_items[node.Index]);
            else if (_collapsed.Contains(node.Key) && _filter.Length == 0) Toggle(node);
            else if (current + 1 < _shown.Count && _shown[current + 1].Depth > _shown[current].Depth) Select(current + 1);
            return true;
        }
        if (key == Key.D0.WithAlt)
        {
            if (_filter.Length > 0) return true;
            if (_collapsed.Count > 0) _collapsed.Clear();
            else
            {
                for (int i = current; i >= 0; i--)
                {
                    if (_shown[i].Depth != 0) continue;
                    _selection = _shown[i].Node.Key;
                    break;
                }
                foreach (var row in _shown.Where(r => r.Node.Index < 0)) _collapsed.Add(row.Node.Key);
            }
            Rebuild(); return true;
        }
        if (key == Key.Backspace)
        {
            if (_filter.Length > 0)
            {
                int count = char.IsLowSurrogate(_filter[^1]) && _filter.Length > 1 && char.IsHighSurrogate(_filter[^2]) ? 2 : 1;
                _filter = _filter[..^count];
                if (_filter.Length == 0) { _selection = _selectionBeforeFilter; _selectionBeforeFilter = null; }
                Rebuild();
            }
            return true;
        }
        Rune rune = key.AsRune;
        if (!key.IsCtrl && !key.IsAlt && rune != default && !Rune.IsControl(rune))
        {
            if (_filter.Length == 0) _selectionBeforeFilter = _selection;
            _filter += rune.ToString();
            _left = 0;
            Rebuild();
            return true;
        }
        return base.OnKeyDown(key);
    }

    internal void PreviewChanged(FilePreview preview)
    {
        if (preview.IsShown) _hints.Show(FilePreview.Hints(preview.ShowsCursor));
        else UpdateHints();
    }

    private void UpdateHints()
    {
        var hints = new List<Hint>();
        if (!Detached) hints.Add(KeyHints.Bound(Key.F6, "F6 Editor"));
        hints.Add(KeyHints.Bound(Key.Enter, "Enter Go to"));
        hints.Add(KeyHints.Bound(Key.CursorRight, "→ Preview"));
        if (!Detached) hints.Add(KeyHints.Bound(Key.T.WithCtrl, "Ctrl+T Move to tab"));
        hints.Add(KeyHints.Bound(Key.Esc, "Esc Close"));
        hints.Add(KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold all"));
        _hints.Show(KeyHints.Join([.. hints]));
    }
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Position is not { } p) return base.OnMouseEvent(mouse);
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown) || mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            _top = Math.Clamp(_top + (mouse.Flags.HasFlag(MouseFlags.WheeledDown) ? 3 : -3), 0, Math.Max(0, _rows.Count - Math.Max(1, BodyHeight)));
            SetNeedsDraw(); return true;
        }
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) return base.OnMouseEvent(mouse);
        SetFocus();
        if (p.Y == Viewport.Height - 1) return true;
        int row = p.Y - 1 + _top;
        if (p.Y > 0 && p.Y < Viewport.Height - 1 && row >= 0 && row < _shown.Count) { Select(row); Activate(); }
        return true;
    }
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int w = Viewport.Width;
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        Attribute header = new(PickerColors.Section, normal.Background, TextStyle.Bold);
        for (int y = 0; y < Viewport.Height; y++)
        {
            string text; Attribute attr = normal;
            if (y == 0)
            {
                text = $" References{(string.IsNullOrEmpty(Symbol) ? "" : $" — {Symbol}")} ({_count}/{_items.Count})" + (_filter.Length > 0 ? $"  Filter: {_filter}" : "");
                attr = header;
            }
            else if (y == Viewport.Height - 1)
            {
                text = "";
                attr = new Attribute(BarColors.Text, BarColors.Background);
            }
            else if (_top + y - 1 < _rows.Count)
            {
                int row = _top + y - 1;
                text = Slice(TextWidth.Clean(_rows[row].Text), _left);
                if (_shown[row].Node.Key == _selection) attr = HasFocus ? Selected : Inactive;
                else if (_rows[row].Index < 0) attr = new Attribute(_shown[row].Node.Key.StartsWith("d:") ? PickerColors.FolderName(normal.Background) : PickerColors.Name(normal.Background), normal.Background);
            }
            else text = y == 1 && _rows.Count == 0 ? " No matches" : "";
            SetAttribute(attr); Move(0, y); AddStr(TextWidth.Fit(text, w));
            int rowIndex = _top + y - 1;
            if (y == 0 || y == Viewport.Height - 1 || rowIndex >= _rows.Count || string.IsNullOrEmpty(Symbol)) continue;
            int index = _rows[rowIndex].Index;
            if (index < 0) continue;
            int offset = _offsets == null ? text.IndexOf(Symbol, StringComparison.Ordinal)
                : text.Length - _previews[index].Length + _offsets[index];
            if (offset < 0 || offset >= text.Length || !text.AsSpan(offset).StartsWith(Symbol, StringComparison.Ordinal)) continue;
            int column = TextWidth.Columns(text[..offset]);
            if (column + TextWidth.Columns(Symbol) > w) continue;
            SetAttribute(new Attribute(PickerColors.Match(attr.Background), attr.Background));
            Move(column, y);
            AddStr(Symbol);
        }
        return true;
    }
    private static string Slice(string text, int left)
    {
        if (left == 0) return text;
        int col = 0;
        foreach (var (offset, length, width) in TextWidth.Graphemes(text)) { if (col >= left) return text[offset..]; col += width; }
        return "";
    }
}
