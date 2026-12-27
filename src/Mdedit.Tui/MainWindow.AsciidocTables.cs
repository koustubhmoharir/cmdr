using Mdedit.Core.Editing;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tui;

internal sealed partial class MainWindow
{
    private bool TryAsciidocCell(RenderedView.TableCell cell, out AsciidocTables.Cell range)
    {
        var block = _view.Document.Blocks[cell.Block];
        var sourceCells = block.Table!.SourceCells;
        if (!sourceCells.IsDefault && cell.Row >= 0 && cell.Row < sourceCells.Length &&
            cell.Column >= 0 && cell.Column < sourceCells[cell.Row].Length && sourceCells[cell.Row][cell.Column] is { } source)
        {
            // The spaces typed after the cell's text are the cell's too while the caret holds them.
            int end = HasPendingPrefix && _prefixOffset > source.End &&
                _view.Document.Text.AsSpan(source.End, _prefixOffset - source.End).IndexOfAnyExcept(' ') < 0 ? _prefixOffset : source.End;
            range = new(source.Start, end);
            return true;
        }
        range = null!;
        return false;
    }

    // AsciiDoc trims a cell, so the spaces typed at its end are drawn at the caret, which stays in the cell.
    private (RenderedView.TableCell Cell, int Count)? _cellSpaces;

    private void ShowCellSpaces(RenderedView.TableCell cell, int count, int caret)
    {
        var block = _view.Document.Blocks[cell.Block];
        var ends = block.Table!.Rows[cell.Row].ContentEnds;
        if (ends[cell.Column] == Core.Render.Cell.Synthetic) _view.PlaceTableCell(cell.Block, cell.Row, cell.Column);
        else _view.PlaceCaret(block.Start + ends[cell.Column], null);
        ActivateEmptyPosition(caret, new string(' ', count));
    }

    private void OpenAsciidocTableSource(RenderedView.TableCell cell)
    {
        var block = _view.Document.Blocks[cell.Block];
        OpenSourceRange(block.Start, block.End);
    }

    private List<PaletteCommand> AsciidocTableItems(RenderedView.TableCell cell) =>
    [
        new("Edit cell", () => OpenCellField(cell)),
        new("Insert row above", () => InsertAsciidocRow(cell, false)),
        new("Insert row below", () => InsertAsciidocRow(cell, true)),
        new("Duplicate row", () => ChangeAsciidocRow(cell, RowAction.Duplicate)),
        new("Delete row", () => ChangeAsciidocRow(cell, RowAction.Delete)),
        new("Move row up", () => ChangeAsciidocRow(cell, RowAction.Up)),
        new("Move row down", () => ChangeAsciidocRow(cell, RowAction.Down)),
        new("Edit table source", () => OpenAsciidocTableSource(cell)),
    ];

    private enum RowAction { Duplicate, Delete, Up, Down }

    private void ChangeAsciidocRow(RenderedView.TableCell cell, RowAction action)
    {
        string source = _view.Document.Text;
        var table = AsciidocTables.Parse(source, _view.Document.Blocks[cell.Block]);
        if (table == null) { OpenAsciidocTableSource(cell); return; }
        int row = cell.Row;
        if ((action == RowAction.Delete && table.Rows.Count == 1) || (action == RowAction.Up && row == 0) || (action == RowAction.Down && row + 1 == table.Rows.Count)) return;
        int LineStart(int index)
        {
            int at = table.Rows[index][0].Start;
            while (at > 0 && source[at - 1] is not ('\r' or '\n')) at--;
            return at;
        }
        int LineEnd(int index)
        {
            int at = source.IndexOf('\n', LineStart(index));
            return at < 0 ? table.Closing : at + 1;
        }
        int a = LineStart(row), b = LineEnd(row);
        string value = source[a..b];
        int target = row;
        string result;
        if (action == RowAction.Duplicate) { result = source.Insert(b, value); target++; }
        else if (action == RowAction.Delete) { result = source.Remove(a, b - a); target = Math.Min(row, table.Rows.Count - 2); }
        else
        {
            int other = row + (action == RowAction.Up ? -1 : 1);
            int c = LineStart(other), d = LineEnd(other);
            if (action == RowAction.Up) result = source[..c] + value + source[d..a] + source[c..d] + source[b..];
            else result = source[..a] + source[c..d] + source[b..c] + value + source[d..];
            target = other;
        }
        WriteAsciidoc(new(result, Math.Min(a, result.Length)), RunKind.Structure, separate: true);
        _view.PlaceTableCell(cell.Block, target, cell.Column);
    }

    private void InsertAsciidocRow(RenderedView.TableCell cell, bool below)
    {
        var block = _view.Document.Blocks[cell.Block];
        var table = AsciidocTables.Parse(_view.Document.Text, block);
        if (table == null) { OpenAsciidocTableSource(cell); return; }
        int row = cell.Row + (below ? 1 : 0);
        int at = row == table.Rows.Count ? table.Closing : table.Rows[row][0].Start;
        if (row < table.Rows.Count)
        {
            string source = _view.Document.Text;
            while (at > 0 && source[at - 1] is not ('\r' or '\n')) at--;
        }
        string insertion = string.Join(" ", Enumerable.Repeat("|", table.Rows[cell.Row].Count)) + table.LineBreak;
        WriteAsciidoc(new(_view.Document.Text.Insert(at, insertion), at + 1), RunKind.Structure, separate: true);
        _view.PlaceTableCell(cell.Block, row, cell.Column);
    }

    private bool TryAsciidocTableText(int start, int end, string typed, bool paste)
    {
        if (RefusedBesideCells()) return true;
        if (_view.TableCellAtCaret() is not { } cell) return false;
        if (!TryAsciidocCell(cell, out var range) || start < range.Start || end > range.End)
        {
            OpenAsciidocTableSource(cell);
            return true;
        }
        if (paste)
        {
            if (CellLine(typed) is not { } line) return true;
            typed = line;
        }
        var style = TypingStateCurrent() ? _asciidocStyle : null;
        if (!paste && typed == " " && start == end && start >= range.End)
            _cellSpaces = (cell, HasPendingPrefix ? _emptyPosition!.DisplayText.Length + 1 : 1);
        var plan = AsciidocEditing.Replace(FormattedSource, start, end, AsciidocTables.Escape(typed), style, paste);
        WriteAsciidoc(AsciidocTables.Separate(plan, _view.Document.Text, range, end), RunKind.Typing, typed == " ", paste || start != end);
        _cellSpaces = null;
        return true;
    }

    /// <summary>The text as a cell's one line, or null, with the reason shown.</summary>
    private string? CellLine(string text)
    {
        string? line = AsciidocTables.OneLine(text);
        if (line is null) ShowMessage(EditMessages.CellOneLine, error: true);
        return line;
    }

    private RenderedView.TableCell? CommitAsciidocCell(string text, RenderedView.TableCell cell)
    {
        if (!TryAsciidocCell(cell, out var range)) { OpenAsciidocTableSource(cell); return null; }
        string source = _view.Document.Text;
        if (CellLine(text) is not { } line) return null;
        string replacement = AsciidocTables.Escape(line);
        if (source[range.Start..range.End] == replacement) return cell;
        var plan = new AsciidocPlan(source.Remove(range.Start, range.End - range.Start).Insert(range.Start, replacement), range.Start + replacement.Length);
        WriteAsciidoc(AsciidocTables.Separate(plan, source, range, range.End), RunKind.Structure, separate: true);
        _view.PlaceTableCell(cell.Block, cell.Row, cell.Column);
        return cell;
    }

    private bool HandleAsciidocTableEdit(Key key)
    {
        bool enter = key == Key.Enter;
        bool shiftEnter = key == Key.Enter.WithShift;
        bool backward = key == Key.Backspace || key == Key.Backspace.WithCtrl || key == Key.W.WithCtrl;
        bool forward = key == Key.Delete || key == Key.Delete.WithCtrl;
        if (_view.TableCellAtCaret() is not { } cell) return (enter || shiftEnter || backward || forward) && RefusedBesideCells();
        if (shiftEnter)
        {
            OpenAsciidocTableSource(cell);
            return true;
        }
        if (!enter && !backward && !forward) return false;
        if (!TryAsciidocCell(cell, out var range)) { OpenAsciidocTableSource(cell); return true; }
        var block = _view.Document.Blocks[cell.Block];
        var table = AsciidocTables.Parse(_view.Document.Text, block);
        if (enter)
        {
            if (cell.Row + 1 < block.Table!.Rows.Length)
                _view.PlaceTableCell(cell.Block, cell.Row + 1, cell.Column);
            else
            {
                if (table == null) { OpenAsciidocTableSource(cell); return true; }
                string source = _view.Document.Text;
                string row = string.Join(" ", Enumerable.Repeat("|", table.Rows[cell.Row].Count)) + table.LineBreak;
                WriteAsciidoc(new(source.Insert(table.Closing, row), table.Closing + 1), RunKind.Structure, separate: true);
                _view.PlaceTableCell(cell.Block, cell.Row + 1, cell.Column);
            }
            return true;
        }
        int start = _view.SelectionRange?.Start ?? AsciidocCaret;
        int end = _view.SelectionRange?.End ?? start;
        if (backward && start == end && HasPendingPrefix)
        {
            // One of the held spaces goes; the ones left stay held.
            int left = _emptyPosition!.DisplayText.Length - 1;
            if (left > 0) _cellSpaces = (cell, left);
            WriteAsciidoc(RemoveAsciidocSelection(start - 1, end), RunKind.Backspace);
            _cellSpaces = null;
            return true;
        }
        if (start < range.Start || end > range.End) { OpenAsciidocTableSource(cell); return true; }
        if (start == end)
        {
            var mapped = RenderedView.IsWordDeleteKey(key) ? _view.WordRange(forward) : _view.CharacterRange(backward);
            if (mapped is not { } target || target.Start < range.Start || target.End > range.End) return true;
            start = target.Start;
            end = target.End;
        }
        if (start < end)
        {
            WriteAsciidoc(RemoveAsciidocSelection(start, end), backward ? RunKind.Backspace : RunKind.Delete, separate: RenderedView.IsWordDeleteKey(key));
        }
        return true;
    }

    /// <summary>A removed selection or character, its cell kept apart from the delimiter after it as for a deletion key.</summary>
    private AsciidocPlan RemoveAsciidocSelection(int start, int end)
    {
        var plan = AsciidocEditing.Replace(FormattedSource, start, end, "");
        return _view.TableCellAtCaret() is { } cell && TryAsciidocCell(cell, out var range) && start >= range.Start && end <= range.End
            ? AsciidocTables.Separate(plan, _view.Document.Text, range, end) : plan;
    }

    /// <summary>
    /// Refuses an edit at a caret that is in a table but in no cell, as past a row's last border: what would be written or
    /// removed there is the table's own markup.
    /// </summary>
    private bool RefusedBesideCells()
    {
        int at = AsciidocCaret;
        // A table block runs from its opening delimiter: its title and attributes are not part of it.
        if (_view.SelectionRange is not null || _view.TableCellAtCaret() is not null ||
            !_view.Document.Blocks.Any(block => block.Table != null && block.Start <= at && at < block.End)) return false;
        ShowMessage(EditMessages.NoPlace, error: true);
        return true;
    }
}
