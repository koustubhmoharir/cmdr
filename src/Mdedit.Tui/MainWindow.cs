using System.Collections.Immutable;
using Mdedit.Core.Editing;
using Mdedit.Core.Render;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Editor.Document;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Point = System.Drawing.Point;

namespace Mdedit.Tui;

/// <summary>
/// The borderless main window: the title bar on the first row (the file name on the left, the position on the right), the document, the
/// message line (the heading path, or a message in its place), and the key hints on the last row. The document area holds the rendered
/// view, or the source editor in edit mode; both show the one source buffer.
/// </summary>
/// <remarks>
/// <para>
/// <b>Quit and switch.</b> Ctrl+Q stops the window, and Ctrl+O shows the picker over the document; a file chosen there replaces the
/// document when the window stops (see <see cref="SwitchTo"/>). Both ask about unsaved changes first (see <b>Saving</b>). Esc is swallowed in
/// view mode: the window has nothing to go back to here (see <b>Links</b> for Alt+Left).
/// </para>
/// <para>
/// <b>Links.</b> In view mode Tab and Shift+Tab move between links, Ctrl+Enter and a Ctrl+click follow one, and Alt+Left and Alt+Right go back and
/// forward through the files that followed links left. A file link stops the window with <see cref="SwitchTo"/> set, as Ctrl+O does; the host shows
/// the file in a new window (see <c>MainWindow.Navigation.cs</c>).
/// </para>
/// <para>
/// <b>Modes.</b> The window opens in view mode, or in read mode when the run's <see cref="DisplayOptions.ReadMode"/> is set (see <b>Read mode</b>), or
/// in edit mode when the host starts it in the source editor (<c>-s</c>). A new file (one that does not exist yet) opens in edit mode, and a large file
/// (over <see cref="LargeFileBytes"/> on disk) in edit mode with <see cref="LargeFileOpened"/>. Ctrl+E switches between the modes, and Esc goes from edit mode to view mode. The view is
/// rendered from the buffer when the buffer's version moved since its last render (see <see cref="RenderBuffer"/>). Ctrl+Z and Ctrl+Y undo
/// and redo the buffer in view mode; in edit mode the editor's own keys do it.
/// </para>
/// <para>
/// <b>Read mode.</b> Ctrl+R shows the view read-only: it is view mode with <see cref="_reading"/> set, and edit mode never is. From edit mode it
/// goes through view mode, so the caret and the selection carry over. Every key and paste that would change the text is refused with
/// <see cref="ReadOnlyMessage"/> (see <see cref="RefuseReadOnly"/>), while copy, search, folding, links, the outline and the other commands work.
/// The keys of <see cref="ReadKeys"/> (h, j, k, l and H, J, K, L, w, b and W, B, Ctrl+J, Ctrl+K, Space, g, G, /, n, N, :, c, C, z, 0 to 6, o,
/// Enter, Ctrl+H or Backspace, Ctrl+L, <, > and e) run the
/// commands they stand for, as their modifier keys do; e leaves read mode for view mode (see <see cref="ShowEditableView"/>). A plain click on a
/// link follows it, as a Ctrl+click does in view mode. Ctrl+E goes to edit mode from read mode. The window opens in read mode when the run's
/// <see cref="DisplayOptions.ReadMode"/> is set and it would open in view mode; the user's switches between the modes write the choice back, and a
/// new or large file opening in edit mode does not.
/// </para>
/// <para>
/// <b>Line numbers.</b> Both modes show the source line numbers at the left of the document: the view has a gutter
/// (<see cref="LineNumberGutter"/>), and the editor its own line-number gutter (<see cref="SourceEditor.ShowLineNumbers"/>). Alt+L shows or
/// hides them in either mode, and the choice is kept for the run in the <see cref="DisplayOptions"/> the host gives every window.
/// </para>
/// <para>
/// <b>Go to line.</b> Ctrl+G asks for a line number in both modes (see <c>MainWindow.GoToLine.cs</c>) and goes to that line's start.
/// </para>
/// <para>
/// <b>Messages.</b> A message stays for <see cref="MessageDuration"/> or until the next key, whichever is first. The delay runs through
/// the scheduler, so tests drive the expiry.
/// </para>
/// <para>
/// <b>Saving.</b> Ctrl+S in either mode writes the buffer's text to the file (see <see cref="DocumentController.SaveFlow"/>). A file that
/// changed on disk asks Overwrite, Reload or Cancel first. Quitting and Ctrl+O ask Save, Discard or Cancel when the document is dirty, and a
/// failed save keeps the window open. A new file is dirty until its first save, and its first successful save calls the first-save action.
/// </para>
/// <para>
/// <b>External changes.</b> A timer checks the file once a second while the window runs (see <see cref="CheckExternalChange"/>). The check waits
/// while a dialog, the context menu, the picker or a save or close flow is up, and is then done as soon as they close. A deleted file that the
/// user closes stops the window with <see cref="ReturnToPicker"/> set.
/// </para>
/// </remarks>
internal sealed partial class MainWindow : Window, ISearchHost
{
    /// <summary>How long a message stays on the message line when no key clears it.</summary>
    internal static readonly TimeSpan MessageDuration = TimeSpan.FromSeconds(4);

    /// <summary>The separator between the headings of the heading path.</summary>
    internal const string PathSeparator = " › ";

    /// <summary>The message after the plain text of a selection or block was copied.</summary>
    internal const string CopiedText = "Copied text";

    /// <summary>The message after the Markdown of a selection or block was copied.</summary>
    internal const string CopiedMarkdown = "Copied Markdown";

    /// <summary>The message of a copy whose text is over <see cref="Osc52.MaxBytes"/>, which is not copied.</summary>
    internal const string TooLargeToCopy = "Too large to copy";

    /// <summary>Shift+F1, in both modes: shows the file path menu for the file (see <see cref="ShowFilePath"/>).</summary>
    internal static readonly Key FilePathKey = Key.F1.WithShift;

    /// <summary>The size, in bytes on disk, above which a file opens in edit mode, and a view render asks first.</summary>
    internal const long LargeFileBytes = 2 * 1024 * 1024;

    /// <summary>The message after a large file opened in edit mode.</summary>
    internal const string LargeFileOpened = "Large file: opened as text";

    /// <summary>How often the window checks its file for a change on disk while it runs (see <see cref="CheckExternalChange"/>).</summary>
    internal static readonly TimeSpan ExternalCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>The message after a save.</summary>
    internal const string Saved = "Saved";

    /// <summary>The message after the text was replaced by the file's text, by a reload from a save or from a change on disk.</summary>
    internal const string Reloaded = "Reloaded";

    /// <summary>The message after the user kept the text over a changed file: the next save overwrites the file.</summary>
    internal const string KeptMine = "Kept your changes; Ctrl+S overwrites the file";

    /// <summary>The message after the user kept the text over a deleted file: the next save creates the file.</summary>
    internal const string KeptDeleted = "The file was deleted on disk";

    /// <summary>
    /// How long the editor's foldings wait after a change that may affect them: one update runs for a batch of changes (see
    /// <see cref="ScheduleFoldUpdate"/>).
    /// </summary>
    internal static readonly TimeSpan FoldUpdateDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>The message after a file changed on disk was reloaded, when there was undo history to go back to.</summary>
    internal const string ReloadedFromDisk = "Reloaded: the file changed on disk";

    /// <summary>
    /// The key that shows or hides the source line numbers, in both modes (see <see cref="DisplayOptions.LineNumbers"/>). Terminal.Gui.Editor
    /// does not bind it, so the window takes it after the editor declines it.
    /// </summary>
    internal static readonly Key LineNumbersKey = Key.L.WithAlt;

    /// <summary>The key that switches between view mode and edit mode.</summary>
    internal static readonly Key ModeKey = Key.E.WithCtrl;

    /// <summary>The key that shows the view read-only (read mode), from view mode or edit mode. It does nothing in read mode.</summary>
    internal static readonly Key ReadKey = Key.R.WithCtrl;

    /// <summary>The message of an edit refused in read mode: the text does not change.</summary>
    internal const string ReadOnlyMessage = "Read-only: e to edit";

    // The title of the question that a large file's view render asks first.
    private const string LargeFileTitle = "Large file";

    private readonly Func<(PickOutcome Outcome, OpenedFile? File)> _pickFile;
    private readonly Func<TimeSpan, Action, Action> _schedule;
    private readonly OpenedFile _opened;
    private readonly DocumentController _controller;
    private readonly Action? _onFirstSave;
    private readonly long _largeFileBytes;
    private readonly TitleBar _titleBar;
    private readonly DisplayOptions _display;
    private readonly View _content;
    private readonly LineNumberGutter _gutter;
    private readonly RenderedView _view;
    private readonly SourceEditor _editor;
    private readonly MessageLine _message;
    private readonly HintsLine _hints;
    private readonly EditorFolds _folds;
    private readonly DocumentSearch _search;
    private ImmutableArray<OutlineEntry> _outline;
    private Action? _cancelExpiry;

    // The timer of the folds' update that is pending, or null (see ScheduleFoldUpdate).
    private object? _foldTimer;

    // The timer that calls CheckExternalChange. It runs from the window's start to its stop.
    private object? _externalTimer;

    // True in edit mode, when the editor is shown instead of the view.
    private bool _editing;

    // True in read mode: the view is shown, and the keys and pastes that would change the text are refused. Never set in edit mode.
    private bool _reading;

    // The buffer's version that the view was rendered from, or -1 before the first render of a large file.
    private int _renderedVersion;

    // True while the document is dirty (see DocumentController.IsDirty), kept up to date by RefreshDirty.
    private bool _dirty;

    // True while a save or close flow runs (see InFlow). The external check waits for it.
    private bool _flowing;
    private IEditorHost? _host;
    private bool _active;
    internal event Action? SessionChanged;
    internal long Revision { get; private set; }
    internal bool Dirty => _dirty;

    /// <summary>
    /// Creates the window over a file, with the view at the document's start.
    /// </summary>
    /// <param name="file">The file to show.</param>
    /// <param name="pickFile">Shows the picker for Ctrl+O, and reports what it did.</param>
    /// <param name="schedule">
    /// Runs an action once after a delay on the UI thread, and returns a function that cancels it. Null uses the application's timers.
    /// Tests pass a fake, so that a message's expiry is driven without waiting.
    /// </param>
    /// <param name="largeFileBytes">
    /// The size above which the file opens in edit mode. Tests lower it; the application uses <see cref="LargeFileBytes"/>.
    /// </param>
    /// <param name="onFirstSave">
    /// Runs after the first successful save of a new file, when the host records the file in the recent list. Null for none.
    /// </param>
    /// <param name="loadFile">
    /// Loads a file that a followed link or a Back names, as the picker does: the file, or the message why it does not load. Null uses
    /// <see cref="MdeditHost.TryLoad"/>.
    /// </param>
    /// <param name="back">The back stack shared with the host for the run of documents. Null gives the window a stack of its own.</param>
    /// <param name="fragment">The fragment of the link that opened the window: the window starts at that heading. Null for none.</param>
    /// <param name="restore">The place a Back returned to: the window starts with its caret and top line. Null for none.</param>
    /// <param name="display">
    /// The display choices of the run (see <see cref="DisplayOptions"/>), shared with the other windows of the run. Null gives the window
    /// choices of its own, with the line numbers on.
    /// </param>
    /// <param name="startInSource">
    /// Opens the window in edit mode even where it would open in read mode (the <c>-s</c> flag). The run's <see cref="DisplayOptions.ReadMode"/>
    /// is not changed, so only the first window of a run is given it. False for none.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public MainWindow(
        OpenedFile file,
        Func<(PickOutcome Outcome, OpenedFile? File)> pickFile,
        Func<TimeSpan, Action, Action>? schedule = null,
        long largeFileBytes = LargeFileBytes,
        Action? onFirstSave = null,
        Func<string, (OpenedFile? Value, string? Error)>? loadFile = null,
        BackStack? back = null,
        string? fragment = null,
        BackEntry? restore = null,
        DisplayOptions? display = null,
        bool startInSource = false)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(pickFile);

        _opened = file;
        _controller = new DocumentController(file.File);
        _onFirstSave = onFirstSave;
        _pickFile = pickFile;
        _schedule = schedule ?? ScheduleOnApp;
        _largeFileBytes = largeFileBytes;
        _loadFile = loadFile ?? MdeditHost.TryLoad;
        _back = back ?? new BackStack();
        _display = display ?? new DisplayOptions();

        // No border: the title bar, the document area, the message line and the hints fill the window.
        BorderStyle = LineStyle.None;

        // The buffer holds the text from the start. A large file's view is rendered only when the view is first shown.
        _editor = new SourceEditor { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false, LineBreak = file.File.Text.Newline };
        _editor.Text = file.File.Text.Text;
        _editor.Buffer.UndoStack.ClearAll();
        bool large = IsLarge;

        RenderDocument document = large ? RenderDocument.Parse(string.Empty) : RenderDocument.Parse(file.File.Text.Text, TextMateColorizer.Shared);
        _outline = Outline.Of(document);
        // The line-number gutter is at the left of the view, and the view starts after it (zero columns while the gutter is hidden).
        _gutter = new LineNumberGutter(SourceLineOfRow) { X = 0, Y = 0, Height = Dim.Fill() };
        _view = new RenderedView(document, new AnchorOffsetTracker(_editor.Buffer)) { X = Pos.Right(_gutter), Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        // The document area is the rows between the title bar and the search bar (or the message line), and has no border. It can hold the
        // focus, as the frame did: a view cannot be focused while its parent cannot, and the view and the editor are focused through it.
        // It is a tab group, so Tab moves within the view or the editor and does not stop on the area itself.
        _content = new View { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(2), CanFocus = true, TabStop = TabBehavior.TabGroup };
        _content.Add(_gutter, _view, _editor);
        _titleBar = new TitleBar { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _titleBar.FileNameClicked += (_, _) => ShowFilePath();

        _message = new MessageLine { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _folds = new EditorFolds(_editor, _view);
        _folds.UpdateRequested += ScheduleFoldUpdate;
        _search = new DocumentSearch(this, new ModeSearchTarget(_view, _editor, _folds, () => _editing));

        // The search bar sits above the message line. It is shown with the document area one row shorter (see ShowSearchBar).
        _search.Bar.X = 0;
        _search.Bar.Y = Pos.AnchorEnd(3);
        _search.Bar.Width = Dim.Fill();
        _search.Bar.Height = 1;
        _search.Bar.Visible = false;
        Add(_titleBar, _content, _search.Bar, _message, _hints);
        WriteRaw = sequence => App?.Driver?.WriteRaw(sequence);

        // The editor's copies and cuts go to the terminal too (OSC 52), through the window's WriteRaw, so that a test that replaces it sees them.
        _editor.WriteRaw = sequence => WriteRaw(sequence);
        _editor.CopyTooLarge += () => ShowMessage(TooLargeToCopy, error: true);

        _view.PositionChanged += ShowStatus;
        _view.PositionChanged += _gutter.Refresh;
        _view.RowsChanged += _gutter.Refresh;
        _view.KeyPressed += ClearMessage;
        _view.CommandPressed += EndRun;
        _view.ContextMenuRequested += ShowContextMenu;
        _view.PasteRequested += PasteInView;
        _view.LinkActivated += FollowLink;
        _view.LinkClicked += FollowClickedLink;
        _editor.BufferChanged += OnBufferChanged;
        _editor.CaretChanged += (_, _) =>
        {
            if (_editing)
            {
                ShowStatus();
            }
        };
        _editor.KeyPressed += ClearMessage;

        // A new file (one that does not exist yet) opens in edit mode, as does a large file, which says so, and the first window of a -s run.
        bool editing = large || !file.File.Exists || startInSource;
        _renderedVersion = large ? -1 : _editor.Version;
        if (editing)
        {
            _editing = true;
            _view.Visible = false;
            _editor.Visible = true;
            _editor.SetFocus();
            EnterEditFolds();
            if (large)
            {
                ShowMessage(LargeFileOpened, error: false);
            }
        }
        else
        {
            // The run's read mode applies only where the window would open in view mode.
            _reading = _display.ReadMode;
            _view.SetFocus();
        }

        ApplyLineNumbers();
        ApplyStart(restore, fragment, file.File.Text.Text.Length);
        bool previous = _dirty;
        _dirty = _controller.IsDirty(_editor.Buffer.Text);
        UpdateTitle();
        if (previous != _dirty) SessionChanged?.Invoke();
        ShowHints();
        ShowStatus();
    }

    /// <summary>The rendered view, for the tests.</summary>
    internal RenderedView View => _view;

    /// <summary>The source editor of edit mode, for the tests.</summary>
    internal SourceEditor Editor => _editor;

    /// <summary>Whether the window is in edit mode (the editor is shown), for the tests.</summary>
    internal bool InEditMode => _editing;

    /// <summary>Whether the window is in read mode (the view is shown read-only), for the tests.</summary>
    internal bool InReadMode => _reading;

    /// <summary>Whether the file is larger than the size that opens in edit mode.</summary>
    private bool IsLarge => _opened.File.Bytes.Length > _largeFileBytes;

    /// <summary>The message line, for the tests.</summary>
    internal MessageLine Message => _message;

    /// <summary>The search of the window, in both modes, for the tests.</summary>
    internal DocumentSearch Search => _search;

    /// <summary>
    /// Writes a raw control sequence to the terminal: the OSC 52 of a copy. The application's driver by default; a test replaces it to
    /// read what would be written.
    /// </summary>
    internal Action<string> WriteRaw { get; set; }

    /// <summary>The key hints, for the tests.</summary>
    internal HintsLine Hints => _hints;

    /// <summary>The file chosen with Ctrl+O before the window stopped, or null. The host opens it next.</summary>
    public OpenedFile? SwitchTo { get; private set; }

    /// <summary>True once the window has stopped because of a quit or a switch.</summary>
    internal bool Stopped { get; private set; }

    /// <summary>
    /// True when the window stopped because the file it showed was deleted and the user closed it: the host then shows the recent-files
    /// picker, as at startup, instead of a document.
    /// </summary>
    internal bool ReturnToPicker { get; private set; }

    /// <summary>The name of the file, as the title bar shows it.</summary>
    private string FileName => Path.GetFileName(_opened.Path);

    /// <summary>The application, for the questions of edit mode. Only used while the window runs.</summary>
    private IApplication Ui => App ?? throw new InvalidOperationException("The window is not running in an application.");

    /// <summary>
    /// The window's keys that the view and the editor do not take. Ctrl+Q quits, Ctrl+O opens the picker and Ctrl+E switches the mode, in
    /// both modes, Alt+O opens the outline (see <see cref="HandleOutlineKey"/>), Ctrl+G goes to a line (see <see cref="HandleGoToLineKey"/>), and
    /// Alt+L shows or hides the line numbers (see <see cref="ToggleLineNumbers"/>), and Shift+F1 shows the file's path (see <see cref="ShowFilePath"/>).
    /// In edit mode Esc closes an open search or else
    /// returns to view mode, and Ctrl+F, F3 and Shift+F3 search (see <see cref="HandleEditKey"/>). In view mode typed characters, Backspace and
    /// Delete, and Enter, edit the text (see <c>MainWindow.ViewEditing.cs</c>), Ctrl+V and Ctrl+X paste and cut (see <c>MainWindow.ViewPaste.cs</c>),
    /// Esc is swallowed (or closes an open search), Ctrl+Z and Ctrl+Y undo and redo, and the view's search and copy keys apply. Ctrl+R shows read
    /// mode from view or edit mode; in read mode those editing keys are refused with <see cref="ReadOnlyMessage"/> and nothing else changes.
    /// </summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Q.WithCtrl)
        {
            Quit();
            return true;
        }

        if (_cellField is not null)
        {
            // The inline field has the keys that it does not take (see HandleTableKey): none of the window's other keys run under it.
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            // Ctrl+F1 in both modes: the view and the editor do not take it, so it reaches here (see MainWindow.Palette.cs).
            ShowPalette();
            return true;
        }

        if (key == FilePathKey && _host is null)
        {
            // Shift+F1 in both modes. The editor does not bind it, so it reaches here in edit mode too. Hosted, it is left to the workspace.
            ShowFilePath();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            OpenPicker();
            return true;
        }

        if (key == ModeKey)
        {
            ToggleMode();
            return true;
        }

        if (key == ReadKey)
        {
            ShowRead();
            return true;
        }

        if (key == Key.S.WithCtrl)
        {
            Save();
            return true;
        }

        if (HandleOutlineKey(key))
        {
            return true;
        }

        if (HandleGoToLineKey(key))
        {
            return true;
        }

        if (key == LineNumbersKey)
        {
            ToggleLineNumbers();
            return true;
        }

        if (_editing)
        {
            return HandleEditKey(key) || base.OnKeyDown(key);
        }

        // The read mode's bare keys run the commands they stand for, before the typed characters are refused (see MainWindow.ReadMode.cs).
        if (_reading && HandleReadKey(key))
        {
            return true;
        }

        // Refused before anything else runs, so that Ctrl+X does not copy the selection it then refuses to cut.
        if (_reading && IsTextChangingKey(key))
        {
            RefuseReadOnly();
            return true;
        }

        // Ctrl+Z drops a pending insertion before it undoes anything; any other command ends the typing run (see ViewEditing).
        if (ReleaseTypingFor(key))
        {
            return true;
        }

        if (HandleClipboardKey(key))
        {
            return true;
        }

        // The table keys come before the links, so that Alt+Left moves the column in a table.
        if (HandleTableKey(key))
        {
            return true;
        }

        if (HandleViewEditKey(key))
        {
            return true;
        }

        if (HandleLinkKey(key))
        {
            return true;
        }

        if (key == Key.Esc)
        {
            // Esc closes an open search (its bar is not focused here, or Esc would have been taken by it). Otherwise it is swallowed.
            _search.Close();
            return true;
        }

        if (key == Key.Z.WithCtrl || key == Key.Y.WithCtrl)
        {
            UndoView(redo: key == Key.Y.WithCtrl);
            return true;
        }

        if (HandleSearchKey(key))
        {
            return true;
        }

        if (key == Key.F10.WithShift)
        {
            ShowContextMenu(_view.CursorScreenPosition);
            return true;
        }

        return base.OnKeyDown(key);
    }

    // ----- Modes -----

    /// <summary>
    /// The keys of edit mode that the editor does not take. Esc closes an open search, and otherwise returns to view mode. Ctrl+F opens the
    /// search with the focus in its field; F3 and Shift+F3 go to the next and previous match; Alt+0 toggles all the folds (see
    /// <see cref="EditorFolds.ToggleAll"/>). <c>/</c>, <c>n</c> and <c>N</c> are text here.
    /// </summary>
    private bool HandleEditKey(Key key)
    {
        if (key == Key.Esc)
        {
            if (_search.IsOpen)
            {
                _search.Close();
            }
            else
            {
                ShowView();
            }

            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            _search.Open(focusBar: true);
            return true;
        }

        if (key == Key.F3 || key == Key.F3.WithShift)
        {
            _search.Find(next: key == Key.F3);
            return true;
        }

        if (key == RenderedView.ToggleAllFoldsKey)
        {
            _folds.ToggleAll();
            return true;
        }

        return false;
    }

    /// <summary>Ctrl+E: edit mode from view mode, and view mode from edit mode.</summary>
    private void ToggleMode()
    {
        if (_editing)
        {
            ShowView();
        }
        else
        {
            ShowEdit();
        }
    }

    /// <summary>
    /// Shows the editor, with its caret and selection where the view's are: the caret at the view's cursor offset, and the selection (if any)
    /// from the view's selection anchor to the cursor.
    /// </summary>
    private void ShowEdit()
    {
        if (_editing)
        {
            return;
        }

        if (_renderedVersion != _editor.Version)
        {
            RenderBuffer();
        }

        int offset = _view.CursorOffset;
        int? anchor = _view.SelectionAnchor;
        _search.Close();
        EndRun();
        _view.SetPending(null);
        _editing = true;
        _reading = false;
        _display.ReadMode = false;
        _view.Visible = false;
        _editor.Visible = true;
        _editor.SetFocus();
        EnterEditFolds();
        _editor.PlaceCaret(offset, anchor);
        UpdateTitle();
        ShowHints();
        ShowStatus();
    }

    /// <summary>
    /// Ctrl+R: shows the view read-only, with the caret and the selection where they are. From edit mode the view is shown first (see
    /// <see cref="ShowView"/>), and read mode is not entered when that declines a large file's render. Does nothing in read mode.
    /// </summary>
    private void ShowRead()
    {
        if (_reading)
        {
            return;
        }

        if (_editing)
        {
            ShowView();
            if (_editing)
            {
                return;
            }
        }

        EndRun();
        _view.SetPending(null);
        SetReading(true);
    }

    /// <summary>
    /// Leaves read mode for view mode, where the text can be edited again: the view stays, with its caret, and the run's choice is cleared. Does
    /// nothing outside read mode.
    /// </summary>
    internal void ShowEditableView()
    {
        if (_reading)
        {
            SetReading(false);
        }
    }

    /// <summary>Sets read mode on or off, with the run's choice and the title, the hints and the status that follow it.</summary>
    private void SetReading(bool reading)
    {
        _reading = reading;
        _display.ReadMode = reading;
        UpdateTitle();
        ShowHints();
        ShowStatus();
    }

    /// <summary>
    /// Refuses an edit in read mode: the message is shown, the undo run ends, and the text does not change. Callers return at once, before they
    /// write anything.
    /// </summary>
    private void RefuseReadOnly()
    {
        EndRun();
        ShowMessage(ReadOnlyMessage, error: true);
    }

    /// <summary>
    /// The keys that change the text in view mode, which read mode refuses: a typed character, Enter, Backspace, Delete, Ctrl+V, Ctrl+X, Ctrl+Z
    /// and Ctrl+Y. F2 and the table keys are refused where they edit a table (see <c>MainWindow.Tables.cs</c>).
    /// </summary>
    private static bool IsTextChangingKey(Key key) =>
        RenderedView.IsEditKey(key) || key == Key.V.WithCtrl || key == Key.X.WithCtrl || key == Key.Z.WithCtrl || key == Key.Y.WithCtrl;

    /// <summary>
    /// Shows the view, rendered from the buffer when its text moved since the last render, with the cursor at the editor's caret and the
    /// selection carried over. The editor's folds are given to the view first, so the view shows the folds the editor has. A large file that
    /// needs a render asks first, and stays in edit mode when the answer is no. The view keeps the caret visible; it does not keep the
    /// caret's screen row, which the editor does not report.
    /// </summary>
    private void ShowView()
    {
        if (!_editing)
        {
            return;
        }

        bool rendering = _renderedVersion != _editor.Version;
        if (rendering && IsLarge && Confirm.Choose(Ui, LargeFileTitle, $"Render {_opened.File.Bytes.Length / (1024.0 * 1024.0):0.#} MB?", "Render", "Cancel") != 0)
        {
            return;
        }

        _search.Close();
        EndRun();
        _view.SetPending(null);
        int offset = _editor.CaretOffset;
        int? anchor = _editor.SelectionAnchor;
        CancelFoldTimer();
        _folds.Update();
        _folds.GiveViewState();
        if (rendering)
        {
            RenderBuffer();
        }
        else
        {
            _view.SetDocument(_view.Document);
        }

        _editing = false;
        _reading = false;
        _display.ReadMode = false;
        _editor.Visible = false;
        _view.Visible = true;
        _view.SetFocus();
        _view.PlaceCaret(offset, anchor);
        UpdateTitle();
        ShowHints();
        ShowStatus();
    }

    /// <summary>
    /// Renders the view from the buffer's text, and gives the view the new document (see <see cref="RenderedView.SetDocument"/>). The outline
    /// and the search follow the document.
    /// </summary>
    private void RenderBuffer()
    {
        RenderDocument document = RenderDocument.Parse(_editor.Buffer.Text, TextMateColorizer.Shared);
        _outline = Outline.Of(document);
        _view.SetDocument(document);
        _search.Refresh();
        _renderedVersion = _editor.Version;
    }

    /// <summary>
    /// Makes the editor's foldings those of the buffer's current text, with the view's folded units folded (see <see cref="EditorFolds"/>).
    /// Any update that was pending is done now, since the view's state is taken from the foldings' starts.
    /// </summary>
    private void EnterEditFolds()
    {
        CancelFoldTimer();
        _folds.Update();
        _folds.TakeViewState();
    }

    /// <summary>
    /// Asks for the folds' update after <see cref="FoldUpdateDelay"/>: the timer of a batch of changes is started by its first change, and later
    /// changes of the batch join it. Without a running application (the window's construction) the update runs now.
    /// </summary>
    private void ScheduleFoldUpdate()
    {
        if (_foldTimer is not null)
        {
            return;
        }

        if (App is null)
        {
            FlushFolds();
            return;
        }

        _foldTimer = App.AddTimeout(FoldUpdateDelay, () =>
        {
            _foldTimer = null;
            FlushFolds();
            return false;
        });
    }

    /// <summary>Updates the folds from the buffer, and in edit mode gives the view the result.</summary>
    private void FlushFolds()
    {
        _folds.Update();
        if (_editing)
        {
            _folds.GiveViewState();
        }
    }

    /// <summary>Stops the pending folds' update, if there is one, since the caller updates the folds itself.</summary>
    private void CancelFoldTimer()
    {
        if (_foldTimer is { } timer)
        {
            App?.RemoveTimeout(timer);
            _foldTimer = null;
        }
    }

    /// <summary>
    /// Undoes or redoes the buffer from view mode, and shows the result: the view is rendered again, and the cursor goes to the place of
    /// the change. Does nothing when there is nothing to undo or redo.
    /// </summary>
    /// <param name="redo">True to redo, false to undo.</param>
    private void UndoView(bool redo)
    {
        if (_editor.Undo(redo) is not { } caret)
        {
            return;
        }

        RenderBuffer();
        _view.PlaceCaret(caret, null);
        ShowStatus();
    }

    /// <summary>
    /// Called after each change of the buffer: the dirty state and the title follow the text, and in edit mode an open search searches again.
    /// </summary>
    private void OnBufferChanged()
    {
        Revision++;
        SessionChanged?.Invoke();
        RefreshDirty();
        if (_editing)
        {
            _search.Refresh();
        }

        // The line count on the title bar changes with the text, in both modes, and so do the digits of the line numbers.
        ApplyLineNumbers();
        ShowStatus();
    }

    /// <summary>Recomputes the dirty state from the buffer and the file, and updates the title.</summary>
    private void RefreshDirty()
    {
        bool previous = _dirty;
        _dirty = _controller.IsDirty(_editor.Buffer.Text);
        UpdateTitle();
        if (previous != _dirty) SessionChanged?.Invoke();
    }

    /// <summary>
    /// The title bar's title: the file name, <c> *</c> when the text differs from the file, and the down-arrow glyph <c> ▾</c> that marks the name
    /// as clickable (the clickable part, see <see cref="TitleBar.SetTitle"/>), then <c> [edit]</c> in edit mode, or <c> [view]</c> in read mode.
    /// </summary>
    private void UpdateTitle()
    {
        _titleBar.SetTitle(FileName + (_dirty ? " *" : string.Empty) + " ▾", _editing ? " [edit]" : _reading ? " [view]" : string.Empty);
        ShowPosition();
    }

    // The position as the title bar shows it, as set by ShowStatus (see SetPosition).
    private string _position = string.Empty;

    /// <summary>Sets the position: on the title bar, or on the message line when hosted (see <see cref="ShowPosition"/>).</summary>
    private void SetPosition(string position)
    {
        _position = position;
        ShowPosition();
    }

    /// <summary>
    /// Shows the position. Hosted, the title bar is hidden (the tab shows the name and the star), so the mode and the position are the right part of
    /// the message line: <c>[view]  Top  12 lines</c>. Otherwise the position is the title bar's, and the mode is part of its title.
    /// </summary>
    private void ShowPosition()
    {
        if (_host is null)
        {
            _titleBar.SetPosition(_position);
            return;
        }

        string mode = _editing ? "[edit]" : _reading ? "[view]" : string.Empty;
        _message.SetPosition(mode.Length == 0 ? _position : mode + PositionGap + _position);
    }

    /// <summary>The key hints of the current mode, with the palette's key and Quit at the right.</summary>
    private void ShowHints() => _hints.Show(_editing ? MdeditHints.Edit : _reading ? MdeditHints.Read : MdeditHints.View, MdeditHints.Right);

    // ----- Line numbers -----

    /// <summary>
    /// Alt+L: shows or hides the line numbers in both modes. The choice is the run's (see <see cref="DisplayOptions"/>), so the windows
    /// that follow show it too.
    /// </summary>
    private void ToggleLineNumbers()
    {
        _display.LineNumbers = !_display.LineNumbers;
        ApplyLineNumbers();
    }

    /// <summary>
    /// Applies the run's line-number choice: the editor's gutter, and the view's gutter with the width of the document's line count. The
    /// view is laid out again when the gutter's width changes, as it does through its position.
    /// </summary>
    private void ApplyLineNumbers()
    {
        _editor.ShowLineNumbers = _display.LineNumbers;
        if (_display.LineNumbers)
        {
            _gutter.Show(_editor.Buffer.LineCount);
        }
        else
        {
            _gutter.Hide();
        }
    }

    /// <summary>
    /// The 1-based source line of a view row, for the view's gutter: the line of the row's first mapped cell, or null for a row with no source
    /// text (see <see cref="RenderedView.SourceOffsetOfRow"/>). Negative rows are above the viewport.
    /// </summary>
    /// <param name="row">The row within the view.</param>
    private int? SourceLineOfRow(int row) =>
        _view.SourceOffsetOfRow(row) is { } offset ? _editor.Buffer.GetLocation(offset).Line : null;

    // ----- Search and copy -----

    /// <summary>
    /// The keys of the view's search and copy: Ctrl+F opens the bar, F3 goes to the next match and Shift+F3 to the previous one, Ctrl+C copies
    /// the selection (or the block under the cursor) as plain text, and Alt+C as Markdown. Returns false for a key they do not bind.
    /// </summary>
    private bool HandleSearchKey(Key key)
    {
        if (key == Key.C.WithCtrl)
        {
            CopyView(markdown: false);
        }
        else if (key == Key.C.WithAlt)
        {
            CopyView(markdown: true);
        }
        else if (key == Key.F.WithCtrl)
        {
            _search.Open(focusBar: true);
        }
        else if (key == Key.F3)
        {
            _search.Find(next: true);
        }
        else if (key == Key.F3.WithShift)
        {
            _search.Find(next: false);
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Writes the selection (or the block under the cursor) to the clipboard with OSC 52, as plain text or as Markdown, and to the application
    /// clipboard when there is one (so that Ctrl+V pastes it back in this session), and says what was copied. A copy with nothing in it does
    /// nothing; a text over <see cref="Osc52.MaxBytes"/> is not copied.
    /// </summary>
    /// <param name="markdown">True for the Markdown of the source, false for the plain rendered text.</param>
    internal void CopyView(bool markdown)
    {
        RenderDocument document = _view.Document;
        if (ViewCopy.RangeOf(document, _view.SelectionRange, _view.CursorOffset) is not { } range)
        {
            return;
        }

        string text = markdown
            ? TextExtraction.Markdown(document, range.Start, range.End)
            : TextExtraction.PlainText(document, range.Start, range.End);
        if (text.Length == 0)
        {
            return;
        }

        if (!Osc52.Fits(text))
        {
            ShowMessage(TooLargeToCopy, error: true);
            return;
        }

        WriteRaw(Osc52.Build(text));
        WriteApplicationClipboard(text);
        ShowMessage(markdown ? CopiedMarkdown : CopiedText, error: false);
    }

    /// <summary>
    /// Shift+F1 and a click on the clickable part of the title (the name, its mark and the glyph): the file path menu, under the name (see
    /// <see cref="FilePathMenu"/>). The item the user chooses is copied (OSC 52, and the application clipboard as <see cref="CopyView"/> does) and the
    /// message says what was copied. Esc copies nothing. A path over <see cref="Osc52.MaxBytes"/> is not copied. A hosted window has no title bar:
    /// the workspace shows the menu for Shift+F1 (see <see cref="IEditorHost"/>), so the key is not handled here.
    /// </summary>
    internal void ShowFilePath() =>
        FilePathMenu.Show(Ui, _titleBar.ClickableBounds, _opened.Path, sequence => WriteRaw(sequence), (text, error) => ShowMessage(text, error));

    /// <summary>
    /// Opens the context menu at a screen position, the mouse's for a right-click and the cursor's for the menu key. The entries are Copy
    /// text and Copy Markdown; Cut when there is a selection, and Paste when the application clipboard holds text; Fold or Unfold (labelled by
    /// the state of the unit at that position), Unfold all inside, and Fold section (the section around the caret) when they apply; and the
    /// table items (see <see cref="TableItems"/>) when the caret is in a table cell. Read mode has none of the editing entries (Cut, Paste and the
    /// table items). The menu is built for each opening, since its entries depend on the position.
    /// </summary>
    /// <param name="screen">The screen cell to open the menu beside.</param>
    private void ShowContextMenu(Point screen)
    {
        var items = new List<PaletteCommand>
        {
            new PaletteCommand("Copy text", () => CopyView(markdown: false)),
            new PaletteCommand("Copy Markdown", () => CopyView(markdown: true)),
        };
        // Read mode has no edits, so its menu has no Cut, Paste or table items (see MainWindow.Tables.cs), which are the edits of the menu.
        if (!_reading && _view.SelectionRange is not null)
        {
            items.Add(new PaletteCommand("Cut", () => CutSelection()));
        }

        if (!_reading && ClipboardHasText())
        {
            items.Add(new PaletteCommand("Paste", () => PasteFromClipboard()));
        }

        if (_view.FoldUnitAtScreen(screen) is { } unit)
        {
            string label = _view.IsFolded(unit) ? "Unfold" : "Fold";
            items.Add(new PaletteCommand(label, () => _view.ToggleFold(unit)));
            items.Add(new PaletteCommand("Unfold all inside", () => _view.UnfoldInside(unit)));
        }

        if (_view.SectionAroundCaret() is { } section)
        {
            items.Add(new PaletteCommand("Fold section", () => _view.FoldSection(section)));
        }

        if (!_reading && _view.TableCellAtCaret() is { } cell)
        {
            CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(screen.X, screen.Y, 1, 1), items, TableItems(cell), ColumnItems(cell), AlignmentItems(cell));
            return;
        }

        CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(screen.X, screen.Y, 1, 1), items);
    }

    /// <inheritdoc/>
    void ISearchHost.ShowSearchBar(bool open)
    {
        _content.Height = Dim.Fill(open ? 3 : 2);
        _search.Bar.Visible = open;
        SetNeedsLayout();
    }

    /// <inheritdoc/>
    void ISearchHost.FocusDocument()
    {
        if (_editing)
        {
            _editor.SetFocus();
        }
        else
        {
            _view.SetFocus();
        }
    }

    /// <inheritdoc/>
    void ISearchHost.ShowMessage(string text, bool error) => ShowMessage(text, error);

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            StopExternalTimer();
            CancelFoldTimer();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// The heading path above the top line: the headings that start at or before the top line's text, outermost first, each heading
    /// replacing the headings of its level or deeper.
    /// </summary>
    internal string HeadingPath()
    {
        int top = _view.TopOffset;
        var path = new List<OutlineEntry>();
        foreach (OutlineEntry entry in _outline)
        {
            if (entry.Start > top)
            {
                break;
            }

            while (path.Count > 0 && path[^1].Level >= entry.Level)
            {
                path.RemoveAt(path.Count - 1);
            }

            path.Add(entry);
        }

        return string.Join(PathSeparator, path.Select(entry => entry.Text));
    }

    /// <summary>
    /// The scroll position: <c>All</c> when every line fits, <c>Top</c> and <c>Bot</c> at the ends, else the percentage of the way down.
    /// </summary>
    /// <param name="top">The top line.</param>
    /// <param name="lineCount">The number of display lines.</param>
    /// <param name="pageLines">The number of lines the view shows.</param>
    internal static string ScrollPosition(int top, int lineCount, int pageLines)
    {
        int max = lineCount - pageLines;
        if (max <= 0)
        {
            return "All";
        }

        if (top <= 0)
        {
            return "Top";
        }

        if (top >= max)
        {
            return "Bot";
        }

        return $"{top * 100 / max}%";
    }

    // Shows the message line's status (the caret's link or the heading path) in view mode, or nothing in edit mode, and the position on the
    // title bar: the scroll position in view mode, the caret's line and column in edit mode, then the document's line count. A message
    // replaces the status only.
    private void ShowStatus()
    {
        string count = LineCountText(_editor.Buffer.LineCount);
        if (_editing)
        {
            _message.SetStatus(string.Empty);
            SetPosition(CaretLocation(_editor) + PositionGap + count);
            return;
        }

        // A link's status (its URL, with an arrow) is not a heading path, so it does not get the heading path's marker.
        _message.SetStatus(LeftStatus(), headingPath: _view.CaretLink is null);
        SetPosition(ScrollPosition(_view.TopLine, _view.LineCount, _view.PageLines) + PositionGap + count);
    }

    /// <summary>The gap between the parts of the title bar's position: the scroll position or caret location, and the line count.</summary>
    private const string PositionGap = "  ";

    /// <summary>The line count of the document as the title bar shows it: <c>1 line</c> for one line, else <c>n lines</c>.</summary>
    internal static string LineCountText(int lines) => lines == 1 ? "1 line" : $"{lines} lines";

    /// <summary>The caret's 1-based line and column in the editor's text, as <c>line:col</c>, for the edit-mode status.</summary>
    internal static string CaretLocation(SourceEditor editor)
    {
        var location = editor.Buffer.GetLocation(editor.CaretOffset);
        return $"{location.Line}:{location.Column}";
    }

    /// <summary>Shows a message in place of the status for <see cref="MessageDuration"/>, or until the next key.</summary>
    /// <param name="text">The message.</param>
    /// <param name="error">Whether the message reports an error.</param>
    internal void ShowMessage(string text, bool error)
    {
        _cancelExpiry?.Invoke();
        _message.ShowMessage(text, error);
        _cancelExpiry = _schedule(MessageDuration, ExpireMessage);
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

    // ----- Quit and switch -----

    /// <summary>Ctrl+Q: the document closes when the unsaved-changes flow lets it, and the window stops.</summary>
    private void Quit()
    {
        if (_host is not null)
        {
            _host.Quit();
            return;
        }
        if (CloseOrKeep("Quit") == CloseOutcome.Closed)
        {
            Stop();
        }
    }

    /// <summary>
    /// Ctrl+O: the picker is shown, and a file chosen there replaces the document once the unsaved-changes flow lets the document close. A
    /// quit in the picker quits the application.
    /// </summary>
    private void OpenPicker()
    {
        if (_host is not null)
        {
            _host.Browse();
            return;
        }
        (PickOutcome outcome, OpenedFile? file) = _pickFile();
        switch (outcome)
        {
            case PickOutcome.Chosen when file is not null:
                if (CloseOrKeep("Open") == CloseOutcome.Closed)
                {
                    _back.Clear();
                    SwitchTo = file;
                    Stop();
                }

                break;
            case PickOutcome.Quit:
                Quit();
                break;
        }
    }

    /// <summary>
    /// The unsaved-changes flow of a quit or a switch: Closed means the document may be left. Otherwise the window stays, and a reload or a
    /// failed save is shown. A new file that the flow saves is recorded in the recent list, as a save from the window is.
    /// </summary>
    /// <param name="action">The title of the question: what the user started.</param>
    private CloseOutcome CloseOrKeep(string action)
    {
        bool wasNew = !_opened.File.Exists;
        CloseResult result = InFlow(() => _controller.CloseFlow(_editor.Buffer.Text, () => AskUnsaved(action), AskExternalChange));
        RefreshDirty();
        switch (result.Outcome)
        {
            case CloseOutcome.Closed when wasNew && _opened.File.Exists:
                _onFirstSave?.Invoke();
                break;
            case CloseOutcome.Reloaded:
                ReplaceBufferWithFile();
                ShowMessage(Reloaded, error: false);
                break;
            case CloseOutcome.Failed:
                ShowMessage(result.Error ?? "the file cannot be saved", error: true);
                break;
        }

        return result.Outcome;
    }

    /// <summary>The question of the unsaved-changes flow. Save is the default, and Esc cancels.</summary>
    private UnsavedChoice AskUnsaved(string action)
    {
        int? choice = Confirm.Choose(Ui, action, $"Save changes to {FileName}?", "Save", "Discard", "Cancel");
        return choice switch
        {
            0 => UnsavedChoice.Save,
            1 => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel,
        };
    }

    // ----- Save -----

    /// <summary>
    /// Ctrl+S: writes the text to the file, after the question about a change on disk. The result is shown; a first save of a new file calls
    /// the first-save action.
    /// </summary>
    private bool Save()
    {
        bool wasNew = !_opened.File.Exists;
        SaveResult result = InFlow(() => _controller.SaveFlow(_editor.Buffer.Text, AskExternalChange));
        RefreshDirty();
        switch (result.Outcome)
        {
            case SaveOutcome.Saved:
                if (wasNew)
                {
                    _onFirstSave?.Invoke();
                }

                ShowMessage(Saved, error: false);
                break;
            case SaveOutcome.Reloaded:
                ReplaceBufferWithFile();
                ShowMessage(Reloaded, error: false);
                break;
            case SaveOutcome.Failed:
                ShowMessage(result.Error ?? "the file cannot be saved", error: true);
                break;
        }
        return result.Outcome == SaveOutcome.Saved;
    }

    /// <summary>The question for a file that changed on disk before a save. Overwrite is the default, and Esc cancels.</summary>
    private ExternalChangeChoice AskExternalChange()
    {
        int? choice = Confirm.Choose(
            Ui,
            "Save",
            $"{FileName} changed on disk since it was opened. Overwrite it, reload it, or cancel?",
            "Overwrite",
            "Reload",
            "Cancel");
        return choice switch
        {
            0 => ExternalChangeChoice.Overwrite,
            1 => ExternalChangeChoice.Reload,
            _ => ExternalChangeChoice.Cancel,
        };
    }

    // ----- Text and file -----

    /// <summary>
    /// Replaces the buffer's text with the file's text, as one undo step: only the lines that differ are replaced, and within them only the
    /// characters that differ, so the caret, the selection and the folds (which are anchors in the buffer) keep their places where their lines
    /// did not change. In view mode the view is rendered from the new text now; in edit mode it is rendered when the view is shown again.
    /// Returns true when the undo history had steps.
    /// </summary>
    private bool ReplaceBufferWithFile()
    {
        EndRun();
        TextDocument buffer = _editor.Buffer;
        bool hadHistory = buffer.UndoStack.CanUndo;
        string current = buffer.Text;
        string target = _opened.File.Text.Text;
        IReadOnlyList<(int Start, int Removed, string Inserted)> replacements = TextDiff.Replacements(current, target);

        buffer.UndoStack.StartUndoGroup();
        try
        {
            // From the last to the first, so that each replacement's offset is still the one in the text it was computed from.
            for (int i = replacements.Count - 1; i >= 0; i--)
            {
                (int start, int removed, string inserted) = replacements[i];
                buffer.Replace(start, removed, inserted);
            }
        }
        finally
        {
            buffer.UndoStack.EndUndoGroup();
        }

        if (!_editing)
        {
            RenderBuffer();
        }

        RefreshDirty();
        ShowStatus();
        return hadHistory;
    }

    // ----- External changes -----

    /// <summary>
    /// Checks the file for a change on disk, as the timer does, and shows what the controller did. A check that is not idle is skipped
    /// without reading the file, so the change is seen by a later check.
    /// </summary>
    internal void CheckExternalChange()
    {
        if (Stopped || !IsIdle)
        {
            return;
        }

        ExternalResult result = _controller.CheckExternal(() => _dirty, AskReloadOverMine, AskKeepDeleted);
        switch (result.Outcome)
        {
            case ExternalOutcome.Reloaded:
                bool hadHistory = ReplaceBufferWithFile();
                if (hadHistory)
                {
                    ShowMessage(ReloadedFromDisk, error: false);
                }

                break;
            case ExternalOutcome.KeptMine:
                RefreshDirty();
                ShowMessage(KeptMine, error: false);
                break;
            case ExternalOutcome.KeptDeleted:
                RefreshDirty();
                ShowMessage(KeptDeleted, error: false);
                break;
            case ExternalOutcome.Close:
                if (_host is not null)
                {
                    _host.Close(_session!);
                }
                else
                {
                    ReturnToPicker = true;
                    Stop();
                }
                break;
            case ExternalOutcome.Failed:
                RefreshDirty();
                ShowMessage(result.Error ?? "the file cannot be read", error: true);
                break;
        }
    }

    /// <summary>
    /// True when no save or close flow runs, no dialog, picker, context menu or table cell field is open, and this window is the application's top runnable.
    /// A dialog or the picker is a runnable on top of it, so none of them is interrupted by a reload.
    /// </summary>
    private bool IsIdle => !_flowing && _cellField is null && (_host is null ? App?.TopRunnableView == this : _active && HasTopAncestor());

    private bool HasTopAncestor()
    {
        for (View? view = this; view is not null; view = view.SuperView)
        {
            if (view == App?.TopRunnableView) return true;
        }
        return false;
    }

    /// <summary>Runs a save or close flow, with the external check held off while it runs.</summary>
    private T InFlow<T>(Func<T> flow)
    {
        _flowing = true;
        try
        {
            return flow();
        }
        finally
        {
            _flowing = false;
        }
    }

    /// <summary>The question for a file changed on disk while the document is dirty. Keep mine is the default; true means Reload.</summary>
    private bool AskReloadOverMine()
    {
        int? choice = Confirm.Choose(Ui, "Changed on disk", $"{FileName} changed on disk. Reload it or keep your changes?", "Keep mine", "Reload");
        return choice == 1;
    }

    /// <summary>The question for a deleted or moved file. Keep is the default; true means Keep.</summary>
    private bool AskKeepDeleted()
    {
        string message = $"{FileName} was deleted or moved on disk.";
        if (_dirty)
        {
            message += " Close discards your unsaved changes.";
        }

        return Confirm.Choose(Ui, "Deleted on disk", message, "Keep", "Close") != 1;
    }

    // The timer runs while the window runs: it starts when the window starts running and stops when it stops.
    protected override void OnIsRunningChanged(bool newIsRunning)
    {
        base.OnIsRunningChanged(newIsRunning);
        if (_host is not null) return;
        if (newIsRunning)
        {
            _externalTimer = App?.AddTimeout(ExternalCheckInterval, OnExternalTick);
            return;
        }

        StopExternalTimer();
    }

    private bool OnExternalTick()
    {
        if (Stopped)
        {
            return false;
        }

        CheckExternalChange();
        return true;
    }

    private void StopExternalTimer()
    {
        if (_externalTimer is not null)
        {
            App?.RemoveTimeout(_externalTimer);
            _externalTimer = null;
        }
    }


    private IEditorSession? _session;
    internal void Mount(IEditorHost host, IEditorSession session)
    {
        _host = host;
        _session = session;

        // The tab shows the name and the star, so the title bar's row goes to the document, and the mode and position move to the message line.
        _titleBar.Visible = false;
        _content.Y = 0;
        ShowPosition();
    }
    internal void ActivateSession()
    {
        _active = true;
        _externalTimer ??= App?.AddTimeout(ExternalCheckInterval, OnExternalTick);
        CheckExternalChange();
    }
    internal void DeactivateSession()
    {
        _active = false;
        StopExternalTimer();
    }
    internal bool SaveSession() => Save();
    internal bool PrepareSession()
    {
        if (_cellField is null) return true;
        OnCellFieldAction(CellFieldAction.Commit);
        return _cellField is null;
    }

    private void Stop()
    {
        Stopped = true;
        App?.RequestStop(this);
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
}
