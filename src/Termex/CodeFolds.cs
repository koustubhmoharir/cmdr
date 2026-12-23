using System.Reflection;
using System.Text.Json;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Rendering;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Editor.Document.Folding;

namespace Termex;

internal sealed class CodeFolds : IDisposable, IVisualLineTransformer
{
    private readonly TextArea _area;
    private readonly FoldingManager _manager;
    private readonly EventHandler _editorChanged;
    private bool _batchChanged;
    private readonly HashSet<int> _pendingLines = [];

    public CodeFolds(TextArea area)
    {
        _area = area;
        _manager = new FoldingManager(area.Document!);
        area.AutomaticFolding = false;
        area.FoldingManager = _manager;
        area.LineTransformers.Add(this);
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

    public void Update(JsonElement result, string path = "")
    {
        if (result.ValueKind != JsonValueKind.Array) return;
        var ranges = LocalRanges(path);
        var localStarts = ranges.Select(r => r.Start).ToHashSet();
        var headers = ranges.Select(r => r.Anchor).ToHashSet();
        var doc = _area.Document!;
        foreach (var item in result.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("startLine", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt32(out int start)
                || !item.TryGetProperty("endLine", out var e) || e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out int end)
                || start < 0 || end <= start || end >= doc.LineCount) continue;
            var first = doc.GetLineByNumber(start + 1);
            var last = doc.GetLineByNumber(end + 1);
            if (headers.Contains(first.Offset)) continue;
            // A server may put the start on the opening brace instead of its declaration.
            if (start > 0 && headers.Contains(doc.GetLineByNumber(start).Offset)
                && doc.GetText(first.Offset, first.Length).TrimStart().StartsWith('{')) continue;
            ranges.Add((first.EndOffset, last.EndOffset, first.Offset));
        }
        Apply(ranges, localStarts);
    }

    public void UpdateLocal(string path)
    {
        var local = LocalRanges(path);
        Apply(local, local.Select(r => r.Start).ToHashSet());
    }

    private List<(int Start, int End, int Anchor)> LocalRanges(string path)
    {
        var doc = _area.Document!;
        var ranges = new List<(int, int, int)>();
        string text = doc.Text;
        foreach (var (brace, end) in LocalFolds.Find(text, path))
        {
            var header = doc.GetLineByOffset(brace);
            if (header.LineNumber > 1 && text.AsSpan(header.Offset, brace - header.Offset).IsWhiteSpace())
            {
                var previous = doc.GetLineByNumber(header.LineNumber - 1);
                var declaration = text.AsSpan(previous.Offset, previous.Length).Trim();
                if (!declaration.IsEmpty && !declaration.StartsWith("//") && declaration[^1] is not ('{' or ';' or '}'))
                    header = previous;
            }
            ranges.Add((Math.Min(header.EndOffset, brace), end, header.Offset));
        }
        return ranges;
    }

    private void Apply(List<(int Start, int End, int Anchor)> ranges, HashSet<int> localStarts)
    {
        var doc = _area.Document!;
        string Title(int start, int end)
        {
            if (!localStarts.Contains(start)) return " …";
            // The editor hides the closing line in full, including any trailing punctuation.
            int suffix = doc.GetLineByOffset(end).EndOffset - end;
            string space = start > 0 && !char.IsWhiteSpace(doc.GetCharAt(start - 1)) ? " " : "";
            return space + "{...}" + (suffix > 0 ? TextWidth.Clean(doc.GetText(end, suffix)) : "");
        }
        var previous = _manager.AllFoldings.Where(f => f.Tag is ITextAnchor { IsDeleted: false })
            .GroupBy(f => ((ITextAnchor)f.Tag!).Offset)
            .ToDictionary(g => g.Key, g => (Anchor: (ITextAnchor)g.First().Tag!, g.First().IsFolded));
        ranges.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.End.CompareTo(b.End));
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
                Name = Title(r.Start, r.End),
                DefaultClosed = previous.TryGetValue(r.Anchor, out var old) && old.IsFolded
            }).ToList();
            _manager.UpdateFoldings(foldings, -1);
            foreach (var fold in _manager.AllFoldings)
            {
                var range = byStart[fold.StartOffset];
                bool found = previous.TryGetValue(range.Anchor, out var old);
                fold.Title = Title(range.Start, range.End);
                fold.Tag = found ? old.Anchor : doc.CreateAnchor(range.Anchor);
                fold.IsFolded = found && old.IsFolded;
            }
        });
        ApplyPending();
    }

    internal int[] CaptureLines() => _manager.AllFoldings.Where(f => f.IsFolded && f.Tag is ITextAnchor { IsDeleted: false })
        .Select(f => _area.Document!.GetLineByOffset(((ITextAnchor)f.Tag!).Offset).LineNumber)
        .Concat(_pendingLines).Distinct().Order().ToArray();

    internal void CancelPending() => _pendingLines.Clear();

    internal void RestoreLines(IEnumerable<int> lines)
    {
        ExpandAll();
        foreach (int line in lines) if (line > 0 && line <= _area.Document!.LineCount) _pendingLines.Add(line);
        ApplyPending();
    }

    private void ApplyPending()
    {
        if (_pendingLines.Count == 0) return;
        Batch(() => { foreach (var fold in _manager.AllFoldings)
        {
            if (fold.Tag is not ITextAnchor { IsDeleted: false } anchor) continue;
            int line = _area.Document!.GetLineByOffset(anchor.Offset).LineNumber;
            if (_pendingLines.Remove(line) && !(_area.CaretOffset > fold.StartOffset && _area.CaretOffset <= fold.EndOffset))
                fold.IsFolded = true;
        } });
    }

    public bool Toggle()
    {
        _pendingLines.Clear();
        int caret = _area.CaretOffset;
        var target = _manager.GetFoldingAtLine(_area.Document!.GetLocation(caret).Line)
            ?? _manager.GetFoldingsContaining(caret).OrderByDescending(f => f.StartOffset).ThenBy(f => f.EndOffset).FirstOrDefault();
        if (target is null) return false;
        if (!target.IsFolded && caret > target.StartOffset && caret <= target.EndOffset)
            _area.CaretOffset = target.StartOffset;
        target.IsFolded = !target.IsFolded;
        return true;
    }
    public void ToggleAll()
    {
        _pendingLines.Clear();
        if (_manager.AllFoldings.Any(f => f.IsFolded)) { ExpandAll(); return; }
        var outer = _manager.GetFoldingsContaining(_area.CaretOffset).MinBy(f => f.StartOffset);
        if (outer != null) _area.CaretOffset = outer.StartOffset;
        Batch(() => { foreach (var f in _manager.AllFoldings) f.IsFolded = true; });
    }

    public void ExpandAll() { _pendingLines.Clear(); Batch(() => { foreach (var f in _manager.AllFoldings) f.IsFolded = false; }); }
    public void Reveal(int line)
    {
        if (line < 1 || line > _area.Document!.LineCount) return;
        int offset = _area.Document!.GetLineByNumber(line).Offset;
        Batch(() => { foreach (var f in _manager.AllFoldings) if (f.StartOffset < offset && offset <= f.EndOffset) f.IsFolded = false; });
    }
    // Like Mdedit's FoldSummaryTransformer, add the marker on the final wrapped
    // segment when the region starts after the last character of its header.
    public void Transform(CellVisualLine line)
    {
        var fold = _manager.GetFoldingAtLine(line.DocumentLine.LineNumber);
        if (fold is not { IsFolded: true }) return;
        var elements = line.Elements;
        var style = _area.GetAttributeForRole(VisualRole.Normal) with { Foreground = PickerColors.Directory };
        foreach (var element in elements)
        {
            if (element is not FoldingMarkerElement marker) continue;
            marker.Attribute = style;
            return;
        }
        if (fold.StartOffset != line.DocumentLine.EndOffset ||
            elements.Count > 0 && elements[^1].DocumentEndOffset != fold.StartOffset) return;
        int column = elements.Count == 0 ? 0 : elements[^1].VisualEndColumn;
        line.AddElement(new FoldingMarkerElement(fold.StartOffset, fold.EndOffset - fold.StartOffset, column, style, fold.Title ?? " …"));
    }

    public void Dispose()
    {
        _manager.FoldingChanged -= Changed;
        _area.LineTransformers.Remove(this);
        _area.FoldingManager = null;
    }
}
