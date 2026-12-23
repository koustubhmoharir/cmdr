using Csvedit.Core.Document;
using Terminal.Gui.Input;

namespace Csvedit.Tui;

/// <summary>
/// The row operations of the window: Alt+I (or Ins) inserts an empty row below the cursor's row, Alt+Shift+I (or Alt+Ins) above it (the cursor moves to the new row, in the same
/// column); Ctrl+D duplicates the selected rows (or the cursor's row) below them; Alt+Delete deletes them (the cursor keeps its row index, clamped);
/// Alt+Up and Alt+Down move them by one row (the selection and the cursor move with them).
/// </summary>
/// <remarks>
/// Each operation is one edit through <see cref="TryEdit"/>, so one undo step; a refusal (a duplicate of a truncated row, say, or a busy document)
/// is shown on the message line and nothing changes. On a document with no rows, Alt+I inserts the first row.
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>Alt+I: inserts an empty row below the cursor's row, as Ins does. Alt is for rows and Ctrl for columns.</summary>
    internal static readonly Key InsertKey = Key.I.WithAlt;

    /// <summary>Alt+Shift+I: inserts an empty row above the cursor's row, as Alt+Ins does.</summary>
    internal static readonly Key InsertAboveKey = Key.I.WithAlt.WithShift;

    /// <summary>Ctrl+D: duplicates the selected rows below them.</summary>
    internal static readonly Key DuplicateKey = Key.D.WithCtrl;

    /// <summary>Alt+Delete: deletes the selected rows.</summary>
    internal static readonly Key DeleteRowsKey = Key.Delete.WithAlt;

    /// <summary>Alt+Up: moves the selected rows up by one.</summary>
    internal static readonly Key MoveUpKey = Key.CursorUp.WithAlt;

    /// <summary>Alt+Down: moves the selected rows down by one.</summary>
    internal static readonly Key MoveDownKey = Key.CursorDown.WithAlt;

    /// <summary>The row keys. Returns false for a key they do not bind.</summary>
    private bool HandleRowKey(Key key)
    {
        if (key == InsertKey || key == Key.InsertChar)
        {
            InsertRow(above: false);
            return true;
        }

        if (key == InsertAboveKey || key == Key.InsertChar.WithAlt)
        {
            InsertRow(above: true);
            return true;
        }

        if (key == DuplicateKey)
        {
            DuplicateSelectedRows();
            return true;
        }

        if (key == DeleteRowsKey)
        {
            DeleteSelectedRows();
            return true;
        }

        if (key == MoveUpKey)
        {
            MoveSelectedRows(-1);
            return true;
        }

        if (key == MoveDownKey)
        {
            MoveSelectedRows(1);
            return true;
        }

        return false;
    }

    // Inserts an empty row below (or above) the cursor's row, or the first row of a document with no rows, and moves the cursor to it.
    private void InsertRow(bool above)
    {
        RowCommandCell(out int row, out int column);
        int at = _document.RowCount == 0 ? 0 : above ? row : row + 1;
        if (!ApplyRowEdit(o => o.InsertRows(at, 1)))
        {
            return;
        }

        _model.Position.ClearRange();
        _model.Position.Row = at;
        _model.Position.Column = column;
        DocumentChanged();
    }

    // Duplicates the selected rows (or the cursor's row) right below them. The cursor and the selection stay where they are.
    private void DuplicateSelectedRows()
    {
        if (_document.RowCount == 0)
        {
            return;
        }

        (int first, int count) = TargetRows();
        if (ApplyRowEdit(o => o.DuplicateRows(first, count)))
        {
            DocumentChanged();
        }
    }

    // Deletes the selected rows (or the cursor's row). The cursor keeps its row index, clamped to the rows left; the selection is dropped.
    private void DeleteSelectedRows()
    {
        if (_document.RowCount == 0)
        {
            return;
        }

        RowCommandCell(out int row, out int column);
        (int first, int count) = TargetRows();
        if (!ApplyRowEdit(o => o.DeleteRows(first, count)))
        {
            return;
        }

        _model.Position.ClearRange();
        _model.Position.Row = Math.Clamp(row, 0, Math.Max(0, _document.RowCount - 1));
        _model.Position.Column = column;
        DocumentChanged();
    }

    // Moves the selected rows (or the cursor's row) by one row up (delta -1) or down (delta 1). The block moves past the row it passes; the
    // cursor and the selection move with it. Nothing moves past the first or the last row.
    private void MoveSelectedRows(int delta)
    {
        if (_document.RowCount == 0)
        {
            return;
        }

        (int first, int count) = TargetRows();
        bool blocked = delta < 0 ? first == 0 : first + count >= _document.RowCount;
        if (blocked)
        {
            return;
        }

        int to = delta < 0 ? first - 1 : first + 1;
        if (!ApplyRowEdit(o => o.MoveRows(first, count, to)))
        {
            return;
        }

        if (_menuTarget is { Row: int row } target && (_grid.SelectedRange is null || OutsideSelectedRange))
        {
            _model.Position.ClearRange();
            _model.Position.Row = row;
            _model.Position.Column = target.Column;
        }
        _model.Position.Row += delta;
        if (_model.Position.AnchorRow is { } anchor)
        {
            _model.Position.AnchorRow = anchor + delta;
        }

        DocumentChanged();
    }

    // The rows a row operation acts on: the selected rows, or the cursor's row alone. The first row and the count.
    private (int First, int Count) TargetRows()
    {
        if (!OutsideSelectedRange && _grid.SelectedRange is { } range)
        {
            return (range.FirstRow, range.RowCount);
        }

        RowCommandCell(out int row, out _);
        return (row, 1);
    }

    // Runs a row operation as one edit. A refusal or a busy document is shown on the message line, and the operation changed nothing; returns
    // true when it was made.
    private bool ApplyRowEdit(Action<Overlay> operation)
    {
        string? error = TryEdit(operation, out _);
        if (error is null)
        {
            return true;
        }

        ShowMessage(error, error: true);
        return false;
    }
}
