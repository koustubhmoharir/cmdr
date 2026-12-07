using Csvedit.Core.Document;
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
/// by <see cref="DocumentChanged"/>, which refreshes the grid, the title and the message line. The document is closed with the window.
/// </para>
/// <para>
/// <b>Keys.</b> The grid takes the cursor keys, Home, End, Page Up and Page Down (see <see cref="DataGrid.HandleKey"/>); Tab and Shift+Tab move to
/// the next and the previous cell, wrapping to the next row. Alt+F freezes the columns through the cursor's column, Ctrl+Space selects the
/// cursor's column, Shift+F1 shows the file path, Ctrl+O shows the picker over the window (a file chosen there replaces it), Ctrl+F1 shows the
/// command palette, and Ctrl+Q quits.
/// </para>
/// <para>
/// <b>Messages.</b> A message stays for <see cref="MessageDuration"/> or until the next key, whichever is first. The delay runs through the scheduler,
/// so tests drive the expiry.
/// </para>
/// </remarks>
internal sealed class MainWindow : Window
{
    /// <summary>How long a message stays on the message line.</summary>
    internal static readonly TimeSpan MessageDuration = TimeSpan.FromSeconds(4);

    /// <summary>Shift+F1: the file path dialog.</summary>
    internal static readonly Key FilePathKey = Key.F1.WithShift;

    /// <summary>Alt+F: freezes the columns through the cursor's column, or unfreezes them.</summary>
    internal static readonly Key FreezeKey = Key.F.WithAlt;

    /// <summary>Ctrl+Space: selects the cursor's column, or clears its selection.</summary>
    internal static readonly Key SelectColumnKey = Key.Space.WithCtrl;

    /// <summary>The message of a layout that was guessed and is not accepted: the guess's reason follows it.</summary>
    internal const string LayoutGuessed = "Layout guessed: ";

    /// <summary>The message of a copy whose text is too large for the terminal's clipboard.</summary>
    internal const string TooLargeToCopy = "Too large to copy";

    /// <summary>The position's text while the index is still reading the file.</summary>
    internal const string Reading = "… reading";

    // The glyph after the file name that marks the name as clickable, as mdedit's title bar shows it.
    private const string ClickableGlyph = " ▾";

    private readonly Func<(PickOutcome Outcome, OpenedCsv? File)> _pickFile;
    private readonly Func<TimeSpan, Action, Action> _schedule;
    private readonly OpenedCsv _opened;
    private readonly CsvDocument _document;
    private readonly CsvGridModel _model;
    private readonly TitleBar _titleBar;
    private readonly DataGrid _grid;
    private readonly MessageLine _message;
    private readonly HintsLine _hints;
    private Action? _cancelExpiry;
    private Exception? _failureShown;
    private bool _disposed;

    /// <summary>
    /// Creates the window over a file, with the cursor on the first cell, and opens its document. The index scan starts in the background.
    /// </summary>
    /// <param name="file">The file to show, with its guessed layout. A layout that is not accepted is shown with its reason on the message line.</param>
    /// <param name="pickFile">Shows the picker for Ctrl+O, and reports what it did.</param>
    /// <param name="invoke">
    /// Runs an action on the UI thread: the application's <c>Invoke</c>. Tests pass a queue that they drain, so the scan's batches are applied
    /// deterministically.
    /// </param>
    /// <param name="schedule">
    /// Runs an action once after a delay on the UI thread, and returns a function that cancels it. Null uses the application's timers. Tests
    /// pass a fake.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The file has no layout: it was not read as CSV.</exception>
    /// <exception cref="IOException">The document's file cannot be opened.</exception>
    public MainWindow(
        OpenedCsv file,
        Func<(PickOutcome Outcome, OpenedCsv? File)> pickFile,
        Action<Action> invoke,
        Func<TimeSpan, Action, Action>? schedule = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(pickFile);
        ArgumentNullException.ThrowIfNull(invoke);

        _opened = file;
        _pickFile = pickFile;
        _schedule = schedule ?? ScheduleOnApp;
        CsvLayout layout = file.Guess.Layout ?? throw new ArgumentException("The file has no layout: it was not read as CSV.", nameof(file));
        _document = CsvDocument.Open(file.Path, layout, action => invoke(() =>
        {
            action();
            DocumentChanged();
        }));
        _model = new CsvGridModel(_document);

        // No border: the title bar, the grid, the message line and the hints fill the window.
        BorderStyle = LineStyle.None;
        _titleBar = new TitleBar { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _titleBar.FileNameClicked += (_, _) => ShowFilePath();
        _grid = new DataGrid { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(2) };
        _grid.Show(_model);
        _grid.Clicked += RefreshBars;
        _message = new MessageLine { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        Add(_titleBar, _grid, _message, _hints);
        WriteRaw = sequence => App?.Driver?.WriteRaw(sequence);

        if (file.Guess.Reason is { } reason)
        {
            ShowMessage(LayoutGuessed + reason, error: false);
        }

        _hints.Show(CsveditHints.Grid, CsveditHints.Right);
        RefreshBars();
    }

    /// <summary>The document shown, for the tests.</summary>
    internal CsvDocument Document => _document;

    /// <summary>The grid's model: the layout, the cursor and the column selection, for the tests.</summary>
    internal CsvGridModel Model => _model;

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
    /// document (see <see cref="CsvGridModel.Refresh"/>), and the title, the message line and the failure of the scan are updated. Ignored once
    /// the window is disposed.
    /// </summary>
    internal void DocumentChanged()
    {
        if (_disposed)
        {
            return;
        }

        _model.Refresh();
        _grid.Redraw();
        if (_document.Failure is { } failure && !ReferenceEquals(failure, _failureShown))
        {
            _failureShown = failure;
            ShowMessage(failure.Message, error: true);
        }

        RefreshBars();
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
    /// The window's keys that the grid does not take: Ctrl+Q quits, Ctrl+O opens the picker, Ctrl+F1 the palette, Shift+F1 the file path, Tab and
    /// Shift+Tab move between cells, Alt+F freezes and Ctrl+Space selects the cursor's column. Any key clears a message first.
    /// </summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        ClearMessage();

        if (key == Key.Q.WithCtrl)
        {
            Stop();
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowPalette();
            return true;
        }

        if (key == FilePathKey)
        {
            ShowFilePath();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            OpenPicker();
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
        _grid.Redraw();
        RefreshBars();
    }

    /// <summary>
    /// Refreshes the title's file name and position, and the message line's status: the cursor cell's column name and value.
    /// </summary>
    private void RefreshBars()
    {
        _titleBar.SetTitle(FileName + ClickableGlyph, string.Empty);
        _titleBar.SetPosition(PositionText());
        _message.SetStatus(CursorText());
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
        return FormattableString.Invariant($"row {row:N0} / {layout.RowCount:N0}{reading}  col {_model.Position.Column + 1:N0} / {layout.ColumnCount:N0}");
    }

    /// <summary>The message line's status: the cursor cell's column name and its value as one line, or empty when the grid has no row.</summary>
    private string CursorText()
    {
        GridLayout layout = _model.Layout;
        if (layout.RowCount == 0)
        {
            return string.Empty;
        }

        int row = Math.Clamp(_model.Position.Row, 0, layout.RowCount - 1);
        int column = Math.Clamp(_model.Position.Column, 0, layout.ColumnCount - 1);
        return $"{layout.Data.Header(column)}: {layout.Data.CellText(row, column)}";
    }

    private void ShowPalette() => CommandPalette.Show(Ui, CsveditHints.GridCommands());

    // Shift+F1: the file path dialog. Enter copies the chosen path through OSC 52 and to the application clipboard, and says so.
    private void ShowFilePath()
    {
        string? text = FilePathDialog.Ask(Ui, FilePaths.Describe(_opened.Path, Environment.CurrentDirectory, RepoRoot.HasGitEntry));
        if (text is null)
        {
            return;
        }

        if (!Osc52.Fits(text))
        {
            ShowMessage(TooLargeToCopy, error: true);
            return;
        }

        WriteRaw(Osc52.Build(text));
        App?.Clipboard?.TrySetClipboardData(text);
        ShowMessage($"Copied {text}", error: false);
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

    private void Stop()
    {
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
            _cancelExpiry?.Invoke();
            _cancelExpiry = null;
            _document.Dispose();
        }

        base.Dispose(disposing);
    }
}
