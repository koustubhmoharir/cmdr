using System.Drawing;
using System.Text;
using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Csvedit.Tui;

/// <summary>
/// The editing of the window: the inline field over a cell (F2, Enter, a double click, or a typed character, which starts the value with that
/// character), the multi-line editor (Shift+F2, or F2 and Enter on a value with a line break), renaming a column (Ctrl+F2), clearing (Delete),
/// cut (Ctrl+X), paste (Ctrl+V and the terminal's paste), and undo and redo (Ctrl+Z, Ctrl+Y).
/// </summary>
/// <remarks>
/// <para>
/// <b>Explicit commit.</b> Nothing changes until a value is committed: Enter, Tab or Shift+Tab in the field, or OK in the multi-line editor. Esc
/// cancels. A commit that changes nothing is no edit. Each change is one call of <see cref="CsvDocument.Edit"/>, so one undo step.
/// </para>
/// <para>
/// <b>Refusals.</b> The document refuses a change that would lose a truncated value or the fields past a row's limit; its message is shown on the
/// message line, and the editor stays open with the value as typed. A file changed on disk closes the field, with its message.
/// </para>
/// </remarks>
internal sealed partial class MainWindow
{
    /// <summary>F2: edits the cursor's cell in the inline field, or in the multi-line editor when its value has a line break.</summary>
    internal static readonly Key EditKey = Key.F2;

    /// <summary>Shift+F2: edits the cursor's cell in the multi-line editor.</summary>
    internal static readonly Key MultilineKey = Key.F2.WithShift;

    /// <summary>Ctrl+F2: renames the cursor's column (edits its header cell).</summary>
    internal static readonly Key RenameKey = Key.F2.WithCtrl;

    /// <summary>Delete: clears the selected cells, or the cursor's cell.</summary>
    internal static readonly Key ClearKey = Key.Delete;

    /// <summary>Ctrl+X: copies the selection, then clears it.</summary>
    internal static readonly Key CutKey = Key.X.WithCtrl;

    /// <summary>Ctrl+V: pastes the application clipboard's text at the cursor.</summary>
    internal static readonly Key PasteKey = Key.V.WithCtrl;

    /// <summary>Ctrl+Z: undoes the last change.</summary>
    internal static readonly Key UndoKey = Key.Z.WithCtrl;

    /// <summary>Ctrl+Y: redoes the last undone change.</summary>
    internal static readonly Key RedoKey = Key.Y.WithCtrl;

    /// <summary>The message of an edit of a truncated value, which is read-only: the same text as the document's refusal.</summary>
    internal const string TruncatedCell = "The value is longer than 32,767 characters and cannot be edited.";

    /// <summary>The message of renaming a column of a file without a header: the same text as the document's refusal.</summary>
    internal const string NoHeader = "The file has no header row.";

    /// <summary>The message of an edit that found the file changed on disk.</summary>
    internal const string FileChanged = "The file changed on disk since it was opened; reload it first.";

    /// <summary>
    /// The palette's key for Edit skipped lines. It is not bound to a key of the grid: the palette raises it, and the palette lists the command only
    /// when the layout skips lines. Alt+F12 is not sent by the terminals csvedit runs in.
    /// </summary>
    internal static readonly Key EditSkippedKey = Key.F12.WithAlt;

    /// <summary>The title of the skipped-lines editor.</summary>
    internal const string SkippedTitle = "Skipped lines";

    /// <summary>The message of Ctrl+Z with nothing to undo.</summary>
    internal const string NothingToUndo = "Nothing to undo";

    /// <summary>The message of Ctrl+Y with nothing to redo.</summary>
    internal const string NothingToRedo = "Nothing to redo";

    /// <summary>The message of Ctrl+V when the application clipboard cannot be read (the same text as mdedit's).</summary>
    internal const string ClipboardUnavailable = "The clipboard isn't available here; use the terminal's paste";

    // The note after the value of a truncated cell on the message line.
    private const string TruncatedNote = " · cut at 32,767 characters, read-only";

    // The inline field open over a cell, or null; the cell it edits (the row is -1 for the header).
    private CellField? _field;
    private int _editRow;
    private int _editColumn;
    private ColumnId _editIdentity;

    /// <summary>Whether an inline field is open (the window's keys then go to the field first).</summary>
    internal bool IsEditing => _field is not null;

    /// <summary>The editing keys. Returns false for a key they do not bind.</summary>
    /// <param name="key">The key.</param>
    private bool HandleEditKey(Key key)
    {
        if (key == EditKey || key == Key.Enter)
        {
            EditCursorCell(multiline: false);
            return true;
        }

        if (key == MultilineKey)
        {
            EditCursorCell(multiline: true);
            return true;
        }

        if (key == RenameKey)
        {
            RenameCursorColumn();
            return true;
        }

        if (key == ClearKey)
        {
            ClearSelection();
            return true;
        }

        if (key == CutKey)
        {
            CutSelection();
            return true;
        }

        if (key == PasteKey)
        {
            PasteFromClipboard();
            return true;
        }

        if (key == UndoKey)
        {
            UndoStep();
            return true;
        }

        if (key == RedoKey)
        {
            RedoStep();
            return true;
        }

        if (key == EditSkippedKey)
        {
            EditSkippedLines();
            return true;
        }

        if (TypedText(key) is { } typed)
        {
            EditCursorCell(multiline: false, typed: typed);
            return true;
        }

        return false;
    }

    // The text a key types, for a printable key without Ctrl or Alt; null otherwise. Typing starts an edit of the cursor's cell with it.
    private static string? TypedText(Key key)
    {
        if (key.IsCtrl || key.IsAlt)
        {
            return null;
        }

        int value = key.AsRune.Value;
        return value >= 0x20 && value != 0x7F ? key.AsRune.ToString() : null;
    }

    /// <summary>The cell under the cursor, clamped to the grid's rows and columns.</summary>
    private void CursorCell(out int row, out int column)
    {
        GridLayout layout = _model.Layout;
        row = Math.Clamp(_model.Position.Row, 0, Math.Max(0, layout.RowCount - 1));
        column = Math.Clamp(_model.Position.Column, 0, Math.Max(0, layout.ColumnCount - 1));
    }

    // F2, Enter and a typed character: edits the cursor's cell. Does nothing while a field is open, or with no rows.
    private void EditCursorCell(bool multiline, string? typed = null)
    {
        if (_field is not null || _model.Layout.RowCount == 0)
        {
            return;
        }

        CursorCell(out int row, out int column);
        EditCell(row, column, multiline, typed);
    }

    /// <summary>
    /// Edits a cell: a truncated value is refused with its message and not opened; a value with a line break, or <paramref name="multiline"/>, opens
    /// the multi-line editor; otherwise the inline field opens over the cell with its value, or with <paramref name="typed"/> in place of it.
    /// </summary>
    /// <param name="row">The row, zero-based.</param>
    /// <param name="column">The column, zero-based.</param>
    /// <param name="multiline">True to open the multi-line editor.</param>
    /// <param name="typed">The text the field starts with, in place of the value (a typed character), or null.</param>
    internal void EditCell(int row, int column, bool multiline, string? typed = null)
    {
        if (_field is not null)
        {
            return;
        }

        ColumnId id = _model.Map[column];
        if (id.IsFormula)
        {
            EditFormula(row, column, id, typed);
            return;
        }

        if (_readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        int fileColumn = id.Index;
        if (_document.Rows.Cell(row, fileColumn).HasFlag(CellState.Truncated))
        {
            ShowMessage(TruncatedCell, error: true);
            return;
        }

        string value = _model.Layout.Data.FullText(row, column);
        if (typed is null && (multiline || IsMultiline(value)))
        {
            EditInDialog(row, column, value);
            return;
        }

        OpenField(row, column, typed ?? value);
    }

    // Whether a value has a line break, which the inline field cannot show exactly.
    private static bool IsMultiline(string value) => value.Contains('\n') || value.Contains('\r');

    // Opens the inline field over a cell (row -1 for the header), with its text, and gives it the focus. Does nothing when the cell is not shown.
    private void OpenField(int row, int column, string text)
    {
        if (_grid.CellRect(row, column) is not { } rect)
        {
            return;
        }

        var field = new CellField(text, rect.Width) { X = rect.X, Y = rect.Y, EnableMultiline = true, SaveKey = SaveKey };
        field.ActionRequested += OnFieldAction;
        _field = field;
        _editRow = row;
        _editColumn = column;
        _editIdentity = _model.Map[column];
        _grid.Add(field);
        field.SetFocus();

        // A field that takes the focus from the keyboard selects its text; the value is edited from its end, as a spreadsheet's F2 does.
        field.ClearAllSelection();
        field.InsertionPoint = TextWidth.Graphemes(text).Count();
    }

    // Closes the inline field, if one is open, without writing it, and gives the focus back to the grid.
    private void CloseField()
    {
        if (_field is not { } field)
        {
            return;
        }

        _field = null;
        _formulaField = null;
        ResetFormulaPick();
        _grid.Remove(field);
        field.Dispose();
        _grid.SetFocus();
    }

    // The keys the inline field asks for: a commit writes the value and then moves (Enter down, Tab right, Shift+Tab left); a refused commit keeps
    // the field open with its message; Esc closes it; F2 moves the value to the multi-line editor.
    private void OnFieldAction(CellFieldAction action)
    {
        if (_field is not { } field)
        {
            return;
        }

        int row = _editRow;
        int column = _editColumn;
        string value = field.Text;
        if (action == CellFieldAction.Cancel)
        {
            bool editingFormula = _editIdentity.IsFormula || _formulaField is not null;
            CloseField();
            if (editingFormula)
            {
                ClearMessage();
                RefreshBars();
            }

            return;
        }

        if (action == CellFieldAction.Multiline)
        {
            if (_formulaField is not null)
            {
                return;
            }

            CloseField();
            EditInDialog(row, column, value);
            return;
        }

        bool changedOnDisk = false;
        string? error = _formulaField is { } formula
            ? WriteFormula(formula, field)
            : WriteValue(row, column, value, out changedOnDisk);
        if (error is not null)
        {
            ShowMessage(error, error: true);
            if (!changedOnDisk)
            {
                return;
            }
        }

        if (error is null && (_formulaField is not null || _editIdentity.IsFormula))
        {
            ClearMessage();
        }

        CloseField();
        DocumentChanged();
        if (error is null && row >= 0)
        {
            switch (action)
            {
                case CellFieldAction.Commit:
                    _model.Position.ClearRange();
                    _model.Layout.Move(_model.Position, GridMove.Down, pageRows: 1);
                    break;
                case CellFieldAction.NextCell:
                    MoveCell(1);
                    break;
                case CellFieldAction.PreviousCell:
                    MoveCell(-1);
                    break;
            }
        }

        _grid.Redraw();
        RefreshBars();

        // Ctrl+S: the value is committed as Enter would (without the move), then the document is saved. A refused commit saves nothing.
        if (error is null && action == CellFieldAction.Save)
        {
            RequestSave(then: null);
        }
    }

    // Opens the multi-line editor over a cell (row -1 for the header) with its value. The dialog's OK writes it; an error stays in the dialog. Its
    // Ctrl+S writes it and then saves the document, when the write succeeds.
    // The editor is in this window's tab: the commit and the save follow its answer. A refused commit stays in the editor with its error.
    private void EditInDialog(int row, int column, string value)
    {
        string title = row < 0 ? $"Rename column {_model.Layout.Data.Header(column)}" : $"Edit {_model.Layout.Data.Header(column)}";
        ValueEditorDialog.Ask(Ui, this, title, value, _document.Layout.Newline, text => WriteValue(row, column, text, out _), EndValueEdit);
    }

    // The window after a multi-line editor closed: the document is shown as it is, and Ctrl+S in the editor saves it.
    private void EndValueEdit(ValueEditorOutcome outcome)
    {
        if (_disposed)
        {
            return;
        }

        DocumentChanged();
        if (outcome == ValueEditorOutcome.Saved)
        {
            RequestSave(then: null);
        }
    }

    // Writes a value to a cell (row -1 for the header cell), as one undo step. Returns the message when the write is refused, or null when it is
    // written or changes nothing. A change of the file on disk is reported with changedOnDisk, so that the caller closes the field.
    private string? WriteValue(int row, int column, string value, out bool changedOnDisk)
    {
        changedOnDisk = false;
        ColumnId id = _model.Map[column];
        if (id.IsFormula)
        {
            return TryEditFormulas(_document.Formulas.Rename(id.Index, value));
        }

        int fileColumn = id.Index;
        string current = row < 0 ? HeaderValue(fileColumn) : _model.Layout.Data.FullText(row, column);
        if (current == value)
        {
            return null;
        }

        if (row < 0)
        {
            return TryEdit(o => o.SetHeaderCells(fileColumn, [value]), out changedOnDisk);
        }

        return TryEdit(o => o.SetCells(row, fileColumn, [[value]]), out changedOnDisk);
    }

    // The raw header of a file column, or empty for a column the header does not have.
    private string HeaderValue(int fileColumn)
    {
        IReadOnlyList<string> header = _document.Rows.HeaderFields;
        return fileColumn < header.Count ? header[fileColumn] : string.Empty;
    }

    /// <summary>
    /// Runs an edit of the document. Returns null when it was made, or the message of why it was refused: the document's refusal, or the file's
    /// change on disk (<paramref name="changedOnDisk"/> then true).
    /// </summary>
    private string? TryEdit(Action<Overlay> operation, out bool changedOnDisk)
    {
        changedOnDisk = false;
        if (BusyMessage() is { } busy)
        {
            return busy;
        }

        if (_readOnly)
        {
            return ReadOnlyMessage;
        }

        try
        {
            _document.Edit(operation);
        }
        catch (CsvEditException ex)
        {
            return ex.Message;
        }
        catch (FileChangedException)
        {
            changedOnDisk = true;
            return FileChanged;
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }

        AfterEdit();
        return null;
    }

    // Edit skipped lines (palette only): the skipped lines are edited in the multi-line editor, and the commit replaces them as one edit. Offered only
    // when the layout skips lines. The text is what the save writes; the save then sets the skip count to its number of lines.
    private void EditSkippedLines()
    {
        if (_readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            return;
        }

        string original;
        try
        {
            original = _document.SkippedText();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        ValueEditorDialog.Ask(Ui, this, SkippedTitle, original, _document.Layout.Newline, text => text == original ? null : TryEdit(o => o.SetSkippedText(text), out _), EndValueEdit);
    }

    // F2 on the header: renames the cursor's column in the inline field over its header cell, or in the multi-line editor.
    private void RenameCursorColumn()
    {
        if (_field is not null)
        {
            return;
        }

        CursorCell(out _, out int column);
        ColumnId id = _model.Map[column];
        if (!id.IsFormula && _readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        if (!id.IsFormula && !_document.Layout.HasHeader)
        {
            ShowMessage(NoHeader, error: true);
            return;
        }

        string value = id.IsFormula
            ? _document.Formulas.Columns.First(formula => formula.Id == id.Index).Name
            : HeaderValue(id.Index);
        if (IsMultiline(value))
        {
            EditInDialog(-1, column, value);
            return;
        }

        OpenField(-1, column, value);
    }

    // Delete: clears the selection (or the cursor's cell) in one step. Cells past the end of a row are not added to it.
    private void ClearSelection()
    {
        if (_field is not null || _model.Layout.RowCount == 0)
        {
            return;
        }

        GridRange range = _grid.SelectedRange ?? CursorRange();
        if (Enumerable.Range(range.FirstColumn, range.ColumnCount).All(column => _model.Map[column].IsFormula))
        {
            FormulaSet next = _document.Formulas;
            foreach (int column in Enumerable.Range(range.FirstColumn, range.ColumnCount))
                next = next.SetRange(_model.Map[column].Index, range.FirstRow, range.LastRow, null);
            string? error = TryEditFormulas(next);
            if (error is not null) ShowMessage(error, error: true);
            else DocumentChanged();
            return;
        }
        if (FileClearRange(range) is { } fileRange && ClearRange(fileRange))
        {
            DocumentChanged();
        }
    }

    // Ctrl+X: copies the selection (as Ctrl+C does), then clears it. A copy that is refused clears nothing.
    private void CutSelection()
    {
        if (_field is not null || _model.Layout.RowCount == 0)
        {
            return;
        }

        GridRange range = _grid.SelectedRange ?? CursorRange();
        if (FileClearRange(range, cut: true) is not { } fileRange)
        {
            return;
        }

        if (_readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        if (!CopySelection(asCsv: false) || !ClearRange(fileRange))
        {
            return;
        }

        DocumentChanged();
        long cells = (long)range.RowCount * range.ColumnCount;
        ShowMessage(cells == 1 ? "Cut 1 cell" : FormattableString.Invariant($"Cut {cells:N0} cells"), error: false);
    }

    /// <summary>Projects the selected rectangle to the file before Delete or Cut does any work.</summary>
    private GridRange? FileClearRange(GridRange range, bool cut = false)
    {
        IReadOnlyList<int> columns = _model.Map.FileColumns(Enumerable.Range(range.FirstColumn, range.ColumnCount));
        if (columns.Count != range.ColumnCount)
        {
            ShowMessage(cut ? "Cannot cut formula cells" : "Clear file and formula cells separately", error: true);
            return null;
        }

        return new GridRange(range.FirstRow, columns[0], range.LastRow, columns[^1]);
    }

    // Clears a range of file cells as one edit. A row shorter than the range's first column has nothing to clear; a row's cells past its end are
    // left out, so that no field is appended to clear them. Returns true when the edit was made (or nothing needed clearing), false when refused.
    private bool ClearRange(GridRange range)
    {
        var empty = new string[range.ColumnCount];
        Array.Fill(empty, string.Empty);
        var block = new List<IReadOnlyList<string>>(range.RowCount);
        for (int row = range.FirstRow; row <= range.LastRow; row++)
        {
            int present = Math.Clamp(_document.Rows.Fields(row).Count - range.FirstColumn, 0, range.ColumnCount);
            block.Add(new ArraySegment<string>(empty, 0, present));
        }

        if (block.All(cells => cells.Count == 0))
        {
            return true;
        }

        string? error = TryEdit(o => o.SetCells(range.FirstRow, range.FirstColumn, block), out _);
        if (error is null)
        {
            return true;
        }

        ShowMessage(error, error: true);
        return false;
    }

    // Ctrl+V: the application clipboard's text, pasted at the cursor.
    private void PasteFromClipboard()
    {
        if (_field is not null)
        {
            return;
        }

        if (_readOnly && !_model.Map.HasFormulas)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        if (App?.Clipboard is not { } clipboard || !clipboard.TryGetClipboardData(out string text))
        {
            ShowMessage(_readOnly ? ReadOnlyMessage : ClipboardUnavailable, error: true);
            return;
        }

        PasteText(text);
    }

    /// <summary>
    /// Pastes text as a block at the top left cell of the selection, or at the cursor, as one edit. The block is then selected, with that cell current. A single value fills the selection. The text is parsed by <see cref="CsvPaste"/>; rows past the last row are added. A refused
    /// paste says why and changes nothing.
    /// </summary>
    /// <param name="text">The text pasted.</param>
    internal void PasteText(string text)
    {
        if (_readOnly && !_model.Map.HasFormulas)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        (IReadOnlyList<IReadOnlyList<string>>? rows, string? error) = CsvPaste.Parse(text, _document.Layout);
        if (rows is null)
        {
            ShowMessage(_readOnly ? ReadOnlyMessage : error ?? CsvPaste.Empty, error: true);
            return;
        }

        CursorCell(out int row, out int column);
        if (_grid.SelectedRange is { } selected)
        {
            (row, column) = (selected.FirstRow, selected.FirstColumn);
            if (rows is [[var value]])
            {
                string[] filled = new string[selected.ColumnCount];
                Array.Fill(filled, value);
                rows = Enumerable.Repeat<IReadOnlyList<string>>(filled, selected.RowCount).ToArray();
            }
        }

        int existingWidth = Math.Min(rows.Max(cells => cells.Count), _model.Map.Count - column);
        if (Enumerable.Range(column, existingWidth).Any(view => _model.Map[view].IsFormula))
        {
            ShowMessage("Paste would cover a formula column", error: true);
            return;
        }

        if (_readOnly)
        {
            ShowMessage(ReadOnlyMessage, error: true);
            return;
        }

        int fileColumn = _model.Map[column].Index;
        if (TryEdit(o => o.SetCells(row, fileColumn, rows), out _) is { } refused)
        {
            ShowMessage(refused, error: true);
            return;
        }

        // The cells pasted are in view, also where the selection reached from far away.
        _model.Position.ClearRange();
        _model.Position.Row = row;
        _model.Position.Column = column;
        DocumentChanged();
        int width = rows.Max(cellsOfRow => cellsOfRow.Count);
        if (rows.Count > 1 || width > 1)
        {
            // The columns that the paste added are there only now.
            _model.Position.AnchorRow = Math.Min(row + rows.Count, _model.Layout.RowCount) - 1;
            _model.Position.AnchorColumn = Math.Min(column + width, _model.Map.Count) - 1;
            _grid.Redraw();
        }

        long cells = rows.Sum(cellsOfRow => (long)cellsOfRow.Count);
        ShowMessage(cells == 1 ? "Pasted 1 cell" : FormattableString.Invariant($"Pasted {cells:N0} cells"), error: false);
    }

    // Ctrl+Z: undoes the last change of the document, and shows its note when it has one.
    private void UndoStep()
    {
        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            return;
        }

        int fileColumns = _model.Map.FileColumnCount;
        bool undone;
        try
        {
            undone = _document.Undo();
        }
        catch (InvalidOperationException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (!undone)
        {
            ShowMessage(NothingToUndo, error: false);
            return;
        }

        DocumentChanged();
        DropSelectionOfOtherColumns(fileColumns);
        RestoreCursor();
        if (_document.LastNote is { } note)
        {
            ShowMessage(note, error: false);
        }
    }

    // An undo or redo that adds or removes file columns does not say which, so a selection by column number could be of other columns
    // than those selected: it is cleared.
    private void DropSelectionOfOtherColumns(int fileColumnsBefore)
    {
        if (_model.Map.FileColumnCount != fileColumnsBefore)
        {
            _model.Position.ClearRange();
            ClearColumnSelection();
        }
    }

    // Puts the cursor where the step undone or redone says. A range from another cell would change its shape, so it is dropped.
    private void RestoreCursor()
    {
        GridPosition position = _model.Position;
        if (_document.CursorAfterStep is not { } place)
        {
            return;
        }

        int row = Math.Clamp(place.Row, 0, Math.Max(0, _document.RowCount - 1));
        int column = Math.Clamp(place.Column, 0, Math.Max(0, _model.Map.Count - 1));
        if ((row, column) != (position.Row, position.Column))
        {
            position.ClearRange();
            position.Row = row;
            position.Column = column;
            _grid.Redraw();
        }
    }

    // Ctrl+Y: redoes the last undone change, and shows its note when it has one.
    private void RedoStep()
    {
        if (BusyMessage() is { } busy)
        {
            ShowMessage(busy, error: true);
            return;
        }

        int fileColumns = _model.Map.FileColumnCount;
        bool redone;
        try
        {
            redone = _document.Redo();
        }
        catch (InvalidOperationException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (!redone)
        {
            ShowMessage(NothingToRedo, error: false);
            return;
        }

        DocumentChanged();
        DropSelectionOfOtherColumns(fileColumns);
        RestoreCursor();
        if (_document.LastNote is { } note)
        {
            ShowMessage(note, error: false);
        }
    }

    // The notes of the cursor's row and cell on the message line: a malformed row's reason, a truncated cell's read-only note, and the fields of a
    // row that are past the field limit and not shown.
    private string CellNotes(int row, int column)
    {
        var notes = new StringBuilder();
        if (_document.Rows.MalformedReason(row) is { } reason)
        {
            notes.Append(" · malformed: ").Append(reason);
        }

        if (_model.Map.FileColumn(column) is { } fileColumn && _document.Rows.Cell(row, fileColumn).HasFlag(CellState.Truncated))
        {
            notes.Append(TruncatedNote);
        }

        int hidden = _document.Rows.HiddenFields(row);
        if (hidden > 0)
        {
            notes.Append(FormattableString.Invariant($" · +{hidden:N0} fields not shown"));
        }

        return notes.ToString();
    }

    // Keeps the inline field over its cell when the grid scrolls; hidden while the cell is not shown.
    private void FollowField()
    {
        if (_field is not { } field)
        {
            return;
        }

        _editColumn = _model.Map.ViewOf(_editIdentity);
        Rectangle? placement = _grid.CellRect(_editRow, _editColumn);
        if (placement is { } rect)
        {
            field.Visible = true;
            field.X = rect.X;
            field.Y = rect.Y;
        }
        else
        {
            field.Visible = false;
        }
    }
}
