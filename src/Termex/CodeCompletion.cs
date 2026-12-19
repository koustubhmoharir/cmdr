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
    private readonly Label _popup = new() { CanFocus = false, Visible = false };
    private List<JsonElement> _items = [];
    private List<JsonElement> _filtered = [];
    private Action<JsonElement>? _accept;
    private int _prefixStart;
    private int _selected;
    public bool Visible => _popup.Visible;

    public CodeCompletion(TextArea area, View parent)
    {
        _area = area;
        _parent = parent;
        parent.Add(_popup);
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
        _items = result.EnumerateArray().Where(Supported).Select(i => i.Clone())
            .OrderBy(i => String(i, "sortText") ?? String(i, "label"), StringComparer.Ordinal).ToList();
        _accept = accept;
        var buffer = _area.Document!;
        _prefixStart = _area.CaretOffset;
        while (_prefixStart > 0)
        {
            char c = buffer.GetCharAt(_prefixStart - 1);
            if (!char.IsLetterOrDigit(c) && c != '_') break;
            _prefixStart--;
        }
        _selected = 0;
        Refresh();
    }
    private void Refresh()
    {
        var buffer = _area.Document!;
        int caret = _area.CaretOffset;
        if (caret < _prefixStart || caret > buffer.TextLength) { Dismiss(); return; }
        string prefix = buffer.GetText(_prefixStart, caret - _prefixStart);
        // TypeScript may include a leading dot in filterText and its edit range.
        _filtered = _items.Where(i => String(i, "label")!.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || String(i, "filterText")?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true).ToList();
        if (_filtered.Count == 0) { Dismiss(); return; }
        _selected = Math.Clamp(_selected, 0, _filtered.Count - 1);
        int first = Math.Clamp(_selected - 7, 0, Math.Max(0, _filtered.Count - 8));
        var labels = _filtered.Skip(first).Take(8).Select((i, n) => (first + n == _selected ? "> " : "  ") + String(i, "label")).ToArray();
        var screen = _area.Cursor.Position ?? _area.ViewportToScreen(new System.Drawing.Point(0, 0));
        var point = _parent.ScreenToViewport(screen);
        int width = Math.Min(Math.Max(1, _parent.Viewport.Width), Math.Max(3, labels.Max(TextWidth.Columns)));
        int height = Math.Min(Math.Max(1, _parent.Viewport.Height), labels.Length);
        int x = Math.Clamp(point.X, 0, Math.Max(0, _parent.Viewport.Width - width));
        int y = point.Y + 1 + height <= _parent.Viewport.Height ? point.Y + 1 : point.Y - height;
        _popup.X = x;
        _popup.Y = Math.Clamp(y, 0, Math.Max(0, _parent.Viewport.Height - height));
        _popup.Width = width;
        _popup.Height = height;
        _popup.Text = string.Join("\n", labels.Select(s => TextWidth.Truncate(s, width)));
        _popup.Visible = true;
        _popup.SetNeedsDraw();
    }
    public void Dismiss() { _popup.Visible = false; _items.Clear(); _filtered.Clear(); _accept = null; }
    public bool HandleKey(Key key)
    {
        if (!Visible) return false;
        if (key == Key.Esc) { Dismiss(); return true; }
        if (key == Key.CursorDown || key == Key.CursorUp) { _selected = Math.Clamp(_selected + (key == Key.CursorDown ? 1 : -1), 0, _filtered.Count - 1); Refresh(); return true; }
        if (key == Key.Enter) { var item = _filtered[_selected]; var accept = _accept; Dismiss(); accept?.Invoke(item); return true; }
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
    public void Dispose() { _parent.Remove(_popup); _popup.Dispose(); }
}
