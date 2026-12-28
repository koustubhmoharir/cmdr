using System.Collections.Immutable;
using Mdedit.Core;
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
/// The borderless main window of a document, shown in a tab of the workspace: the document on the first row, the message line (the
/// heading path, or a message in its place, with the mode and the position at its right), and the key hints on the last row. The document area
/// holds the rendered view, or the source editor in edit mode; both show the one source buffer.
/// </summary>
/// <remarks>
/// <para>
/// <b>Quit and browse.</b> Ctrl+Q and Ctrl+O are the host's: Ctrl+Q asks the host to quit, and Ctrl+O asks it to browse for another file, and the
/// host asks about unsaved changes (see <see cref="IEditorHost"/>). Esc is swallowed in view mode (see <b>Links</b> for Alt+Left and Alt+Right).
/// </para>
/// <para>
/// <b>Links.</b> In view mode Tab and Shift+Tab move between links, Ctrl+Enter and a Ctrl+click follow one, and Alt+Left and Alt+Right go back and
/// forward through the places the host's tabs left. A file link asks the host to navigate to the file, which opens it in a tab (see
/// <c>MainWindow.Navigation.cs</c>).
/// </para>
/// <para>
/// <b>Modes.</b> The window opens in read mode (see <b>Read mode</b>), except that a new file (one that does not exist yet) opens in edit mode, and a
/// large file (over <see cref="LargeFileBytes"/> on disk) opens in edit mode with <see cref="LargeFileOpened"/>. Alt+E switches between the modes, and Esc closes an open search. The view is
/// rendered from the buffer when the buffer's version moved since its last render (see <see cref="RenderBuffer"/>). Ctrl+Z and Ctrl+Y undo
/// and redo the buffer in view mode; in edit mode the editor's own keys do it.
/// </para>
/// <para>
/// <b>Read mode.</b> Alt+R shows the view read-only: it is view mode with <see cref="_reading"/> set, and edit mode never is. From edit mode it
/// goes through view mode, so the caret and the selection carry over. Every key and paste that would change the text is refused with
/// <see cref="ReadOnlyMessage"/> (see <see cref="RefuseReadOnly"/>), while copy, search, folding, links, the outline and the other commands work.
/// The keys of <see cref="ReadKeys"/> (h, j, k, l and H, J, K, L, w, b and W, B, Ctrl+J, Ctrl+K, Space, g, G, /, n, N, :, c, C, z, 0 to 6, o,
/// Enter, Ctrl+H or Backspace, Ctrl+L, <, > and e) run the
/// commands they stand for, as their modifier keys do; e leaves read mode for view mode (see <see cref="ShowEditableView"/>). A plain click on a
/// link follows it, as a Ctrl+click does in view mode. Alt+E goes to edit mode from read mode. Every window of a tab starts in read mode, except
/// a new or large file, which starts in edit mode.
/// </para>
/// <para>
/// <b>Syntax.</b> The document's markup is its <see cref="IDocumentSyntax"/>; the description here is that of Markdown, whose view can be edited.
/// When the syntax cannot edit the view (<see cref="IDocumentSyntax.CanEditView"/> is false), there are read mode and edit mode only: every
/// path that shows the view shows it in read mode, e in read mode goes to edit mode as Alt+E does, and no hint or command offers view mode.
/// The view is parsed with the files that the source includes (see <see cref="FileIncludeSource"/>).
/// </para>
/// <para>
/// <b>Line numbers.</b> Both modes show the source line numbers at the left of the document: the view has a gutter
/// (<see cref="LineNumberGutter"/>), and the editor its own line-number gutter (<see cref="SourceEditor.ShowLineNumbers"/>). Alt+L shows or
/// hides them in either mode, and the choice is kept for the run in the <see cref="DisplayOptions"/> that the factory gives every window of its tabs.
/// </para>
/// <para>
/// <b>Go to line.</b> Ctrl+G asks for a line number in both modes (see <c>MainWindow.GoToLine.cs</c>) and goes to that line's start.
/// </para>
/// <para>
/// <b>Inline code.</b> Ctrl+' writes inline code in view mode and edit mode (see <c>MainWindow.InlineCode.cs</c>).
/// </para>
/// <para>
/// <b>Messages.</b> A message stays for <see cref="MessageDuration"/> or until the next key, whichever is first. The delay runs through
/// the scheduler, so tests drive the expiry.
/// </para>
/// <para>
/// <b>Saving.</b> Ctrl+S in either mode writes the buffer's text to the file (see <see cref="DocumentController.SaveFlow"/>). A file that
/// changed on disk asks Overwrite, Reload or Cancel first. The tab asks about unsaved changes when it is quit or closed, and a
/// failed save keeps the window open. A new file is dirty until its first save.
/// </para>
/// <para>
/// <b>External changes.</b> A timer checks the file once a second while the window is active in its tab (see <see cref="CheckExternalChange"/>).
/// The check waits while a dialog, the context menu or a save flow is up, and is then done as soon as they close. A deleted file that the user
/// closes asks the host to close the tab.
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

    /// <summary>The message after the source of a selection or block was copied.</summary>
    /// <param name="syntax">The syntax of the source.</param>
    internal static string CopiedSource(IDocumentSyntax syntax) => $"Copied {syntax.Name}";

    /// <summary>The message of a copy whose text is over <see cref="Osc52.MaxBytes"/>, which is not copied.</summary>
    internal const string TooLargeToCopy = "Too large to copy";

    /// <summary>
    /// Shift+F1, in both modes. The window does not take it: the workspace shows the file path menu of the tab, and the palette's File path runs
    /// the same key there.
    /// </summary>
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
    internal static readonly Key ModeKey = Key.E.WithAlt;

    /// <summary>The key that shows the view read-only (read mode), from view mode or edit mode. It does nothing in read mode.</summary>
    internal static readonly Key ReadKey = Key.R.WithAlt;

    /// <summary>The message of an edit refused in read mode: the text does not change.</summary>
    internal const string ReadOnlyMessage = "Read-only: e to edit";

    // The title of the question that a large file's view render asks first.
    private const string LargeFileTitle = "Large file";

    private readonly IEditorHost _host;
    private readonly Func<TimeSpan, Action, Action> _schedule;
    private readonly OpenedFile _opened;
    private readonly DocumentController _controller;
    private readonly long _largeFileBytes;
    private readonly DisplayOptions _display;
    private readonly IDocumentSyntax _syntax;
    private readonly IIncludeSource _includes;

    // The read-mode keys of the syntax.
    private readonly IReadOnlyList<ReadKey> _readKeys;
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

    // True while a save flow or an external check waits for the answer of its question (see Save and CheckExternalChange). The external check
    // waits for it, and a save is refused meanwhile.
    private bool _flowing;

    // True while the tab shows this window and the session is active (see ActivateSession): the external check runs only then.
    private bool _active;

    /// <summary>The session of the tab that shows the window, set by the session when it is made. The host closes it when the file is deleted.</summary>
    internal IEditorSession? Session { get; set; }

    internal event Action? SessionChanged;
    internal long Revision { get; private set; }
    internal bool Dirty => _dirty;

    /// <summary>
    /// Creates the window over a file, with the view at the document's start.
    /// </summary>
    /// <param name="file">The file to show.</param>
    /// <param name="host">The host of the tab that shows the window: it quits, browses, navigates and closes for the window.</param>
    /// <param name="schedule">
    /// Runs an action once after a delay on the UI thread, and returns a function that cancels it. Null uses the application's timers.
    /// Tests pass a fake, so that a message's expiry is driven without waiting.
    /// </param>
    /// <param name="largeFileBytes">
    /// The size above which the file opens in edit mode. Tests lower it; the application uses <see cref="LargeFileBytes"/>.
    /// </param>
    /// <param name="display">
    /// The display choices of the run (see <see cref="DisplayOptions"/>), shared with the other windows of the factory's tabs. Null gives the
    /// window choices of its own, with the line numbers on.
    /// </param>
    /// <param name="language">The markup language of the file. Null is Markdown.</param>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public MainWindow(
        OpenedFile file,
        IEditorHost host,
        Func<TimeSpan, Action, Action>? schedule = null,
        long largeFileBytes = LargeFileBytes,
        DisplayOptions? display = null,
        DocumentLanguage? language = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(host);

        _opened = file;
        _controller = new DocumentController(file.File);
        _host = host;
        _schedule = schedule ?? ScheduleOnApp;
        _largeFileBytes = largeFileBytes;
        _display = display ?? new DisplayOptions();
        language ??= DocumentLanguage.Markdown;
        _syntax = language.Syntax;
        _includes = new FileIncludeSource(file.Path);
        _readKeys = ReadKeys.For(_syntax);

        // No border: the document area, the message line and the hints fill the window.
        BorderStyle = LineStyle.None;

        // The buffer holds the text from the start. A large file's view is rendered only when the view is first shown.
        _editor = new SourceEditor(language.Highlighting) { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false, LineBreak = file.File.Text.Newline };
        _editor.Text = file.File.Text.Text;
        _editor.Buffer.UndoStack.ClearAll();
        _fragments = SourceFragments.FromSaved(_editor.Buffer.Text);
        ((IDocument)_editor.Buffer).TextChanged += TrackSource;
        bool large = IsLarge;

        RenderDocument document = large ? _syntax.Parse(string.Empty) : ParseView(file.File.Text.Text);
        _outline = Outline.Of(document);
        // The line-number gutter is at the left of the view, and the view starts after it (zero columns while the gutter is hidden).
        // The numbers are drawn as the folds' glyphs are, which is the dim style of the view.
        _gutter = new LineNumberGutter(SourceLineOfRow, normal => MdColors.For(new CellStyle(StyleRole.FoldGlyph), normal), cursorRow: () => _view?.MarkedRow) { X = 0, Y = 0, Height = Dim.Fill() };
        _view = new RenderedView(document, new AnchorOffsetTracker(_editor.Buffer)) { IsAsciidoc = IsAsciidoc, X = Pos.Right(_gutter), Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        // The document area is the rows above the search bar (or the message line), and has no border. It can hold the focus, as the frame did:
        // a view cannot be focused while its parent cannot, and the view and the editor are focused through it. It is a tab group, so Tab moves
        // within the view or the editor and does not stop on the area itself.
        _content = new View { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(2), CanFocus = true, TabStop = TabBehavior.TabGroup };
        _content.Add(_gutter, _view, _editor);

        _message = new MessageLine { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _folds = new EditorFolds(_editor, _view, _syntax);
        _folds.UpdateRequested += ScheduleFoldUpdate;
        _search = new DocumentSearch(this, new ModeSearchTarget(_view, _editor, _folds, () => _editing));
        _hints.Follow(_search.Bar);
        _search.Bar.PassThroughKeys.Add(Key.R.WithCtrl);
        _search.Bar.EscapeCloses = true;

        // The search bar sits above the document. It is shown with the document area one row shorter (see ShowSearchBar).
        _search.Bar.X = 0;
        _search.Bar.Y = 0;
        _search.Bar.Width = Dim.Fill();
        _search.Bar.Height = 1;
        _search.Bar.Visible = false;
        Add(_content, _search.Bar, _message, _hints);
        WriteRaw = sequence => App?.Driver?.WriteRaw(sequence);

        // The editor's copies and cuts go to the terminal too (OSC 52), through the window's WriteRaw, so that a test that replaces it sees them.
        _editor.WriteRaw = sequence => WriteRaw(sequence);
        _editor.CopyTooLarge += () => ShowMessage(TooLargeToCopy, error: true);

        _view.PositionChanged += ShowStatus;
        _view.PositionChanged += _gutter.Refresh;
        _view.RowsChanged += _gutter.Refresh;
        _view.KeyPressed += ClearMessage;
        _view.CommandPressed += EndRun;
        _view.MovingCaret += () =>
        {
            _view.Leaf = null;
            if (_typingDocument is null) return;
            ResetTypingFormat();
            ShowPosition();
        };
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
        _editor.WrapRequested += ToggleWrap;
        ApplyReadingPreferences();

        // A new file (one that does not exist yet) opens in edit mode, as does a large file, which says so. Any other file opens in read mode.
        bool editing = large || !file.File.Exists;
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
            _reading = true;
            _view.SetFocus();
        }

        ApplyLineNumbers();
        bool previous = _dirty;
        _dirty = _controller.IsDirty(_editor.Buffer.Text);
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

    /// <summary>The name of the file, without its folder.</summary>
    private string FileName => Path.GetFileName(_opened.Path);

    /// <summary>
    /// A file error as the message line shows it: the path of the document is replaced by its name, so that a long path does not push the reason
    /// off the line.
    /// </summary>
    /// <param name="error">The error, which may hold the full path.</param>
    private string FileError(string error) => error.Replace(CurrentPath, FileName, StringComparison.Ordinal);

    /// <summary>The application, for the questions of edit mode. Only used while the window runs.</summary>
    private IApplication Ui => App ?? throw new InvalidOperationException("The window is not running in an application.");

    /// <summary>
    /// The window's keys that the view and the editor do not take. Ctrl+Q asks the host to quit and Ctrl+O asks it to browse, and Alt+E switches
    /// the mode, in both modes, Alt+O opens the outline (see <see cref="HandleOutlineKey"/>), Ctrl+G goes to a line (see <see cref="HandleGoToLineKey"/>),
    /// and Alt+L shows or hides the line numbers (see <see cref="ToggleLineNumbers"/>). Shift+F1 is not taken: it reaches the workspace.
    /// In edit mode Esc closes an open search, and Ctrl+F, F3 and Shift+F3 search (see <see cref="HandleEditKey"/>). In view mode typed characters, Backspace and
    /// Delete, and Enter, edit the text (see <c>MainWindow.ViewEditing.cs</c>), Ctrl+V and Ctrl+X paste and cut (see <c>MainWindow.ViewPaste.cs</c>),
    /// Esc is swallowed (or closes an open search), Ctrl+Z and Ctrl+Y undo and redo, and the view's search and copy keys apply. Alt+R shows read
    /// mode from view or edit mode; in read mode those editing keys are refused with <see cref="ReadOnlyMessage"/> and nothing else changes.
    /// </summary>
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        var last = _reversible;
        _reversible = null;
        if (_editing || _reading || _fragmentEditor != null || _cellField != null) return HandleWindowKey(key);
        if (key == Key.Backspace && TryTakeBack(last)) return true;
        var outer = _command;
        var command = _command = new EditCommand(CaptureSnapshot());
        try
        {
            var before = (key == Key.Enter || key == Key.Enter.WithShift || IsAsciidoc && RenderedView.IsTyping(key) &&
                    System.Text.Rune.IsLetterOrDigit(key.AsRune) &&
                    AsciidocEditing.IsSyntaxALetterBreaks(_view.Document.Text, _view.InsertionOffset)) && _view.SelectionRange == null
                ? (Text: _view.Document.Text, Caret: _view.InsertionOffset) : default;
            bool handled = HandleWindowKey(key);
            if (before.Text != null && !_editing && _view.Document.Text != before.Text)
                _reversible = (_view.Document.Text, _view.InsertionOffset, before.Text, before.Caret);
            return handled;
        }
        finally
        {
            _command = outer;
            if (command.Last is { } history) history.After = CaptureSnapshot();
        }
    }

    private bool HandleWindowKey(Key key)
    {
        if (key == Key.Q.WithCtrl)
        {
            Quit();
            return true;
        }

        if (_fragmentEditor is not null)
        {
            if (key == Key.S.WithCtrl) Save();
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

        if (key == Key.O.WithCtrl)
        {
            _host.Browse();
            return true;
        }

        if (key == SourceEditor.WrapKey)
        {
            ToggleWrap();
            return true;
        }

        if (key == ModeKey)
        {
            ToggleMode();
            return true;
        }

        if (key == Key.R.WithCtrl)
        {
            bool wasOpen = _search.IsOpen;
            var query = _search.Bar.Query;
            ShowEdit();
            _search.Open(focusBar: false);
            if (wasOpen) _search.RestoreQuery(query);
            TextAreaReplace.Run(Ui, this, _editor, _search.Bar, _search.Pattern,
                _search.Matches.Select(range => new Shared.Core.SearchMatch(range.Start, range.End - range.Start)).ToArray());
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

        if (IsAsciidoc && key == Key.B.WithAlt)
        {
            if (_search.Bar.HasFocus) return true;
            if (_reading) RefuseReadOnly();
            else ShowTextColors();
            return true;
        }

        if ((key == InlineCodeKey || key == BoldKey || key == ItalicKey) && _search.Bar.HasFocus)
        {
            return true;
        }

        // In read mode the key goes on to be refused with the other editing keys.
        if (key == InlineCodeKey && !_reading)
        {
            WriteInlineCode();
            return true;
        }

        if ((key == BoldKey || key == ItalicKey) && !_reading)
        {
            ToggleFormat(key == BoldKey ? InlineFormat.Bold : InlineFormat.Italic);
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

        if (!_reading && key == Key.Backspace && TryJoinSplit()) return true;

        // Ctrl+Z drops a pending insertion before it undoes anything; any other command ends the typing run (see ViewEditing).
        if ((key == Key.Backspace || key == Key.W.WithCtrl || key == Key.Backspace.WithCtrl)
            && TryDeleteInLeaf(key != Key.Backspace)) return true;

        if (ReleaseTypingFor(key))
        {
            return true;
        }

        if (HandleClipboardKey(key))
        {
            return true;
        }

        if (!_reading && IsAsciidoc && HandleAsciidocEdit(key)) return true;
        if (!_reading && !IsAsciidoc && TryIndentInView(key)) return true;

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
    /// The keys of edit mode that the editor does not take. Esc closes an open search and otherwise does nothing. Ctrl+F opens the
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

    /// <summary>Alt+E: edit mode from view mode, and view mode from edit mode.</summary>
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
        NormalizeEditing();
        if (_editing)
        {
            return;
        }

        if (_renderedVersion != _editor.Version)
        {
            RenderBuffer();
        }

        int offset = EmptyOffset ?? (_view.SelectionRange is null ? _view.InsertionOffset : _view.CursorOffset);
        int? anchor = _view.SelectionAnchor;
        _search.Close();
        EndRun();
        _view.SetPending(null);
        _editing = true;
        _reading = false;
        ResetTypingFormat();
        _view.EditableFormatted = false;
        _view.Visible = false;
        _editor.Visible = true;
        _editor.SetFocus();
        EnterEditFolds();
        _editor.PlaceCaret(offset, anchor);
        ShowPosition();
        ShowHints();
        ShowStatus();
    }

    /// <summary>
    /// Alt+R: shows the view read-only, with the caret and the selection where they are. From edit mode the view is shown first (see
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
            // Read mode follows the view, once it is shown: a declined render of a large file leaves the edit mode and does not enter read mode.
            ShowView(EnterReadMode);
            return;
        }

        EnterReadMode();
    }

    private void EnterReadMode()
    {
        NormalizeEditing();
        EndRun();
        _view.SetPending(null);
        SetReading(true);
    }

    /// <summary>
    /// Leaves read mode for view mode, where the text can be edited again: the view stays, with its caret. Does
    /// nothing outside read mode, or when the syntax cannot edit the view.
    /// </summary>
    internal void ShowEditableView()
    {
        if (_reading && _syntax.CanEditView)
        {
            SetReading(false);
        }
    }

    /// <summary>Sets read mode on or off, with the hints and the status that follow it.</summary>
    private void SetReading(bool reading)
    {
        ResetTypingFormat();
        _reading = reading;
        _view.EditableFormatted = !reading && _syntax.CanEditView;
        _view.SetNeedsDraw();
        ShowPosition();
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
    /// The keys that change the text in view mode, which read mode refuses: a typed character, Enter, Backspace, Delete (also of a word), Ctrl+', Ctrl+B, Ctrl+I, Ctrl+V, Ctrl+X,
    /// Ctrl+Z and Ctrl+Y. F2 and the table keys are refused where they edit a table (see <c>MainWindow.Tables.cs</c>).
    /// </summary>
    private static bool IsTextChangingKey(Key key) =>
        RenderedView.IsEditKey(key) || key == InlineCodeKey || key == BoldKey || key == ItalicKey || key == Key.V.WithCtrl || key == Key.X.WithCtrl || key == Key.Z.WithCtrl
        || key == Key.Y.WithCtrl;

    /// <summary>
    /// Shows the view, rendered from the buffer when its text moved since the last render, with the cursor at the editor's caret and the
    /// selection carried over. The view is in view mode, or in read mode when the syntax cannot edit the view. The editor's folds are given to the
    /// view first, so the view shows the folds the editor has. A large file that
    /// needs a render asks first, and stays in edit mode when the answer is no. The view keeps the caret visible; it does not keep the
    /// caret's screen row, which the editor does not report.
    /// </summary>
    /// <param name="shown">Runs when the view is shown, which is after the question when there is one. Not run when the view is not shown.</param>
    private void ShowView(Action? shown = null)
    {
        if (!_editing)
        {
            return;
        }

        if (_renderedVersion != _editor.Version && IsLarge)
        {
            // The question is in this window's tab: the view is shown when it answers Render, and the edit mode stays when it does not.
            Confirm.Choose(Ui, this, LargeFileTitle, $"Render {_opened.File.Bytes.Length / (1024.0 * 1024.0):0.#} MB?", ["Render", "Cancel"], choice =>
            {
                if (choice == 0 && _editing)
                {
                    ShowViewNow(shown);
                }
            });
            return;
        }

        ShowViewNow(shown);
    }

    private void ShowViewNow(Action? shown)
    {
        bool rendering = _renderedVersion != _editor.Version;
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
        _reading = !_syntax.CanEditView;
        _view.EditableFormatted = !_reading;
        _editor.Visible = false;
        _view.Visible = true;
        _view.SetFocus();
        _view.PlaceCaret(offset, anchor);
        if (anchor is null) _view.SetInsertionOffset(offset);
        ShowPosition();
        ShowHints();
        ShowStatus();
        shown?.Invoke();
    }

    /// <summary>
    /// Renders the view from the buffer's text, and gives the view the new document (see <see cref="RenderedView.SetDocument"/>). The outline
    /// and the search follow the document.
    /// </summary>
    private void RenderBuffer(int? editCaret = null)
    {
        RenderDocument document = ParseView(_editor.Buffer.Text);
        _outline = Outline.Of(document);
        _view.SetDocument(document, editCaret);
        _search.Refresh();
        _renderedVersion = _editor.Version;
    }

    /// <summary>Parses a text as the view shows it: with coloured code blocks and the included files.</summary>
    private RenderDocument ParseView(string text) => _syntax.Parse(text, TextMateColorizer.Shared, _includes);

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
    /// Restores the formatted editing state at the corresponding boundary of the undo group.
    /// Source edits and reloads use the caret supplied by the buffer.
    /// </summary>
    /// <param name="redo">True to redo, false to undo.</param>
    private void UndoView(bool redo)
    {
        _restored = null;
        if (_editor.Undo(redo) is not { } caret)
        {
            return;
        }

        ResetTypingFormat();
        if (_restored is { } state) RestoreSnapshot(state);
        else RenderBuffer(caret); // Source-mode edits and file reloads have no formatted snapshot.
        _restored = null;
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

        // The line count on the message line changes with the text, in both modes, and so do the digits of the line numbers.
        ApplyLineNumbers();
        ShowStatus();
    }

    /// <summary>Recomputes the dirty state from the buffer and the file. The tab shows the star, from the session's dirty state.</summary>
    private void RefreshDirty()
    {
        bool previous = _dirty;
        _dirty = _controller.IsDirty(_editor.Buffer.Text);
        if (previous != _dirty) SessionChanged?.Invoke();
    }

    // The position as ShowStatus sets it (see SetPosition).
    private string _position = string.Empty;

    /// <summary>Sets the position, which the message line shows at its right (see <see cref="ShowPosition"/>).</summary>
    private void SetPosition(string position)
    {
        _position = position;
        ShowPosition();
    }

    /// <summary>
    /// Shows the mode and the position at the right of the message line, as <c>[view]  Top  12 lines</c>. The mode is the one the window is in,
    /// and it is shown with the position, so that a change of mode is shown with the position it keeps.
    /// </summary>
    private void ShowPosition()
    {
        string mode = _editing ? "[edit]" : _reading ? "[view]" : TypingIndicator;
        _message.SetPosition(mode.Length == 0 ? _position : mode + PositionGap + _position);
    }

    /// <summary>The key hints of the current mode, with the palette's key and Quit at the right.</summary>
    private void ShowHints() => _hints.Show(_editing ? MdeditHints.EditFor(_syntax) : _reading ? MdeditHints.Read : MdeditHints.View, MdeditHints.Right);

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
        _view.MarksCursorRow = !_display.LineNumbers; // the gutter has the mark when it shows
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
    /// text (see <see cref="RenderedView.SourceOffsetOfRow"/>). Negative rows are above the viewport. While the buffer is ahead of the view's
    /// document (the view is then hidden) there is none: the row's offset is one of that document, not of the buffer.
    /// </summary>
    /// <param name="row">The row within the view.</param>
    private int? SourceLineOfRow(int row) =>
        _renderedVersion == _editor.Version && _view.SourceOffsetOfRow(row) is { } offset ? _editor.Buffer.GetLocation(offset).Line : null;

    // ----- Search and copy -----

    /// <summary>
    /// The keys of the view's search and copy: Ctrl+F opens the bar, F3 goes to the next match and Shift+F3 to the previous one, Ctrl+C copies
    /// the selection (or the block under the cursor) as plain text, and Alt+C as source. Returns false for a key they do not bind.
    /// </summary>
    private bool HandleSearchKey(Key key)
    {
        if (key == Key.C.WithCtrl)
        {
            CopyView(source: false);
        }
        else if (key == Key.C.WithAlt)
        {
            CopyView(source: true);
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
    /// Writes the selection (or the block under the cursor) to the clipboard with OSC 52, as plain text or as source, and to the application
    /// clipboard when there is one (so that Ctrl+V pastes it back in this session), and says what was copied. A copy with nothing in it does
    /// nothing; a text over <see cref="Osc52.MaxBytes"/> is not copied.
    /// </summary>
    /// <param name="source">True for the source, false for the plain rendered text.</param>
    internal void CopyView(bool source)
    {
        RenderDocument document = _view.Document;
        if (ViewCopy.RangeOf(document, _view.SelectionRange, _view.CursorOffset) is not { } range)
        {
            return;
        }

        string text = source
            ? _syntax.CopySource(document, range.Start, range.End)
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
        ShowMessage(source ? CopiedSource(_syntax) : CopiedText, error: false);
    }

    /// <summary>
    /// Opens the context menu at a screen position, the mouse's for a right-click and the cursor's for the menu key. The entries are Copy
    /// text and the copy of the source (see <see cref="DocumentLanguage.CopySourceName"/>); Cut when there is a selection, and Paste when the application clipboard holds text; Fold or Unfold (labelled by
    /// the state of the unit at that position), Unfold all inside, and Fold section (the section around the caret) when they apply; and the
    /// table items (see <see cref="TableItems"/>) when the caret is in a table cell. Read mode has none of the editing entries (Cut, Paste and the
    /// table items). The menu is built for each opening, since its entries depend on the position.
    /// </summary>
    /// <param name="screen">The screen cell to open the menu beside.</param>
    private void ShowContextMenu(Point screen)
    {
        var items = new List<PaletteCommand>
        {
            new PaletteCommand("Copy text", () => CopyView(source: false)),
            new PaletteCommand(DocumentLanguage.CopySourceName(_syntax), () => CopyView(source: true)),
        };
        // Read mode has no edits, so its menu has no Cut, Paste or table items (see MainWindow.Tables.cs), which are the edits of the menu.
        if (!_reading && _view.SelectionRange is not null)
        {
            items.Add(new PaletteCommand("Cut", () => CutSelection()));
        }

        AddReferenceCommands(items);
        if (!_reading && IsAsciidoc) items.Add(new PaletteCommand("Text color…", ShowTextColors, "Alt+B"));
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
            var anchor = new System.Drawing.Rectangle(screen.X, screen.Y, 1, 1);
            if (IsAsciidoc) CommandPalette.ShowContext(Ui, anchor, items, AsciidocTableItems(cell));
            else CommandPalette.ShowContext(Ui, anchor, items, TableItems(cell), ColumnItems(cell), AlignmentItems(cell));
            return;
        }

        CommandPalette.ShowContext(Ui, new System.Drawing.Rectangle(screen.X, screen.Y, 1, 1), items);
    }

    /// <inheritdoc/>
    void ISearchHost.ShowSearchBar(bool open)
    {
        _content.Y = open ? 1 : 0;
        _content.Height = Dim.Fill(2);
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
    // message line: the scroll position in view mode, the caret's line and column in edit mode, then the document's line count. A message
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

    /// <summary>The gap between the parts of the position: the scroll position or caret location, and the line count.</summary>
    private const string PositionGap = "  ";

    /// <summary>The line count of the document as the message line shows it: <c>1 line</c> for one line, else <c>n lines</c>.</summary>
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

    // ----- Quit -----

    /// <summary>Ctrl+Q: the host quits, which asks about the unsaved changes of the tab.</summary>
    private void Quit() => _host.Quit();

    // ----- Save -----

    /// <summary>
    /// Ctrl+S: writes the text to the file, after the question about a change on disk. The result is shown, and <paramref name="done"/> receives
    /// whether the file was saved, once the question is answered. A save is refused while a question about the file is open over the window, or
    /// while another save or external check waits for its answer: <paramref name="done"/> then receives false.
    /// </summary>
    /// <param name="done">Receives true when the file was saved. May be <c>null</c>.</param>
    private void Save(Action<bool>? done = null)
    {
        if (_flowing || DialogScope.Of(this)?.HasOpenDialog == true || !CommitFragment())
        {
            done?.Invoke(false);
            return;
        }

        NormalizeEditing();
        SimplifyGeneratedMarks();
        RunHeld(release => _controller.SaveFlow(_editor.Buffer.Text, AskExternalChange, result =>
        {
            release();
            RefreshDirty();
            switch (result.Outcome)
            {
                case SaveOutcome.Saved:
                    _saveGeneration++;
                    _fragments = _fragments.MarkSaved();
                    ShowMessage(Saved, error: false);
                    break;
                case SaveOutcome.Reloaded:
                    ReplaceBufferWithFile();
                    ShowMessage(Reloaded, error: false);
                    break;
                case SaveOutcome.Failed:
                    ShowMessage(FileError(result.Error ?? "the file cannot be saved"), error: true);
                    break;
            }

            done?.Invoke(result.Outcome == SaveOutcome.Saved);
        }));
    }

    // Runs a flow of the controller with the external check held off until the flow's done calls release. A flow that throws before done releases
    // the hold itself, so that no later save or check is refused for good. The exception propagates. A release is given once.
    private void RunHeld(Action<Action> flow)
    {
        bool released = false;
        void Release()
        {
            if (!released)
            {
                released = true;
                _flowing = false;
            }
        }

        _flowing = true;
        try
        {
            flow(Release);
        }
        catch
        {
            Release();
            throw;
        }
    }

    /// <summary>
    /// The question for a file that changed on disk before a save, in this window's tab. Overwrite is the default, and Esc cancels. The answer
    /// is given to <paramref name="answered"/> when the question closes.
    /// </summary>
    private void AskExternalChange(Action<ExternalChangeChoice> answered)
    {
        Confirm.Choose(
            Ui,
            this,
            "Save",
            Confirm.FileQuestion(_opened.Path, "Overwrite it, reload it, or cancel?", "The file changed on disk since it was opened."),
            ["Overwrite", "Reload", "Cancel"],
            choice => answered(choice switch
            {
                0 => ExternalChangeChoice.Overwrite,
                1 => ExternalChangeChoice.Reload,
                _ => ExternalChangeChoice.Cancel,
            }));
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

        _saveGeneration++;
        _fragments = SourceFragments.FromSaved(target);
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
        if (!IsIdle)
        {
            return;
        }

        // The questions may be open over the window for a while: the external check waits for them (see IsIdle).
        RunHeld(release => _controller.CheckExternal(() => _dirty, AskReloadOverMine, AskKeepDeleted, result =>
        {
            release();
            ShowExternalResult(result);
        }));
    }

    // Shows what the check for a change on disk did: a reload, a kept state, a close of the document, or an error.
    private void ShowExternalResult(ExternalResult result)
    {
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
                if (Session is { } session)
                {
                    _host.Close(session);
                }

                break;
            case ExternalOutcome.Failed:
                RefreshDirty();
                ShowMessage(FileError(result.Error ?? "the file cannot be read"), error: true);
                break;
        }
    }

    /// <summary>
    /// True when no save or external flow runs, no table cell field is open, no dialog is open over this window in its tab, and the session is
    /// active in its tab with this window in the application's top runnable. A dialog is a runnable on top of it, or a layer of the tab (see
    /// <see cref="DialogScope"/>), so none of them is interrupted by a reload.
    /// </summary>
    private bool IsIdle => !_flowing && _cellField is null && _fragmentEditor is null && _active && HasTopAncestor() && DialogScope.Of(this)?.HasOpenDialog != true;

    private bool HasTopAncestor()
    {
        for (View? view = this; view is not null; view = view.SuperView)
        {
            if (view == App?.TopRunnableView) return true;
        }
        return false;
    }

    /// <summary>
    /// The question for a file changed on disk while the document is dirty, in this window's tab. Keep mine is the default; the answer is true
    /// for Reload and false for Keep mine. Esc keeps mine.
    /// </summary>
    private void AskReloadOverMine(Action<bool> answered)
    {
        Confirm.Choose(Ui, this, "Changed on disk", Confirm.FileQuestion(_opened.Path, "The file changed on disk. Reload it or keep your changes?", "Reloading discards your unsaved changes."), ["Keep mine", "Reload"], choice => answered(choice == 1));
    }

    /// <summary>
    /// The question for a deleted or moved file, in this window's tab. Keep is the default; the answer is true for Keep and false for Close. Esc
    /// keeps.
    /// </summary>
    private void AskKeepDeleted(Action<bool> answered)
    {
        string? warning = _dirty ? "Close discards your unsaved changes." : null;

        Confirm.Choose(Ui, this, "Deleted on disk", Confirm.FileQuestion(_opened.Path, "The file was deleted or moved on disk. Keep it or close it?", warning), ["Keep", "Close"], choice => answered(choice != 1));
    }

    private bool OnExternalTick()
    {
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


    internal void ActivateSession()
    {
        _active = true;
        ApplyReadingPreferences();

        // Another tab may have changed the choice of the run while this one was hidden.
        if (_editor.ShowLineNumbers != _display.LineNumbers)
        {
            ApplyLineNumbers();
        }

        _externalTimer ??= App?.AddTimeout(ExternalCheckInterval, OnExternalTick);
        CheckExternalChange();
    }
    internal void DeactivateSession()
    {
        _active = false;
        StopExternalTimer();
    }
    internal void SaveSession(Action<bool> done) => Save(done);
    internal bool PrepareSession()
    {
        if (!CommitFragment()) return false;
        if (_cellField is null) return true;
        OnCellFieldAction(CellFieldAction.Commit);
        return _cellField is null;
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
