using Shared.Tui;
using Terminal.Gui.Input;

namespace Dbx.Tui;

/// <summary>The keys of the Transaction logs tab: the marks, the details, the copy, and the way between the filter and the grid.</summary>
internal sealed partial class TransactionLogsView
{
    // The filter field: Down moves to the grid, Esc clears the text, and Shift+F5 works as in the grid. Delete edits the text. Ctrl+A is the grid's only while
    // the field is empty; with text it selects the text.
    private bool OnFilterKey(Key key)
    {
        ClearNotice();
        if (key == Key.CursorDown)
        {
            _pane.SetFocus();
            return true;
        }

        if (key == Key.Esc && _filter.Text.Length > 0)
        {
            _filter.Text = string.Empty;
            return true;
        }

        if (key == Key.A.WithCtrl && _filter.Text.Length == 0)
        {
            ToggleAll();
            return true;
        }

        return OnRunKey(key);
    }

    // Shift+F5 stops the run after its current database, in the filter as in the grid. Truncating is Delete, in the grid only.
    private bool OnRunKey(Key key)
    {
        if (key == Key.F5.WithShift)
        {
            StopAfterCurrent();
            return true;
        }

        return false;
    }

    // The grid's pane: Up from its top row goes to the filter; its own keys; a printable key goes to the filter; the rest to the grid.
    private bool OnPaneKey(Key key)
    {
        ClearNotice();
        if (key == Key.CursorUp && (_rows.Count == 0 || _model.Position.Row == 0))
        {
            _filter.SetFocus();
            return true;
        }

        if (OnRunKey(key))
        {
            return true;
        }

        // Delete truncates the marked databases, or the cursor's one; in the grid only, as the filter edits its text.
        if (key == Key.Delete)
        {
            Truncate();
            return true;
        }

        if (key == Key.Space)
        {
            ToggleCursor();
            return true;
        }

        if (key == Key.A.WithCtrl)
        {
            ToggleAll();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            FocusFilter();
            return true;
        }

        if (key == Key.Enter)
        {
            ShowDetails();
            return true;
        }

        if (key == Key.C.WithCtrl)
        {
            CopyCell();
            return true;
        }

        if (!key.IsCtrl && !key.IsAlt && key.TryGetPrintableRune(out _))
        {
            FocusFilter();
            _filter.Text += key.AsRune.ToString();
            _filter.InvokeCommand(Command.RightEnd);
            return true;
        }

        if (_grid.HandleKey(key))
        {
            _grid.Redraw();
            return true;
        }

        return false;
    }

    private void FocusFilter()
    {
        _filter.SetFocus();
        _filter.InvokeCommand(Command.RightEnd);
    }

    // Space: marks or unmarks the cursor's row and moves down one row; a row that cannot be marked says why and keeps the cursor.
    private void ToggleCursor()
    {
        if (SelectedRow() is not { } row)
        {
            Notice(NoSelection);
            return;
        }

        int index = _model.Position.Row;
        if (Toggle(row))
        {
            _model.Position.Row = Math.Min(index + 1, _rows.Count - 1);
            _grid.Redraw();
        }
    }

    private bool Toggle(TransactionLogRow row)
    {
        if (!row.CanTruncate)
        {
            Notice($"{row.Info.Database} cannot be truncated: {row.Info.Reason}");
            return false;
        }

        if (!_marks.Remove(row.Info.Database))
        {
            _marks.Add(row.Info.Database);
        }

        ApplyRows();
        return true;
    }

    // Ctrl+A: marks every shown row that can be marked, or clears them when all are.
    private void ToggleAll()
    {
        List<TransactionLogRow> markable = _rows.Where(row => row.CanTruncate).ToList();
        bool clear = markable.All(row => row.Marked);
        foreach (TransactionLogRow row in markable)
        {
            if (clear)
            {
                _marks.Remove(row.Info.Database);
            }
            else
            {
                _marks.Add(row.Info.Database);
            }
        }

        ApplyRows();
    }

    private void ShowDetails()
    {
        if (SelectedRow() is not { } row)
        {
            return;
        }

        // The name is in the text: a title takes the underscores of a name as hotkey markers.
        using var dialog = new ValueDialog(_app, "Transaction log", TransactionLogRows.Details(row), _copy);
        _app.Run(dialog);
    }

    private void CopyCell()
    {
        if (SelectedRow() is not { } row)
        {
            Notice(NoSelection);
            return;
        }

        _copy(TransactionLogRows.FullText(row, _model.Position.Column));
    }

    private const string NoSelection = "No database is selected.";
}
