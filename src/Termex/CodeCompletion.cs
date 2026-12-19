using Terminal.Gui.Drawing;
using System.Text.Json;
using Shared.Tui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

internal sealed class CodeCompletion : IDisposable
{
    private readonly TextArea _area;
    private readonly View _parent;
    private readonly CompletionPopup _popup = new();
    private readonly CompletionPopup _details = new();
    public event Action<JsonElement>? SelectionChanged;
    public event Action? Dismissed;
    private int _width;
    private List<JsonElement> _filtered = [];
    private Action<JsonElement>? _accept;
    private int _prefixStart;
    private int _selected;
    private int _first;
    public bool Visible => _popup.Visible;

    public CodeCompletion(TextArea area, View parent)
    {
        _area = area;
        _parent = parent;
        parent.Add(_popup);
        parent.Add(_details);
        _popup.ItemClicked += index => { _selected = index + _first; Accept(); };
        _popup.Scrolled += MoveSelection;
    }

    private static string? String(JsonElement item, string name) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool Supported(JsonElement item)
    {
        if (String(item, "label") is null) return false;
        if (item.TryGetProperty("insertTextFormat", out var format) &&
            (format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out int value) || value != 1)) return false;
        return !item.TryGetProperty("command", out var command) || command.ValueKind == JsonValueKind.Null;
    }
    public void Show(JsonElement result, Action<JsonElement> accept)
    {
        if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("items", out var items)) result = items;
        if (result.ValueKind != JsonValueKind.Array) { Dismiss(); return; }
        _accept = accept;
        var buffer = _area.Document!;
        _prefixStart = _area.CaretOffset;
        while (_prefixStart > 0)
        {
            char c = buffer.GetCharAt(_prefixStart - 1);
            if (!char.IsLetterOrDigit(c) && c != '_') break;
            _prefixStart--;
        }
        string prefix = buffer.GetText(_prefixStart, _area.CaretOffset - _prefixStart);
        // TypeScript may include a leading dot in filterText and its edit range.
        _filtered = result.EnumerateArray().Where(i => Supported(i) &&
                (String(i, "label")!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                 String(i, "filterText")?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true))
            .OrderBy(i => String(i, "sortText") ?? String(i, "label"), StringComparer.Ordinal)
            .Select(i => i.Clone()).ToList();
        if (_filtered.Count == 0) { Dismiss(); return; }
        _width = _filtered.Max(i => TextWidth.Columns(TextWidth.Clean(String(i, "label")!))) + 6;
        _first = _selected = 0;
        Refresh(_filtered[0]);
        if (Visible) SelectionChanged?.Invoke(_filtered[0]);
    }

    private void MoveSelection(int delta)
    {
        if (!Visible) return;
        int next = Math.Clamp(_selected + delta, 0, _filtered.Count - 1);
        if (next == _selected) return;
        _selected = next;
        Refresh(_filtered[next]);
        if (Visible) SelectionChanged?.Invoke(_filtered[next]);
    }

    private static CompletionRow Row(JsonElement item)
    {
        // LSP CompletionItemKind values. Unknown extensions use the identifier glyph.
        int kind = item.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.Number &&
            k.TryGetInt32(out int n) ? n : 0;
        var (symbol, role) = kind switch
        {
            2 or 3 or 4 => ("ƒ", VisualRole.CodeFunctionName),
            7 or 13 or 22 or 25 => ("⊤", VisualRole.CodeType),
            8 => ("◫", VisualRole.CodeType),
            9 => ("⌂", VisualRole.CodeType),
            10 => ("◦", VisualRole.CodeIdentifier),
            6 or 21 => ("∗", VisualRole.CodePreprocessor),
            14 => ("⋄", VisualRole.CodeKeyword),
            23 or 24 => ("↦", VisualRole.CodeFunctionName),
            _ => ("▪", VisualRole.CodeIdentifier)
        };
        return new CompletionRow(String(item, "label")!, symbol, role);
    }

    public void ShowDetails(JsonElement item)
    {
        if (Visible) Refresh(item);
    }

    private void Refresh(JsonElement item)
    {
        var screen = _area.Cursor.Position ?? _area.ViewportToScreen(System.Drawing.Point.Empty);
        var point = _parent.ScreenToViewport(screen);
        var origin = _parent.ScreenToViewport(_area.ViewportToScreen(System.Drawing.Point.Empty));
        int left = Math.Max(0, origin.X), top = Math.Max(0, origin.Y);
        int right = Math.Min(_parent.Viewport.Width, origin.X + _area.Viewport.Width);
        int bottom = Math.Min(_parent.Viewport.Height, origin.Y + _area.Viewport.Height);
        int below = bottom - point.Y - 1, above = point.Y - top;
        bool useBelow = below >= Math.Min(8, _filtered.Count) + 2 || below >= above;
        int space = useBelow ? below : above;
        int count = Math.Min(Math.Min(8, _filtered.Count), space - 2);
        if (count < 1 || right - left < 5) { Dismiss(); return; }
        _first = Math.Clamp(_first, Math.Max(0, _selected - count + 1), Math.Min(_selected, _filtered.Count - count));
        int width = Math.Min(right - left, _width);
        int height = count + 2;
        int x = Math.Clamp(point.X, left, right - width);
        int y = useBelow ? point.Y + 1 : point.Y - height;
        _popup.Frame = new(x, y, width, height);
        _popup.Rows = _filtered.Skip(_first).Take(count).Select(Row).ToArray();
        _popup.Selected = _selected - _first;
        _popup.Previous = _first > 0;
        _popup.More = _first + count < _filtered.Count;
        _popup.Visible = true;
        _popup.SetNeedsDraw();

        _details.Visible = false;
        const int minSide = 22;
        int available = Math.Min(52, right - left);
        int maxHeight = useBelow ? bottom - y : above;
        bool stacked = false;
        if (right - x - width >= minSide)
        {
            x += width;
            available = Math.Min(available, right - x);
        }
        else if (x - left >= minSide)
        {
            available = Math.Min(available, x - left);
            x -= available;
        }
        else
        {
            if (available < 8) return;
            stacked = true;
            maxHeight -= height;
            x = Math.Clamp(x, left, right - available);
        }
        if (maxHeight < 3) return;
        var rows = Description(item, available - 2).Take(Math.Min(12, maxHeight - 2)).ToArray();
        if (rows.Length == 0) return;
        if (stacked)
        {
            // Near the bottom of a narrow editor the whole stack must fit above the caret.
            if (!useBelow)
            {
                y -= rows.Length + 2;
                _popup.Frame = _popup.Frame with { Y = y };
            }
            y += height;
        }
        else if (!useBelow)
            y = Math.Min(y, point.Y - rows.Length - 2);
        _details.Frame = new(x, y, available, rows.Length + 2);
        _details.Rows = rows;
        _details.Visible = true;
        _details.SetNeedsDraw();
    }

    private static IEnumerable<CompletionRow> Description(JsonElement item, int width)
    {
        item.TryGetProperty("labelDetails", out var extra);
        item.TryGetProperty("documentation", out var doc);
        string? documentation = doc.ValueKind == JsonValueKind.String ? doc.GetString() : String(doc, "value");
        var parts = new[]
        {
            (String(item, "detail"), VisualRole.CodeFunctionName),
            (String(extra, "detail"), VisualRole.CodeType),
            (String(extra, "description"), VisualRole.CodeIdentifier),
            (documentation, VisualRole.Normal)
        };
        foreach (var (part, role) in parts)
        {
            if (string.IsNullOrWhiteSpace(part)) continue;
            foreach (string line in part.Trim().ReplaceLineEndings("\n").Split('\n'))
                foreach (string text in TextWidth.Wrap(line, width))
                    yield return new CompletionRow(text, Role: role);
        }
    }

    public void Dismiss()
    {
        bool wasVisible = Visible;
        _popup.Visible = _details.Visible = false;
        _filtered.Clear();
        _accept = null;
        if (wasVisible) Dismissed?.Invoke();
    }

    private void Accept()
    {
        var item = _filtered[_selected];
        var accept = _accept;
        Dismiss();
        accept?.Invoke(item);
    }
    public bool HandleKey(Key key)
    {
        if (!Visible) return false;
        if (key == Key.Esc) { Dismiss(); return true; }
        if (key == Key.CursorDown || key == Key.CursorUp || key == Key.PageDown || key == Key.PageUp)
        {
            int step = key == Key.PageDown || key == Key.PageUp ? _popup.Rows.Length : 1;
            int delta = key == Key.CursorDown || key == Key.PageDown ? step : -step;
            MoveSelection(delta);
            return true;
        }
        if (key == Key.Enter || key == Key.Tab) { Accept(); return true; }
        return false;
    }
    private readonly record struct Edit(int Start, int End, string Text);
    public bool Apply(JsonElement item)
    {
        if (!Supported(item) || String(item, "label") is not { } label) return false;
        string snapshot = _area.Document!.Text;
        var edits = new List<Edit>();
        Edit main;
        if (item.TryGetProperty("textEdit", out var edit) && edit.ValueKind != JsonValueKind.Null)
        {
            if (!ReadEdit(edit, snapshot, out main)) return false;
        }
        else
        {
            int caret = _area.CaretOffset;
            if (_prefixStart < 0 || _prefixStart > caret || caret > snapshot.Length || !Boundary(snapshot, _prefixStart) || !Boundary(snapshot, caret)) return false;
            main = new Edit(_prefixStart, caret, Normalize(String(item, "insertText") ?? label));
        }
        edits.Add(main);
        if (item.TryGetProperty("additionalTextEdits", out var additional))
        {
            if (additional.ValueKind != JsonValueKind.Array) return false;
            foreach (var entry in additional.EnumerateArray()) { if (!ReadEdit(entry, snapshot, out var parsed)) return false; edits.Add(parsed); }
        }
        var sorted = edits.OrderBy(e => e.Start).ThenBy(e => e.End).ToArray();
        for (int i = 1; i < sorted.Length; i++) if (sorted[i].Start < sorted[i - 1].End || sorted[i].Start == sorted[i - 1].Start) return false;
        int target = main.Start + main.Text.Length;
        foreach (var e in edits.Skip(1)) if (e.End <= main.Start) target += e.Text.Length - (e.End - e.Start);
        var stack = _area.Document!.UndoStack;
        stack.StartUndoGroup();
        try { foreach (var e in edits.OrderByDescending(e => e.Start)) _area.Document!.Replace(e.Start, e.End - e.Start, e.Text); }
        finally { stack.EndUndoGroup(); }
        _area.CaretOffset = target;
        return true;
    }
    private bool ReadEdit(JsonElement item, string snapshot, out Edit result)
    {
        result = default;
        if (item.ValueKind != JsonValueKind.Object || String(item, "newText") is not { } text) return false;
        JsonElement range;
        if (item.TryGetProperty("range", out var r)) range = r;
        else if (item.TryGetProperty("insert", out var insert)) range = insert;
        else return false;
        if (range.ValueKind != JsonValueKind.Object || !range.TryGetProperty("start", out var start) || !range.TryGetProperty("end", out var end)
            || !Offset(snapshot, start, out int a) || !Offset(snapshot, end, out int b) || b < a) return false;
        result = new Edit(a, b, Normalize(text));
        return true;
    }
    private string Normalize(string text) => text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", _area.LineBreak);
    private static bool Boundary(string text, int offset) => offset <= 0 || offset >= text.Length || !(char.IsHighSurrogate(text[offset - 1]) && char.IsLowSurrogate(text[offset]));
    private bool Offset(string text, JsonElement position, out int offset)
    {
        offset = 0;
        if (position.ValueKind != JsonValueKind.Object || !position.TryGetProperty("line", out var l) || l.ValueKind != JsonValueKind.Number || !l.TryGetInt32(out int line) || line < 0
            || !position.TryGetProperty("character", out var c) || c.ValueKind != JsonValueKind.Number || !c.TryGetInt32(out int column) || column < 0) return false;
        var document = _area.Document!;
        if (line >= document.LineCount) return false;
        var row = document.GetLineByNumber(line + 1);
        if (column > row.Length) return false;
        offset = row.Offset + column;
        return Boundary(text, offset);
    }
    public void Dispose()
    {
        _parent.Remove(_popup);
        _popup.Dispose();
        _parent.Remove(_details);
        _details.Dispose();
    }
}
