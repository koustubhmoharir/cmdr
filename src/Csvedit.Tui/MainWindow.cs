using Csvedit.Core.Document;
using Csvedit.Core.Formulas;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Csvedit.Tui;

/// <summary>
/// The borderless main window: the title bar on the first row (the file name on the left, the row and column on the right), the grid, the
/// message line (the cursor cell's column and value, or a message in its place), and the key hints on the last row.
/// </summary>
/// <remarks>
/// <para>
/// <b>Document.</b> The window opens the file's document on its layout, and the index scan posts its batches through <c>invoke</c>, each followed
/// by <see cref="DocumentChanged"/>, which refreshes the grid, the title and the message line. The document is closed with the window, or when
/// Alt+L reopens the file with another layout.
/// </para>
/// <para>
/// <b>Keys.</b> The grid takes the cursor keys, Home, End, Page Up and Page Down (see <see cref="DataGrid.HandleKey"/>); Tab and Shift+Tab move to
/// the next and the previous cell, wrapping to the next row. Alt+F freezes the columns through the cursor's column, Ctrl+Space selects the
/// cursor's column, Alt+L opens the Layout dialog, Shift+F1 shows the file path, Ctrl+O shows the picker over the window (a file chosen there
/// replaces it), Ctrl+F1 shows the command palette, and Ctrl+Q quits.
/// </para>
/// <para>
/// <b>Remembered.</b> The frozen columns are saved in the layout memory when they change, and a remembered count is restored on opening (and
/// after a reopen) once the columns are known. The cursor is kept across a reopen, clamped to the rows and columns the new layout has.
/// </para>
/// <para>
/// <b>Messages.</b> A message stays for <see cref="MessageDuration"/> or until the next key, whichever is first. The delay runs through the scheduler,
/// so tests drive the expiry.
/// </para>
/// </remarks>
internal sealed partial class MainWindow : Window
{
    /// <summary>How long a message stays on the message line.</summary>
    internal static readonly TimeSpan MessageDuration = TimeSpan.FromSeconds(4);

    /// <summary>Shift+F1: the file path menu.</summary>
    internal static readonly Key FilePathKey = Key.F1.WithShift;

    /// <summary>Alt+Z: freezes the columns through the cursor's column, or unfreezes them.</summary>
    internal static readonly Key FreezeKey = Key.Z.WithAlt;

    /// <summary>Alt+L: the Layout dialog, which reopens the file with the layout chosen.</summary>
    internal static readonly Key LayoutKey = Key.L.WithAlt;

    /// <summary>Ctrl+Space: selects the cursor's column, or clears its selection.</summary>
    internal static readonly Key SelectColumnKey = Key.Space.WithCtrl;

    /// <summary>The position's text while the index is still reading the file.</summary>
    internal const string Reading = "… reading";

    // The glyph after the file name that marks the name as clickable, as mdedit's title bar shows it.
    private const string ClickableGlyph = " ▾";

    private readonly Func<(PickOutcome Outcome, OpenedCsv? File)> _pickFile;
    private readonly Func<TimeSpan, Action, Action> _schedule;
    private readonly Action<Action> _invoke;
    private readonly LayoutMemory _layouts;
    private readonly OpenedCsv _opened;
    private readonly TitleBar _titleBar;
    private readonly DataGrid _grid;
    private readonly MessageLine _message;
    private readonly HintsLine _hints;
    private readonly GridSearchController _search;
    private readonly DocumentOptions? _options;
    private CsvDocument _document;
    private FormulaEngine _formulaEngine;
    private CsvGridModel _model;
    private Action? _cancelExpiry;
    private Exception? _failureShown;
    private bool _disposed;
    private IEditorHost? _host;

    /// <summary>
    /// The workspace that hosts the window, or null when it runs on its own. Setting it hides the title bar (the tab shows the name and the star)
    /// and gives its row to the grid; the read-only mark and the position move to the message line (see <see cref="RefreshBars"/>).
    /// </summary>
    internal IEditorHost? Host
    {
        get => _host;
        set
        {
            _host = value;
            _titleBar.Visible = value is null;
            _grid.Y = value is null ? 1 : 0;
            RefreshBars();
        }
    }
    internal IEditorSession? Session { get; set; }
    internal event Action? SessionChanged;
    internal long SessionRevision { get; private set; }
    private CsvDocument? _revisionDocument;
    private long _revisionVersion;
    private FormulaSet? _revisionFormulas;
    internal bool SessionBusy => _savePending || BusyMessage() is not null;
    internal string? SessionLossWarning => _document.Formulas.Columns.Any(c => c.Ranges.Any()) ? "Formula columns are session-only and will be lost." : null;
    internal bool PrepareSessionLeave() { if (_field is not null) OnFieldAction(CellFieldAction.Commit); return _field is null; }

    // The background job of the document (a save or a consolidation), and what it is. Its result is handled on the UI thread once it completes
    // (see FinishJob). Null when none runs.
    private Task? _job;
    private JobKind _jobKind;

    // Whether the message line shows a progress message, which is cleared when the job completes.
    private bool _progress;

    // A save waiting for the index to finish reading the file; the action that runs once a save succeeds (the unsaved-changes flow); and a
    // consolidation to start when the index completes.
    private bool _savePending;
    private Action? _afterSave;
    private bool _consolidatePending;

    // The position to restore once the rows and columns it refers to exist (a reopen keeps the cursor; a remembered frozen count is restored).
    // Null when there is nothing to restore.
    private (int Row, ColumnId Column)? _pendingCursor;
    private int? _pendingFrozen;

    // The frozen count last remembered (or read from the store), so that a freeze that does not change it saves nothing.
    private int _savedFrozen;

    /// <summary>
    /// Creates the window over a file on its layout, with the frozen columns restored, and opens its document. The index scan starts in the
    /// background.
    /// </summary>
    /// <param name="file">The file to show.</param>
    /// <param name="layout">How the file is read: the layout chosen or remembered for it.</param>
    /// <param name="frozenColumns">The frozen columns to restore (0 for none); clamped to the column count once it is known.</param>
    /// <param name="layouts">Where the frozen columns and the layouts are remembered.</param>
    /// <param name="pickFile">Shows the picker for Ctrl+O, and reports what it did.</param>
    /// <param name="invoke">
    /// Runs an action on the UI thread: the application's <c>Invoke</c>. Tests pass a queue that they drain, so the scan's batches are applied
    /// deterministically.
    /// </param>
    /// <param name="schedule">
    /// Runs an action once after a delay on the UI thread, and returns a function that cancels it. Null uses the application's timers. Tests
    /// pass a fake.
    /// </param>
    /// <param name="options">
    /// The limits of the document (see <see cref="DocumentOptions"/>); the defaults when null. Tests pass small budgets to exercise the consolidation.
    /// </param>
    /// <param name="watchDisk">
    /// Whether the file is checked for a change on disk once a second while the window runs. Tests pass false and call
    /// <see cref="CheckExternalChange"/> themselves.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="frozenColumns"/> is negative.</exception>
    /// <exception cref="IOException">The document's file cannot be opened.</exception>
    public MainWindow(
        OpenedCsv file,
        CsvLayout layout,
        int frozenColumns,
        LayoutMemory layouts,
        Func<(PickOutcome Outcome, OpenedCsv? File)> pickFile,
        Action<Action> invoke,
        Func<TimeSpan, Action, Action>? schedule = null,
        DocumentOptions? options = null,
        bool watchDisk = true)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentOutOfRangeException.ThrowIfNegative(frozenColumns);
        ArgumentNullException.ThrowIfNull(layouts);
        ArgumentNullException.ThrowIfNull(pickFile);
        ArgumentNullException.ThrowIfNull(invoke);

        _opened = file;
        _layouts = layouts;
        _pickFile = pickFile;
        _invoke = invoke;
        _schedule = schedule ?? ScheduleOnApp;
        _options = options;
        _isNew = file.IsNew;
        _watchDisk = watchDisk;
        _document = OpenDocument(layout, createNewOnly: file.IsNew);
        _formulaEngine = CreateFormulaEngine(_document);
        _model = new CsvGridModel(_document, _formulaEngine, UpdateFormulaViewport);
        _revisionDocument = _document;
        _revisionVersion = _document.Version;
        _revisionFormulas = _document.Formulas;
        _savedFrozen = frozenColumns;
        _pendingFrozen = frozenColumns > 0 ? frozenColumns : null;

        // No border: the title bar, the grid, the message line and the hints fill the window.
        BorderStyle = LineStyle.None;
        _titleBar = new TitleBar { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _titleBar.FileNameClicked += (_, _) => ShowFilePath();
        // The grid takes the focus back from the search bar's field when Enter or Tab hands it over; the window's keys still come through the window.
        _grid = new DataGrid { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(2), AllowsRangeSelection = true, AreaFreezeControls = true, CanFocus = true };
        _grid.Show(_model);
        _grid.Clicked += () =>
        {
            RefreshBars();
            SaveFrozen();
        };
        _grid.CellActivated += (row, column) => EditCell(row, column, multiline: false);
        _grid.CellRightClicked += (row, column) => ShowContextCommands(row, column);
        _grid.Scrolled += FollowField;
        _grid.ColumnRightClicked += column => ShowContextCommands(null, column);
        _grid.FreezeRefused += message => ShowMessage(message, error: true);
        _grid.PasteRequested += text =>
        {
            if (_field is null)
            {
                OnTerminalPaste(text);
            }
        };
        _message = new MessageLine { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };

        // The search bar takes the row above the hints, when it is open (see ShowSearchBar). The search is the shared one of the grids (dbx's).
        _search = new GridSearchController(this) { FindAsync = FindMatchAsync, Invoke = _invoke };
        _search.Bar.X = 0;
        _search.Bar.Y = Pos.AnchorEnd(2);
        _search.Bar.Width = Dim.Fill();
        _search.Bar.Height = 1;
        _search.Bar.Visible = false;

        // Alt+N counts from the bar too: the field declines it, so the bar passes it on to the window (see MainWindow.CountMatchingRows).
        _search.Bar.PassThroughKeys.Add(CountKey);

        // Ctrl+R and Ctrl+H open the Replace dialog from the bar too, as Alt+N counts from it.
        _search.Bar.PassThroughKeys.Add(ReplaceKey);
        _search.Bar.PassThroughKeys.Add(ReplaceAliasKey);
        Add(_titleBar, _grid, _message, _hints, _search.Bar);
        WriteRaw = sequence => App?.Driver?.WriteRaw(sequence);

        ApplyPending();
        _formulaEngine.Update(_model.Map);
        _hints.Show(CsveditHints.Grid, CsveditHints.Right);
        RefreshBars();
    }

    /// <summary>The document shown, for the tests.</summary>
    internal CsvDocument Document => _document;

    /// <summary>The grid's model: the layout, the cursor and the column selection, for the tests.</summary>
    internal CsvGridModel Model => _model;

    /// <summary>The search of the grid (the search bar and its query), for the tests.</summary>
    internal GridSearchController Search => _search;

    /// <summary>
    /// Writes a raw control sequence to the terminal: the OSC 52 of a copy. The application's driver by default; a test replaces it to read what
    /// would be written.
    /// </summary>
    internal Action<string> WriteRaw { get; set; }

    /// <summary>The file chosen with Ctrl+O before the window stopped, or null. The host opens it next.</summary>
    public OpenedCsv? SwitchTo { get; private set; }

    /// <summary>True once the window has stopped because of a quit or a switch.</summary>
    internal bool Stopped { get; private set; }

    /// <summary>The name of the file, as the title bar shows it.</summary>
    private string FileName => System.IO.Path.GetFileName(_opened.Path);

    /// <summary>The application, for the dialogs. Only used while the window runs.</summary>
    private IApplication Ui => App ?? throw new InvalidOperationException("The window is not running in an application.");

    /// <summary>
    /// Called on the UI thread after each change of the document: the index scan's batches, and later the edits. The grid's layout follows the
    /// document (see <see cref="CsvGridModel.Refresh"/>), a pending position is restored when its rows and columns exist, and the title, the
    /// message line and the failure of the scan are updated. Ignored once the window is disposed.
    /// </summary>
    internal void DocumentChanged()
    {
        if (_disposed)
        {
            return;
        }

        if (!ReferenceEquals(_revisionDocument, _document) || (_jobKind is not (JobKind.Save or JobKind.Consolidation) && _revisionVersion != _document.Version) || !ReferenceEquals(_revisionFormulas, _document.Formulas))
            SessionRevision++;
        FinishJob();
        _revisionDocument = _document;
        _revisionVersion = _document.Version;
        _revisionFormulas = _document.Formulas;
        GridLayout previousLayout = _model.Layout;
        _model.Refresh();
        ApplyPending();
        _formulaEngine.Update(_model.Map);
        FinishFormulaCopy();
        if (!ReferenceEquals(previousLayout, _model.Layout))
        {
            FollowField();
        }

        _grid.Redraw();
        if (_document.Failure is { } failure && !ReferenceEquals(failure, _failureShown))
        {
            _failureShown = failure;
            if (_formulaEngine.Message != failure.Message)
            {
                ShowMessage(failure.Message, error: true);
            }
        }

        StartWaiting();
        RefreshBars();
        SessionChanged?.Invoke();
        FlushSessionSave();
    }

    /// <summary>Shows a message in place of the cursor cell's text, for <see cref="MessageDuration"/> or until the next key.</summary>
    /// <param name="text">The message.</param>
    /// <param name="error">Whether the message reports an error.</param>
    internal void ShowMessage(string text, bool error)
    {
        _cancelExpiry?.Invoke();
        _message.ShowMessage(text, error);
        _cancelExpiry = _schedule(MessageDuration, ExpireMessage);
    }

    /// <summary>
    /// The window's keys that the grid does not take: Ctrl+Q quits, Ctrl+O opens the picker, Ctrl+F1 the palette, Shift+F1 the file path, Alt+L the
    /// Layout dialog, Tab and Shift+Tab move between cells, Alt+F freezes and Ctrl+Space selects the cursor's column. Any key clears a message
    /// first.
    /// </summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        ClearMessage();

        if (key == Key.Esc && _field is not null)
        {
            OnFieldAction(CellFieldAction.Cancel);
            return true;
        }

        if (key == Key.Esc && (CancelFormulaCopy() || CancelRecalculation()))
        {
            return true;
        }

        if (_savePending && key == Key.Esc)
        {
            CancelPendingSave();
            return true;
        }

        if (key == Key.Esc && CancelReplaceOnEsc())
        {
            return true;
        }

        if (key == Key.Esc && CancelColumnsOnEsc())
        {
            return true;
        }

        if (key == Key.Q.WithCtrl)
        {
            if (Host is { } host) host.Quit(); else Guard(Stop);
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        // While the inline field is open it takes the keys; a key it leaves is not the grid's, so the window takes none of them.
        if (_field is not null)
        {
            return true;
        }

        if (key == SaveKey)
        {
            RequestSave(then: null);
            return true;
        }

        if (key == RecalculateKey)
        {
            RecalculateFormulas();
            return true;
        }

        if (key == FilePathKey && Host is null)
        {
            ShowFilePath();
            return true;
        }

        if (key == LayoutKey)
        {
            ChangeLayout();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            if (Host is { } host) host.Browse(); else Guard(OpenPicker);
            return true;
        }

        if (key == SelectColumnKey)
        {
            _grid.ToggleCursorColumn();
            RefreshBars();
            return true;
        }

        if (key == FreezeKey)
        {
            _grid.ToggleFreezeAtCursor();
            SaveFrozen();
            RefreshBars();
            return true;
        }

        if (key == Key.Tab)
        {
            MoveCell(1);
            return true;
        }

        if (key == Key.Tab.WithShift)
        {
            MoveCell(-1);
            return true;
        }

        if (HandleReplaceKey(key) || HandleEditKey(key) || HandleRowKey(key) || HandleColumnKey(key) || HandleSearchKey(key) || HandleCopyKey(key) || HandleGoToKey(key))
        {
            RefreshBars();
            return true;
        }

        if (_grid.HandleKey(key))
        {
            RefreshBars();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>
    /// Moves the cursor to the next (or previous) cell in reading order: across the columns, then to the first column of the next row. At the
    /// first or last cell nothing moves.
    /// </summary>
    /// <param name="step">1 for the next cell, -1 for the previous one.</param>
    private void MoveCell(int step)
    {
        GridLayout layout = _model.Layout;
        if (layout.RowCount == 0)
        {
            return;
        }

        GridPosition position = _model.Position;
        long columns = layout.ColumnCount;
        long index = position.Row * columns + position.Column + step;
        if (index < 0 || index >= layout.RowCount * columns)
        {
            return;
        }

        position.Row = (int)(index / columns);
        position.Column = (int)(index % columns);
        _model.Selection.ClearOtherArea(position.Column, layout.AreaBoundary);
        position.ClearRange();
        _grid.Redraw();
        RefreshBars();
    }

    /// <summary>
    /// Refreshes the title's file name and position, and the message line's status: the cursor cell's column name and value.
    /// </summary>
    private void RefreshBars()
    {
        _model.RememberColumn();
        _titleBar.SetTitle(FileName + (_readOnly ? ReadOnlyMark : string.Empty) + (_document.IsDirty ? " *" : string.Empty) + ClickableGlyph, string.Empty);
        if (Host is null)
        {
            _titleBar.SetPosition(PositionText());
        }
        else
        {
            // Hosted, the title bar is hidden: the read-only mark and the position are the message line's right part.
            _message.SetPosition((_readOnly ? ReadOnlyMark.Trim() + "  " : string.Empty) + PositionText());
        }

        _message.SetStatus(RecalculationStatus() ?? FormulaEditorStatus() ?? CursorText());
        _hints.Show(_search.IsOpen ? CsveditHints.Searching : CsveditHints.Grid, CsveditHints.Right);
    }

    /// <summary>
    /// The title's position: the row and the column of the cursor, with the row count and the column count, and <c>… reading</c> while the
    /// index scan has not read the whole file. Numbers have thousands separators.
    /// </summary>
    internal string PositionText()
    {
        GridLayout layout = _model.Layout;
        long row = layout.RowCount == 0 ? 0 : _model.Position.Row + 1L;
        string reading = _document.Index.Complete ? string.Empty : Reading;
        return FormattableString.Invariant($"row {row:N0} / {layout.RowCount:N0}{reading}  col {_model.Position.Column + 1:N0} / {_model.Map.Count:N0}");
    }

    /// <summary>The message line's status: the cursor cell's column name and its value as one line, or empty when the grid has no row.</summary>
    private string CursorText()
    {
        GridLayout layout = _model.Layout;
        int column = Math.Clamp(_model.Position.Column, 0, layout.ColumnCount - 1);
        if (_model.Map[column].IsFormula)
        {
            return FormulaCursorText(Math.Max(0, _model.Position.Row), column);
        }

        if (layout.RowCount == 0)
        {
            return string.Empty;
        }

        int row = Math.Clamp(_model.Position.Row, 0, layout.RowCount - 1);
        return $"{layout.Data.Header(column)}: {layout.Data.CellText(row, column)}{CellNotes(row, column)}";
    }

    /// <summary>
    /// Pastes text that the terminal delivers as a bracketed paste, at the cursor, as Ctrl+V does (see <see cref="PasteText"/>). While the inline
    /// field is open the field takes the paste itself.
    /// </summary>
    /// <param name="text">The text pasted.</param>
    protected override bool OnPaste(string text)
    {
        if (_field is not null)
        {
            return false;
        }

        OnTerminalPaste(text);
        return true;
    }

    // A paste from the terminal, which the grid or the window takes while no field is open: pasted at the cursor, as Ctrl+V pastes.
    private void OnTerminalPaste(string text)
    {
        PasteText(text);
        RefreshBars();
    }

    private void ShowPalette() => CommandPalette.Show(Ui, CsveditHints.GridCommands(_document.Layout.SkipLines > 0, _model.Position.PinnedSeparatorX.HasValue));

    // Shift+F1 and a click on the file name: the file path menu under the name (see FilePathMenu). A chosen item is copied through OSC 52 and to the
    // application clipboard, and the message says so. A hosted window has no title bar: the workspace shows the menu, so the key is not handled here.
    private void ShowFilePath() =>
        FilePathMenu.Show(Ui, _titleBar.ClickableBounds, _opened.Path, sequence => WriteRaw(sequence), (text, error) => ShowMessage(text, error));

    /// <summary>
    /// Alt+L: the Layout dialog over the current layout (without a reason). OK with a different layout reopens the document with it in this
    /// window, with the cursor kept, and remembers the layout. Cancel, or the same layout, changes nothing.
    /// </summary>
    private void ChangeLayout()
    {
        CsvLayout current = _document.Layout;
        (char Delimiter, int SkipLines, bool HasHeader)? choice = LayoutDialog.Show(
            Ui,
            _opened.Path,
            current.Encoding,
            (current.Delimiter, current.SkipLines, current.HasHeader),
            reason: null);
        if (choice is not { } chosen
            || (chosen.Delimiter == current.Delimiter && chosen.SkipLines == current.SkipLines && chosen.HasHeader == current.HasHeader))
        {
            return;
        }

        CsvLayout layout;
        try
        {
            layout = LayoutBuilder.Build(_opened.Path, current, chosen.Delimiter, chosen.SkipLines, chosen.HasHeader);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        // With unsaved edits the reopen waits for the answer of the unsaved-changes question (the edits are tied to the records as they were split).
        Guard(() => Reopen(layout));
    }

    // Opens the document with another layout in place of the current one. The new document is opened first, so that a file that cannot be
    // opened keeps the current document. The cursor is kept, and the frozen columns (a pending one stays pending) and the layout are remembered.
    // Returns true when the document was replaced. A pending save or consolidation of the old document is dropped.
    private bool Reopen(CsvLayout layout, string? message = null)
    {
        if (Host is not null && SessionLossWarning is not null
            && Confirm.Choose(Ui, "Formula columns", "Formula columns are session-only. Reloading or changing the layout may affect them. Continue?", "Continue", "Cancel") != 0)
            return false;

        CsvDocument next;
        try
        {
            next = OpenDocument(layout, _document.Formulas);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowMessage(ex.Message, error: true);
            return false;
        }

        var cursor = _pendingCursor ?? (_model.Position.Row, _model.Map[_model.Position.Column]);
        int frozen = _pendingFrozen ?? _model.FrozenFileColumns;

        // An open field is over the document being replaced, so it is closed without a commit; a count of it is dropped, and so is a running search
        // (by its model's check).
        CloseField();
        CancelCount(message: false);
        DropPendingWork();
        bool copyWasWaiting = _formulaCopy is not null;
        DropFormulaCopy();
        _formulaEngine.Dispose();
        _document.Dispose();
        _document = next;
        _formulaEngine = CreateFormulaEngine(next);
        _lastFormulaState = FormulaEngineState.NoFormulas;
        _wasRecalculating = false;
        _model = new CsvGridModel(next, _formulaEngine, UpdateFormulaViewport);
        _grid.Show(_model);
        _pendingCursor = cursor;
        _pendingFrozen = frozen > 0 ? frozen : null;
        _savedFrozen = frozen;

        string? error = _layouts.Remember(_opened.Path, layout, frozen);
        DocumentChanged();
        if (error is not null)
        {
            ShowMessage(error, error: true);
        }
        else if (message is not null)
        {
            ShowMessage(message, error: false);
        }

        if (copyWasWaiting)
        {
            ShowMessage(CopyDataChanged, error: true);
        }

        return true;
    }

    /// <summary>
    /// Ctrl+O: the picker is shown, and a file chosen there replaces this window's document when the window stops. A quit in the picker quits
    /// the application.
    /// </summary>
    private void OpenPicker()
    {
        (PickOutcome outcome, OpenedCsv? file) = _pickFile();
        switch (outcome)
        {
            case PickOutcome.Chosen when file is not null:
                SwitchTo = file;
                Stop();
                break;
            case PickOutcome.Quit:
                Stop();
                break;
        }
    }

    // Opens the document of the file with a layout: an unsaved document while the file does not exist yet (a new file), else the file. The posts
    // of the document are applied only while it is the window's document, so the batches of a document that was reopened are dropped. The file
    // is checked for write access here, so that the read-only state follows every (re)open; it is not checked for a new file.
    private CsvDocument OpenDocument(CsvLayout layout, FormulaSet? initialFormulas = null, bool createNewOnly = false)
    {
        bool create = _isNew && (createNewOnly || !File.Exists(_opened.Path));
        bool readOnly = !create && !CanWrite(_opened.Path);
        CsvDocument? document = null;
        Action<Action> post = action => _invoke(() =>
        {
            if (_disposed || !ReferenceEquals(document, _document)) return;
            action();
            DocumentChanged();
        });
        document = create
            ? CsvDocument.CreateNew(_opened.Path, layout, post, _options)
            : CsvDocument.Open(_opened.Path, layout, post, _options, initialFormulas);
        _readOnly = readOnly;
        return document;
    }

    // Restores a pending cursor or frozen count once the rows or columns it refers to exist (or the scan has finished, which clamps it).
    private void ApplyPending()
    {
        bool complete = _document.Index.Complete;
        GridLayout layout = _model.Layout;

        if (_pendingCursor is { } cursor)
        {
            bool rowKnown = complete || layout.RowCount > cursor.Row;
            int viewColumn = _model.Map.ViewOf(cursor.Column);
            if (rowKnown && (complete || viewColumn >= 0))
            {
                _model.Position.Row = Math.Clamp(cursor.Row, 0, Math.Max(0, layout.RowCount - 1));
                _model.Position.Column = viewColumn >= 0 ? viewColumn : _model.Map.ViewOfFile(_model.Map.FileColumnCount - 1);
                _pendingCursor = null;
            }
        }

        if (_pendingFrozen is { } frozen && (complete || _model.Map.FileColumnCount >= frozen))
        {
            _model.FreezeFileColumns(frozen);
            _pendingFrozen = null;
        }
    }

    // Remembers the frozen count when it has changed. Nothing is remembered while a remembered count is still waiting for its columns.
    private void SaveFrozen()
    {
        if (_pendingFrozen is not null)
        {
            return;
        }

        int frozen = _model.FrozenFileColumns;
        if (frozen == _savedFrozen)
        {
            return;
        }

        _savedFrozen = frozen;
        if (_layouts.Remember(_opened.Path, _document.Layout, frozen) is { } error)
        {
            ShowMessage(error, error: true);
        }
    }

    private void Stop()
    {
        if (Host is { } host && Session is { } session) { host.Close(session); return; }
        Stopped = true;
        App?.RequestStop(this);
    }

    private void ClearMessage()
    {
        if (!_message.HasMessage)
        {
            return;
        }

        _cancelExpiry?.Invoke();
        _cancelExpiry = null;
        _message.ClearMessage();
    }

    private void ExpireMessage()
    {
        _cancelExpiry = null;
        _message.ClearMessage();
    }

    private Action ScheduleOnApp(TimeSpan delay, Action expire)
    {
        object? timer = App?.AddTimeout(delay, () =>
        {
            expire();
            return false;
        });
        return () =>
        {
            if (timer is not null)
            {
                App?.RemoveTimeout(timer);
            }
        };
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _disposed = true;
            CompleteSessionSave(false);
            FlushSessionSave();
            StopExternalTimer();
            _cancelExpiry?.Invoke();
            _cancelExpiry = null;
            CancelCount(message: false);
            CancelRunningReplace();
            CancelRunningColumns();
            DropFormulaCopy();
            _formulaEngine.Dispose();
            _document.Dispose();
        }

        base.Dispose(disposing);
    }
}
