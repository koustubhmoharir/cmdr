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
    private readonly string _root;
    private readonly IReadOnlyList<CodeLocation> _items;
    private readonly string[] _previews;
    private readonly List<(int Index, string Text)> _rows = [];
    private string _filter = "";
    private int _selected = -1, _top, _left, _count;
    private bool _detached;
    private static readonly Attribute Normal = new(BarColors.Text, BarColors.Background);
    private static readonly Attribute Header = new(TabBar.SelectedBackground, BarColors.Background, TextStyle.Bold);
    private static readonly Attribute Inactive = new(BarColors.TargetText, BarColors.TargetBackground);
    private static readonly Attribute Selected = new(TabBar.SelectedText, TabBar.SelectedBackground);

    public ReferenceView(string root, IReadOnlyList<CodeLocation> items, string[] previews)
    {
        _root = root;
        _items = items;
        _previews = previews;
        CanFocus = true;
        HasFocusChanged += (_, _) => SetNeedsDraw();
        Rebuild();
    }

    public event Action<CodeLocation>? Jump;
    public event Action? Detach;
    public event Action? FocusEditor;
    public event Action? Close;
    public bool Detached { get => _detached; set { _detached = value; SetNeedsDraw(); } }
    public void RefreshPreviews()
    {
        // Filled-in lines do not change the row order until a filter is active.
        if (_filter.Length > 0) { Rebuild(); return; }
        for (int row = 0; row < _rows.Count; row++)
        {
            int index = _rows[row].Index;
            if (index >= 0) _rows[row] = Match(index);
        }
        SetNeedsDraw();
    }

    private (int Index, string Text) Match(int index)
    {
        var pos = _items[index].Start;
        return (index, $"  {pos.Line + 1}:{pos.Character + 1}  {_previews[index]}");
    }

    private void Rebuild()
    {
        _rows.Clear();
        _count = 0;
        int first = -1;
        bool keepSelection = false;
        foreach (var group in Enumerable.Range(0, _items.Count).GroupBy(i => _items[i].Path, PathComparison.Comparer))
        {
            string path = Path.GetRelativePath(_root, group.Key).Replace(Path.DirectorySeparatorChar, '/');
            bool wholeFile = path.Contains(_filter, StringComparison.OrdinalIgnoreCase);
            bool header = false;
            foreach (int i in group)
            {
                if (!wholeFile && !_previews[i].Contains(_filter, StringComparison.OrdinalIgnoreCase)) continue;
                if (!header) _rows.Add((-1, path));
                header = true;
                if (first < 0) first = i;
                if (_selected == i) keepSelection = true;
                _rows.Add(Match(i));
                _count++;
            }
        }
        if (!keepSelection) _selected = first;
        _left = 0;
        EnsureVisible();
        SetNeedsDraw();
    }

    internal IReadOnlyList<(int Index, string Text)> Rows => _rows;
    internal int SelectedIndex => _selected;
    internal bool HandleKey(Key key) => OnKeyDown(key);

    private int BodyHeight => Math.Max(0, Viewport.Height - 2);
    private void EnsureVisible()
    {
        int row = _rows.FindIndex(r => r.Index == _selected && _selected >= 0);
        if (row >= 0 && row < _top) _top = row;
        if (row >= 0 && BodyHeight > 0 && row >= _top + BodyHeight) _top = row - BodyHeight + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, _rows.Count - Math.Max(1, BodyHeight)));
    }
    private void Navigate(int delta)
    {
        int row = _rows.FindIndex(r => r.Index == _selected && _selected >= 0);
        int direction = Math.Sign(delta);
        for (int step = 0; step < Math.Abs(delta); step++)
        {
            int next = row + direction;
            while (next >= 0 && next < _rows.Count && _rows[next].Index < 0) next += direction;
            if (next < 0 || next >= _rows.Count) break;
            row = next;
        }
        if (row >= 0 && row < _rows.Count && _rows[row].Index >= 0) _selected = _rows[row].Index;
        EnsureVisible();
        SetNeedsDraw();
    }

    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            if (_filter.Length > 0)
            {
                _filter = "";
                Rebuild();
            }
            else Close?.Invoke();
            return true;
        }
        if (key == Key.T.WithCtrl && !Detached)
        {
            Detach?.Invoke();
            return true;
        }
        if (key == Key.Enter)
        {
            Activate();
            return true;
        }
        if (key == Key.Home || key == Key.End)
        {
            Navigate(key == Key.Home ? -_items.Count : _items.Count);
            return true;
        }
        if (key == Key.CursorUp || key == Key.CursorDown || key == Key.PageUp || key == Key.PageDown)
        {
            int direction = key == Key.CursorUp || key == Key.PageUp ? -1 : 1;
            int distance = key == Key.PageUp || key == Key.PageDown ? Math.Max(1, BodyHeight) : 1;
            Navigate(direction * distance);
            return true;
        }
        if (key == Key.CursorLeft || key == Key.CursorRight)
        {
            int widest = _rows.Select(r => TextWidth.Columns(TextWidth.Clean(r.Text))).DefaultIfEmpty(0).Max();
            _left = Math.Clamp(_left + (key == Key.CursorLeft ? -4 : 4), 0, Math.Max(0, widest - Math.Max(1, Viewport.Width)));
            SetNeedsDraw();
            return true;
        }
        if (key == Key.Backspace)
        {
            if (_filter.Length > 0)
            {
                int count = char.IsLowSurrogate(_filter[^1]) && _filter.Length > 1 && char.IsHighSurrogate(_filter[^2]) ? 2 : 1;
                _filter = _filter[..^count];
                Rebuild();
            }
            return true;
        }
        Rune rune = key.AsRune;
        if (!key.IsCtrl && !key.IsAlt && rune != default && !Rune.IsControl(rune))
        {
            _filter += rune.ToString();
            Rebuild();
            return true;
        }
        return base.OnKeyDown(key);
    }

    private void Activate()
    {
        if (_selected >= 0) Jump?.Invoke(_items[_selected]);
    }

    private IEnumerable<(string Text, Action Action)> HintActions()
    {
        if (!Detached) yield return ("F6 Editor", () => FocusEditor?.Invoke());
        yield return ("Enter Go to", Activate);
        if (!Detached) yield return ("Ctrl+T Move to tab", () => Detach?.Invoke());
        yield return ("Esc Close", () => Close?.Invoke());
    }

    private string Hints => " " + string.Join("  ", HintActions().Select(h => h.Text));

    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (mouse.Position is not { } p) return base.OnMouseEvent(mouse);
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown) || mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            int delta = mouse.Flags.HasFlag(MouseFlags.WheeledDown) ? 3 : -3;
            _top = Math.Clamp(_top + delta, 0, Math.Max(0, _rows.Count - Math.Max(1, BodyHeight)));
            SetNeedsDraw();
            return true;
        }
        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked)) return base.OnMouseEvent(mouse);
        SetFocus();
        if (p.Y == Viewport.Height - 1)
        {
            int x = 1;
            foreach (var hint in HintActions())
            {
                if (p.X >= x && p.X < x + hint.Text.Length)
                {
                    hint.Action();
                    break;
                }
                x += hint.Text.Length + 2;
            }
            return true;
        }
        int row = p.Y - 1 + _top;
        if (p.Y > 0 && p.Y < Viewport.Height - 1 && row >= 0 && row < _rows.Count && _rows[row].Index >= 0)
        {
            _selected = _rows[row].Index;
            SetNeedsDraw();
            Activate();
        }
        return true;
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int w = Viewport.Width;
        for (int y = 0; y < Viewport.Height; y++)
        {
            string text; Attribute attr = Normal;
            if (y == 0)
            {
                string group = _top > 0 && _top < _rows.Count && _rows[_top].Index >= 0
                    ? _rows.Take(_top + 1).Last(r => r.Index < 0).Text : "";
                string title = $" References ({_count}/{_items.Count})" + (_filter.Length > 0 ? $"  Filter: {_filter}" : "");
                int available = Math.Max(0, w - TextWidth.Columns(title) - 2);
                text = title + (group.Length > 0 && available > 0 ? "  " + FilePaths.CutMiddle(TextWidth.Clean(group), available) : "");
                attr = Header;
            }
            else if (y == Viewport.Height - 1) text = Hints;
            else if (_top + y - 1 < _rows.Count)
            {
                var row = _rows[_top + y - 1];
                string clean = TextWidth.Clean(row.Text);
                text = row.Index < 0 && _left == 0 ? FilePaths.CutMiddle(clean, w) : Slice(clean, _left);
                if (row.Index < 0) attr = Header;
                else if (row.Index == _selected) attr = HasFocus ? Selected : Inactive;
            }
            else text = y == 1 && _rows.Count == 0 ? " No matches" : "";
            SetAttribute(attr);
            Move(0, y);
            AddStr(TextWidth.Fit(text, w));
        }
        return true;
    }
    private static string Slice(string text, int left)
    {
        if (left == 0) return text;
        int col = 0;
        foreach (var (offset, length, width) in TextWidth.Graphemes(text))
        {
            if (col >= left) return text[offset..];
            col += width;
        }
        return "";
    }
}
