using System.Reflection;
using System.Text.Json;
using Shared.Tui;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Document.Folding;

namespace Termex;

internal sealed class CodeFolds : IDisposable
{
    private readonly TextArea _area;
    private readonly FoldingManager _manager;
    private readonly EventHandler _editorChanged;
    private bool _batchChanged;

    public CodeFolds(TextArea area)
    {
        _area = area;
        _manager = new FoldingManager(area.Document!);
        area.AutomaticFolding = false;
        area.FoldingManager = _manager;
        var method = typeof(Terminal.Gui.Editor.Editor).GetMethod("OnFoldingChanged", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Editor folding handler is unavailable.");
        _editorChanged = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), area, method);
        _manager.FoldingChanged += Changed;
    }

    private void Changed(object? sender, EventArgs e) => _batchChanged = true;
    private void Batch(Action action)
    {
        _batchChanged = false;
        _manager.FoldingChanged -= _editorChanged;
        try { action(); }
        finally
        {
            _manager.FoldingChanged += _editorChanged;
            if (_batchChanged) _editorChanged(_manager, EventArgs.Empty);
        }
    }

    public void Update(JsonElement result)
    {
        if (result.ValueKind != JsonValueKind.Array) return;
        var previous = _manager.AllFoldings.Where(f => f.Tag is ITextAnchor { IsDeleted: false })
            .GroupBy(f => ((ITextAnchor)f.Tag!).Offset)
            .ToDictionary(g => g.Key, g => (Anchor: (ITextAnchor)g.First().Tag!, g.First().IsFolded));
        var ranges = new List<(int Start, int End, int Anchor)>();
        var doc = _area.Document!;
        foreach (var item in result.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("startLine", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt32(out int start)
                || !item.TryGetProperty("endLine", out var e) || e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out int end)
                || start < 0 || end <= start || end >= doc.LineCount) continue;
            var first = doc.GetLineByNumber(start + 1);
            var last = doc.GetLineByNumber(end + 1);
            ranges.Add((first.Offset + first.Length, last.Offset + last.Length, first.Offset));
        }
        ranges.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.End.CompareTo(a.End));
        var accepted = new List<(int Start, int End, int Anchor)>();
        var nesting = new Stack<(int Start, int End, int Anchor)>();
        foreach (var range in ranges)
        {
            while (nesting.Count > 0 && range.Start >= nesting.Peek().End) nesting.Pop();
            if (range.End <= range.Start || (nesting.Count > 0 &&
                (range.Start == nesting.Peek().Start || range.End > nesting.Peek().End))) continue;
            accepted.Add(range);
            nesting.Push(range);
        }
        var byStart = accepted.ToDictionary(r => r.Start);
        Batch(() => {
            var foldings = accepted.Select(r => new NewFolding(r.Start, r.End) {
                DefaultClosed = previous.TryGetValue(r.Anchor, out var old) && old.IsFolded
            }).ToList();
            _manager.UpdateFoldings(foldings, -1);
            foreach (var fold in _manager.AllFoldings)
            {
                var range = byStart[fold.StartOffset];
                bool found = previous.TryGetValue(range.Anchor, out var old);
                fold.Tag = found ? old.Anchor : doc.CreateAnchor(range.Anchor);
                fold.IsFolded = found && old.IsFolded;
            }
        });
    }

    public bool Toggle()
    {
        int caret = _area.CaretOffset;
        var target = _manager.GetFoldingAtLine(_area.Document!.GetLocation(caret).Line)
            ?? _manager.GetFoldingsContaining(caret).OrderByDescending(f => f.StartOffset).ThenBy(f => f.EndOffset).FirstOrDefault();
        if (target is null) return false;
        if (!target.IsFolded && caret > target.StartOffset && caret <= target.EndOffset)
            _area.CaretOffset = target.StartOffset;
        target.IsFolded = !target.IsFolded;
        return true;
    }
    public void ExpandAll() => Batch(() => { foreach (var f in _manager.AllFoldings) f.IsFolded = false; });
    public void Reveal(int line)
    {
        if (line < 1 || line > _area.Document!.LineCount) return;
        int offset = _area.Document!.GetLineByNumber(line).Offset;
        Batch(() => { foreach (var f in _manager.AllFoldings) if (f.StartOffset < offset && offset <= f.EndOffset) f.IsFolded = false; });
    }
    public void Dispose() { _manager.FoldingChanged -= Changed; _area.FoldingManager = null; }
}
