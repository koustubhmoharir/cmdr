using System.Globalization;
using Cfgedit.Core;
using Cfgedit.Core.Env;
using Cfgedit.Core.Json;
using Cfgedit.Core.Model;
using Cfgedit.Core.Schema;
using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Cfgedit.Tui;

/// <summary>
/// The main window of the editor, shown in one of three ways: in a tab of a host (termex, through <see cref="ConfigEditorFactory"/>), embedded in a
/// tab of cmdr or logvu (through <see cref="TabConfigEditor"/>), or nested in a host's application (through <see cref="HostedEditor"/>). The
/// title bar (the file name, a star when it has unsaved changes, and its format) is over the tree, the detail line of the focused part or a message
/// in its place, and the key hints on the last row. A window in a host's tab has no title bar: its information is on the detail line.
/// </summary>
/// <remarks>
/// <para>
/// <b>Editing.</b> Enter or F2 edits the focused part: a single-line field over it, or the multi-line editor when the text needs it. While
/// the field is open, the field takes the keys (see <see cref="HandleFieldKey"/>). Ctrl+Q, Ctrl+O, Ctrl+S, Ctrl+Z, Ctrl+Y and Alt+E
/// commit the field first, and when the commit fails they do nothing.
/// </para>
/// <para>
/// <b>Quit.</b> Ctrl+Q stops a nested window, after the unsaved-changes flow. In a host's tab it is the host's quit, which the host runs. Ctrl+O
/// is the host's file browser in a tab, and does nothing nested.
/// </para>
/// <para>
/// <b>External changes.</b> A timer checks the file once a second while the window runs (see <see cref="CheckExternalChange"/>). The check
/// is skipped, and tried again on the next tick, while an inline editor is open, another runnable is on top, or a save or close flow runs.
/// A deleted file that the user closes stops the window.
/// </para>
/// </remarks>
internal sealed partial class MainWindow : Window, ISearchHost
{
    /// <summary>How long a message stays on the detail line when no key clears it.</summary>
    internal static readonly TimeSpan MessageDuration = TimeSpan.FromSeconds(4);

    /// <summary>How long after the last keystroke in an open field the schema check of the typed text runs (see <see cref="ScheduleLiveCheck"/>).</summary>
    internal static readonly TimeSpan LiveCheckDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>How often the window checks its file for a change on disk while it runs (see <see cref="CheckExternalChange"/>).</summary>
    internal static readonly TimeSpan ExternalCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>How often the window looks for remote schema work that waited for it to be idle (see <see cref="CheckRemoteSchemas"/>).</summary>
    internal static readonly TimeSpan RemoteCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>The title's fragment while a fetch for the current schema runs.</summary>
    internal const string FetchingTitle = "schema: fetching";

    /// <summary>The end of the message for a host that is not fetched from: the picker is how the user chooses another schema.</summary>
    internal const string NotAllowedSuffix = " is not allowed (Ctrl+K to choose another schema)";

    /// <summary>The title of the question about fetching a schema from a host.</summary>
    internal const string FetchQuestionTitle = "Remote schema";

    /// <summary>The message of a copy, when the value is the logical value or the path.</summary>
    internal const string CopiedValue = "Copied value";

    /// <summary>The message of a copy, when the path is copied.</summary>
    internal const string CopiedPath = "Copied path";

    /// <summary>The message of a copy whose text is over <see cref="Osc52.MaxBytes"/>, which is not copied.</summary>
    internal const string TooLargeToCopy = "Too large to copy";


    /// <summary>The message of F8 and <c>!</c> when the document has no schema problems.</summary>
    internal const string NoProblems = "no problems";

    /// <summary>The message of F8 when it wraps from the last problem to the first.</summary>
    internal const string WrappedToFirst = "wrapped to the first problem";

    /// <summary>The message of Shift+F8 when it wraps from the first problem to the last.</summary>
    internal const string WrappedToLast = "wrapped to the last problem";

    private readonly Func<TimeSpan, Action, Action> _schedule;
    private readonly OpenedFile _opened;
    private readonly EditController _controller;
    private readonly SchemaSession _schema;
    private readonly TitleBar _titleBar;
    private readonly View _content;
    private readonly TreeView _tree;
    private readonly TextModeView _textView;
    private readonly TableView _tableView;
    private readonly DetailLine _detail;
    private readonly HintsLine _hints;
    private readonly TreeSearch _search;
    private readonly TextAreaSearch _textSearch;

    /// <summary>
    /// The workspace that hosts the window in one of its tabs, or null when the window is nested (see <see cref="HostedEditor"/>). Set by the
    /// constructor. A window in a tab has no title bar: the tab shows the name and the star, and the title's other information is on the detail
    /// line's right part (see <see cref="ShowTitleInfo"/>).
    /// </summary>
    internal IEditorHost? EditorHost { get; }

    // The title's information after the file name and star: [format], the mode and the schema's fragment, as UpdateTitle makes it.
    private string _titleInfo = string.Empty;
    internal Func<CfgeditSettings>? SharedSettings { get; set; }
    internal Action<CfgeditSettings>? SettingsChanged { get; set; }
    internal IEditorSession? EditorSession { get; set; }
    internal event Action? SessionChanged;
    private string? _sessionText;
    private bool _sessionDirty;
    internal long SessionRevision { get; private set; }
    internal bool SessionBusy => _flowing;
    private bool _sessionDisposed;
    private bool _sessionActive;

    // The host's name when the window runs nested in a host (see HostedEditor), else null. A nested window has no tab, no file browser and no
    // schema picker.
    private readonly string? _hostName;

    // The name of the place that F4 goes back to, and the file's name as the detail line shows it, when the window is embedded in a tab (see
    // TabConfigEditor), else null both. An embedded window has the forced schema of its host, and no schema picker.
    private readonly string? _backTo;
    private readonly string? _browseName;
    private readonly string? _browseHint;
    private readonly string? _fileLabel;
    private Action? _cancelExpiry;
    private string? _shownHints;

    // The timer that calls CheckExternalChange. It runs from the window's start to its stop.
    private object? _externalTimer;

    // The remote schema fetches (null when the window has no fetcher and cache: no remote document is fetched), and the timer that calls
    // CheckRemoteSchemas. The fetches are cancelled when the window stops.
    private readonly RemoteSchemas? _remote;
    private object? _remoteTimer;

    // True while a save or close flow runs (see InFlow). The external check waits for it.
    private bool _flowing;

    // True while the window sets the view's text itself, so that the change is not read back as an edit.
    private bool _showingText;

    // The table of the table editor while it is shown, or null in tree and text mode. Its edits go through the controller, as the tree's do.
    private TableModel? _table;

    // The last table the tree's T Table hint found (see HasTable), so moving along a long list does not build its table on every move.
    private TableModel? _hintTable;

    // The validation of the document the controller holds, and the problems placed from it (null while the schema is None: no gutter). Every
    // reader goes through CheckCurrent, which rebuilds them when the document is another instance, so they are never stale.
    private SchemaValidation? _validation;
    private ProblemMarks? _problems;

    // The validation whose messages and hints were last shown (see SyncSchema), so that each schema message is shown once.
    private SchemaValidation? _reported;
    private readonly HashSet<string> _announced = [];

    // The pending live check of the open inline field (see ScheduleLiveCheck), or null when none is pending.
    private Action? _cancelLiveCheck;

    /// <summary>
    /// Creates the window over a file, with the tree's cursor at its start.
    /// </summary>
    /// <param name="file">The file to show.</param>
    /// <param name="host">
    /// The workspace whose tab the window is in (see <see cref="ConfigEditorFactory"/> and <see cref="TabConfigEditor"/>), or null for a nested window.
    /// The window's Quit, Ctrl+O (the host's file browser) and close go to it. Without a host, <paramref name="hostName"/> is required.
    /// </param>
    /// <param name="schedule">
    /// Runs an action once after a delay on the UI thread, and returns a function that cancels it. Null uses the application's timers.
    /// Tests pass a fake, so that a message's expiry is driven without waiting.
    /// </param>
    /// <param name="schema">
    /// The schema state of the file: the schema options and the settings, as the host made them. Null is no options and no settings,
    /// so that only a reference in the file can name a schema.
    /// </param>
    /// <param name="fetcher">
    /// Fetches the remote schema documents that are missing from the cache, when the user allows the host. The window does not dispose it.
    /// Null, or a null <paramref name="cache"/>, means no remote document is fetched and no question is asked.
    /// </param>
    /// <param name="cache">
    /// The cache that <paramref name="schema"/> reads (see <see cref="SchemaSession.DefaultSources"/>): the window writes the fetched documents
    /// into it, and revalidates the stale entries of the allowed hosts.
    /// </param>
    /// <param name="hostName">
    /// The name of the application that runs the editor nested (see <see cref="HostedEditor"/>), or null. Nested, the window has no tab, so
    /// it offers no file browser (Ctrl+O) and no schema picker (Ctrl+K), Ctrl+Q says <c>Back to</c> the host, and the title names the host.
    /// Exactly one of <paramref name="host"/> and <paramref name="hostName"/> is set.
    /// </param>
    /// <param name="backTo">
    /// The place F4 goes back to, when the window is embedded in a tab of a host (see <see cref="TabConfigEditor"/>), such as <c>commands</c>; null
    /// otherwise. Embedded, the window has the forced schema of its host: no schema picker (Ctrl+K). Ctrl+Q quits as in a tab.
    /// </param>
    /// <param name="fileLabel">
    /// The file's name as the detail line's right part shows it, before the information of the title. Used with <paramref name="backTo"/> only.
    /// </param>
    /// <param name="browseName">The palette's name of Browse files (Ctrl+O), for a host where it shows something else, or null.</param>
    /// <param name="browseHint">What the hint of that key says then, or null for Browse.</param>
    /// <exception cref="ArgumentNullException">The file is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">
    /// Neither or both of <paramref name="host"/> and <paramref name="hostName"/> are set; <paramref name="hostName"/> and <paramref name="backTo"/> are
    /// both set; or <paramref name="backTo"/> and <paramref name="fileLabel"/> are not both set.
    /// </exception>
    public MainWindow(
        OpenedFile file,
        IEditorHost? host,
        Func<TimeSpan, Action, Action>? schedule = null,
        SchemaSession? schema = null,
        SchemaFetcher? fetcher = null,
        SchemaCache? cache = null,
        string? hostName = null,
        string? backTo = null,
        string? fileLabel = null,
        string? browseName = null,
        string? browseHint = null)
    {
        ArgumentNullException.ThrowIfNull(file);
        if ((host is null) == (hostName is null))
        {
            throw new ArgumentException("a window is in a host's tab or nested in a host, one of the two", nameof(host));
        }

        if (hostName is not null && backTo is not null)
        {
            throw new ArgumentException("a window is nested in a host or embedded in a tab, not both", nameof(backTo));
        }

        if ((backTo is null) != (fileLabel is null))
        {
            throw new ArgumentException("the back place and the file label are given together", nameof(fileLabel));
        }

        _opened = file;
        EditorHost = host;
        _schedule = schedule ?? ScheduleOnApp;
        _hostName = hostName;
        _backTo = backTo;
        _fileLabel = fileLabel;
        _browseName = browseName;
        _browseHint = browseHint;
        _controller = new EditController(file.File);
        _schema = schema ?? new SchemaSession(new SchemaOptions(), CfgeditSettings.Defaults());
        if (fetcher is not null && cache is not null)
        {
            _remote = new RemoteSchemas(fetcher, cache, action => App?.Invoke(action), () => _controller.Document);
            _remote.Settled += OnRemoteSettled;
        }

        // No border: the title bar, the document area, the detail line and the hints fill the window.
        BorderStyle = LineStyle.None;

        _tree = new TreeView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
        _textView = new TextModeView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false };
        _tableView = new TableView { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), Visible = false };
        // The document area is the rows between the title bar and the detail line (or the search bar), and has no border. It can hold the focus, as
        // mdedit's does: a view cannot be focused while its parent cannot, and the tree, the text and the table are focused through it. It is a tab
        // group, so Tab moves within them and does not stop on the area itself. In a host's tab it takes the first row, where the title bar would be.
        _content = new View { X = 0, Y = EditorHost is null ? 1 : 0, Width = Dim.Fill(), Height = Dim.Fill(2), CanFocus = true, TabStop = TabBehavior.TabGroup };
        _content.Add(_tree, _textView, _tableView);

        // The title bar on the first row: the file name, the star and the glyph are clickable (they open the file path menu), then the rest of the
        // title. A click does nothing while a field is open, as the keys do not. A window in a host's tab has no title bar: the tab shows the name.
        _titleBar = new TitleBar { X = 0, Y = 0, Width = Dim.Fill(), Height = 1, Visible = EditorHost is null };
        _titleBar.FileNameClicked += (_, _) =>
        {
            if (!FieldOpen)
            {
                ShowFilePath();
            }
        };

        _detail = new DetailLine { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1 };
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _search = new TreeSearch(this, _tree, _controller);
        _textSearch = new TextAreaSearch(() => _textView, ShowTextSearchBar);
        _hints.Follow(_search.Bar);
        _hints.Follow(_textSearch.Bar);

        // The views ask for the problems at each layout and draw, so they are never those of an earlier document.
        _tree.SetProblemSource(CheckCurrent);
        _tableView.SetProblemSource(CheckCurrent);

        // The search bars sit below the title, on the same row: the tree's and the text's, of which one is open at a time. The document
        // area is one row shorter while a bar is open (see ShowSearchBar and ShowTextSearchBar).
        _search.Bar.X = 0;
        _search.Bar.Y = EditorHost is null ? 1 : 0;
        _search.Bar.Width = Dim.Fill();
        _search.Bar.Height = 1;
        _search.Bar.Visible = false;
        _textSearch.Bar.X = 0;
        _textSearch.Bar.Y = EditorHost is null ? 1 : 0;
        _textSearch.Bar.Width = Dim.Fill();
        _textSearch.Bar.Height = 1;
        _textSearch.Bar.Visible = false;
        Add(_titleBar, _content, _search.Bar, _textSearch.Bar, _detail, _hints);
        WriteRaw = sequence => App?.Driver?.WriteRaw(sequence);

        // T Table in the hints depends on the cursor's node, so the hints follow the cursor.
        _tree.CursorChanged += () =>
        {
            ShowDetail();
            ShowHints();
        };
        _tree.KeyPressed += ClearMessage;
        _tableView.CursorChanged += ShowTableDetail;
        _textView.ContentChanged += (_, _) =>
        {
            if (_showingText)
            {
                return;
            }

            SyncText();
            UpdateTitle();
        };

        // The caret's place is on the title bar (nested) or the detail line's right part (in a tab), in text mode.
        _textView.CaretChanged += (_, _) => ShowTitleInfo();

        if (_controller.Mode == EditMode.Tree)
        {
            _tree.SetDocument(_controller.Document, null);
            _tree.SetFocus();
            UpdateTitle();
            ShowHints();
            return;
        }

        // A file that does not parse opens in text mode, with the cursor at the error.
        ShowText(file.File.ParseError is { } error ? ErrorOffset(error) : 0);
        if (file.File.ParseError is { } parseError)
        {
            ShowMessage(EditController.Describe(parseError), error: true);
        }
    }

    /// <summary>The tree, for the tests.</summary>
    internal TreeView Tree => _tree;

    /// <summary>The text view of text mode, for the tests.</summary>
    internal TextModeView TextView => _textView;

    /// <summary>The grid of the table editor, for the tests.</summary>
    internal TableView Grid => _tableView;

    /// <summary>The controller, for the tests.</summary>
    internal EditController Controller => _controller;

    /// <summary>The detail line, for the tests.</summary>
    internal DetailLine Detail => _detail;

    /// <summary>The key hints, for the tests.</summary>
    internal HintsLine Hints => _hints;

    /// <summary>
    /// Writes a raw sequence to the terminal: the application's driver by default. A copy writes its OSC 52 sequence here, and a test
    /// replaces it to capture the sequence.
    /// </summary>
    internal Action<string> WriteRaw { get; set; }

    /// <summary>
    /// True once any save succeeded during the window's life: from the save key, the text's save, a save of the external-change question, or the
    /// save the unsaved-changes question of a quit makes. The hosted editor reports it (see <see cref="HostedEditResult"/>).
    /// </summary>
    internal bool Saved { get; private set; }

    /// <summary>True when the window is nested in an application (see the constructor's <c>hostName</c>): full screen, with no tab.</summary>
    private bool Hosted => _hostName is not null;

    /// <summary>True when the window is embedded in a tab of a host (see the constructor's <c>backTo</c>).</summary>
    private bool Embedded => _backTo is not null;

    /// <summary>True when the schema is the host's and cannot be changed in the window: nested or embedded. Ctrl+K opens nothing then.</summary>
    private bool SchemaForced => Hosted || Embedded;

    /// <summary>
    /// Raised by F4 in an embedded window while no field is open, in the tree, the table and the text. The tab's editor goes back to its tab
    /// when it hears it (see <see cref="TabConfigEditor"/>).
    /// </summary>
    internal event Action? BackRequested;

    /// <summary>True once the window has stopped because of a quit or a close that the flows allowed.</summary>
    internal bool Stopped { get; private set; }

    /// <inheritdoc/>
    /// <remarks>
    /// Esc is swallowed: Terminal.Gui's default Esc binding would close the window, and the window has nothing to go back to.
    /// </remarks>
    protected override bool OnKeyDown(Key key)
    {
        ClearMessage();
        if (key == CommandPalette.OpenKey && !FieldOpen)
        {
            // Ctrl+P opens the command palette in every mode, before the mode's keys see the key. An open field keeps the key: the palette is
            // not offered while a field is open.
            ShowPalette();
            return true;
        }

        if (key == Key.F4 && Embedded && !FieldOpen)
        {
            // F4 with no field open goes back to the tab. With a field open it is the field's multi-line editor (see HandleFieldKey).
            BackRequested?.Invoke();
            return true;
        }

        if (_controller.Mode == EditMode.Text)
        {
            return HandleTextKey(key);
        }

        if (InTable)
        {
            return HandleTableKey(key);
        }

        if (key == Key.K.WithCtrl)
        {
            // Ctrl+K opens the schema picker from the tree. In an open field it does nothing, so the field keeps its text. A nested or embedded
            // window has no picker (OpenSchemaPicker does nothing there).
            if (!_tree.IsEditing)
            {
                OpenSchemaPicker();
            }

            return true;
        }

        if (_tree.IsEditing && IsLeavingKey(key) && !CommitInline())
        {
            return true;
        }

        if (key == Key.E.WithAlt)
        {
            SwitchToText();
            return true;
        }

        if (!_tree.IsEditing && IsPlain(key, 'T'))
        {
            EnterTable();
            return true;
        }

        if (key == Key.Q.WithCtrl)
        {
            Quit();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            // Ctrl+O shows the host's file browser in a tab. A nested window has none: the key is taken and does nothing (BrowseFiles).
            BrowseFiles();
            return true;
        }

        if (key == Key.S.WithCtrl)
        {
            Save();
            return true;
        }

        if (key == Key.Z.WithCtrl || IsPlain(key, 'u'))
        {
            Undo();
            return true;
        }

        if (key == Key.Y.WithCtrl)
        {
            Redo();
            return true;
        }

        if (key == Key.Enter || key == Key.F2)
        {
            BeginEdit(multiline: false);
            return true;
        }

        if (key == Key.Enter.WithCtrl)
        {
            BeginEdit(multiline: true);
            return true;
        }

        if (key == Key.Tab)
        {
            MoveEditable(1);
            return true;
        }

        if (key == Key.Tab.WithShift)
        {
            MoveEditable(-1);
            return true;
        }

        if (!_tree.IsEditing && HandleStructureKey(key))
        {
            return true;
        }

        if (!_tree.IsEditing && HandleSearchKey(key))
        {
            return true;
        }

        if (!_tree.IsEditing && HandleProblemKey(key))
        {
            return true;
        }

        // F1 and ? (typed as a plain key) show the help. An open field takes ? as its text, so the key is not taken while one is open.
        if (!_tree.IsEditing && (key == Key.F1 || IsPlain(key, '?')))
        {
            ShowHelp();
            return true;
        }

        if (key == Key.Esc)
        {
            // Enter in the search bar gives the focus back to the tree, so Esc here closes a search that is still open, as cmdr's
            // panes do. Otherwise it is swallowed (see the window's Esc note).
            _search.Close();
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>
    /// The keys that leave an open inline field: each commits it first, and when the commit fails the key does nothing. Opening the search
    /// (Ctrl+F, F3 and Shift+F3, which reopens the bar) is one of them, since the bar and the editor are never open together.
    /// Ctrl+O is one only in a tab, where it shows the host's file browser: nested, it does nothing and leaves the field as it is (the field keeps its edit).
    /// </summary>
    private bool IsLeavingKey(Key key) =>
        key == Key.Q.WithCtrl || (key == Key.O.WithCtrl && !Hosted) || key == Key.S.WithCtrl || key == Key.Z.WithCtrl || key == Key.Y.WithCtrl
        || key == Key.F.WithCtrl || key == Key.F3 || key == Key.F3.WithShift;

    // ----- Search and copy -----

    /// <summary>
    /// The keys of the tree's search and copy: <c>/</c> and Ctrl+F open the bar, <c>n</c> and F3 go to the next match, <c>N</c> and Shift+F3
    /// to the previous one, <c>c</c> copies the focused value and <c>Y</c> its path. Returns false for a key they do not bind.
    /// </summary>
    private bool HandleSearchKey(Key key)
    {
        if (IsPlain(key, 'c'))
        {
            CopyFocused(valueOnly: true);
        }
        else if (IsPlain(key, 'Y'))
        {
            CopyFocused(valueOnly: false);
        }
        else if (key == Key.F.WithCtrl || IsPlain(key, '/'))
        {
            OpenSearch(focusBar: true);
        }
        else if (key == Key.F3 || IsPlain(key, 'n'))
        {
            _search.Find(next: true);
        }
        else if (key == Key.F3.WithShift || IsPlain(key, 'N'))
        {
            _search.Find(next: false);
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>Opens the search bar. An inline field is committed first; when that fails, the bar does not open.</summary>
    private void OpenSearch(bool focusBar)
    {
        if (_tree.IsEditing && !CommitInline())
        {
            return;
        }

        _search.Open(focusBar);
    }

    /// <summary>
    /// <c>c</c> and <c>Y</c>: writes the focused part's logical value, or its path, to the clipboard with OSC 52. The value is copied as it
    /// is, with its control characters. A text over <see cref="Osc52.MaxBytes"/> is not copied.
    /// </summary>
    private void CopyFocused(bool valueOnly)
    {
        if (!TryCursor(out DocNode node, out DocPart part))
        {
            return;
        }

        CopyText(valueOnly ? part.Value : PathText.Format(_controller.Document, node, part), valueOnly);
    }

    /// <summary>Writes a text to the clipboard with OSC 52, and says what was copied. A text over the limit is not copied.</summary>
    private void CopyText(string text, bool valueOnly)
    {
        if (!Osc52.Fits(text))
        {
            ShowMessage(TooLargeToCopy, error: true);
            return;
        }

        WriteRaw(Osc52.Build(text));
        ShowMessage(valueOnly ? CopiedValue : CopiedPath, error: false);
    }

    /// <summary>True while an inline field is open: the tree's, or the table's when the table is shown.</summary>
    private bool FieldOpen => InTable ? _tableView.IsEditing : _tree.IsEditing;

    /// <summary>
    /// Copy file path… without a host, and a click on the clickable title (the name, its star and the glyph): the file path menu, under the name (see
    /// <see cref="FilePathMenu"/>). The item the user chooses is copied (OSC 52, and the application clipboard) and the message says what was
    /// copied. Esc copies nothing. A path over <see cref="Osc52.MaxBytes"/> is not copied. A window hosted by a workspace has no title bar (see
    /// <see cref="CopyFilePath"/>).
    /// </summary>
    private void ShowFilePath() =>
        FilePathMenu.Show(Ui, _titleBar.ClickableBounds, _opened.Path, sequence => WriteRaw(sequence), (text, error) => ShowMessage(text, error));

    // The palette's Copy file path…: in a host's tab the host shows its menu for the shown document, else the window shows its own.
    private void CopyFilePath()
    {
        if (EditorHost is null) ShowFilePath();
        else (EditorHost as IEditorHostFilePath)?.ShowFilePathMenu();
    }

    // The title's clickable start: the file name, its unsaved star and the down-arrow glyph that says the name is a menu, as the title shows them
    // (cmdr.json* ▾). The [format], the mode and the schema after it are not clickable.
    private string NameText => $"{FileName}{(_controller.IsDirty ? "*" : string.Empty)} ▾";

    /// <summary>The search bar's row and the document area's height: the area gives the bar one row while it is open.</summary>
    void ISearchHost.ShowSearchBar(bool open)
    {
        _content.Y = (EditorHost is null ? 1 : 0) + (open ? 1 : 0);
        _content.Height = Dim.Fill(2);
        _search.Bar.Visible = open;
        SetNeedsLayout();
    }

    /// <summary>
    /// Shows or hides the text's search bar, on the row the tree's bar takes: the document area is one row shorter while it is open. The tree's
    /// search closes first, as the two bars are never open together.
    /// </summary>
    /// <param name="open">True to show the bar.</param>
    private void ShowTextSearchBar(bool open)
    {
        if (open)
        {
            _search.Close();
        }

        _content.Y = (EditorHost is null ? 1 : 0) + (open ? 1 : 0);
        _content.Height = Dim.Fill(2);
        _textSearch.Bar.Visible = open;
        SetNeedsLayout();
    }

    void ISearchHost.FocusTree() => _tree.SetFocus();

    void ISearchHost.ShowMessage(string text, bool error) => ShowMessage(text, error);

    /// <summary>
    /// The keys in text mode. F5 and Alt+E reparse (Alt+E also switches back to the tree when the text parses), Ctrl+S saves, Ctrl+Q quits (see
    /// <see cref="Quit"/>), Ctrl+O shows the host's file browser, and Ctrl+F, F3 and Shift+F3 open and move the text's search. Esc closes an open
    /// search and does nothing else. Every other key is the text view's: typing, its own undo and redo.
    /// </summary>
    private bool HandleTextKey(Key key)
    {
        SyncText();
        if (key == Key.F5 || key == Key.E.WithAlt)
        {
            ReparseText();
            return true;
        }

        if (key == Key.S.WithCtrl)
        {
            SaveFromText();
            return true;
        }

        if (key == Key.Q.WithCtrl)
        {
            Quit();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            BrowseFiles();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            _textSearch.Open(focusBar: true);
            return true;
        }

        if (key == Key.F3 || key == Key.F3.WithShift)
        {
            _textSearch.Find(next: key == Key.F3);
            return true;
        }

        if (key == Key.Esc)
        {
            _textSearch.HandleEscape();
            return true;
        }

        return base.OnKeyDown(key);
    }

    // ----- Schema problems -----

    /// <summary>
    /// The keys of the schema problems: F8 goes to the next problem after the cursor, Shift+F8 to the previous one before it (both wrap, with a
    /// message), and <c>!</c> lists every problem. Returns false for a key they do not bind. The tree's callers check that no field is open.
    /// </summary>
    private bool HandleProblemKey(Key key)
    {
        if (key == Key.F8)
        {
            GoToProblem(next: true);
        }
        else if (key == Key.F8.WithShift)
        {
            GoToProblem(next: false);
        }
        else if (IsPlain(key, '!'))
        {
            ShowProblems();
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Moves to the next problem after the cursor (or the previous one before it), in document order. Past the last one (or before the first)
    /// the search wraps and says so. A problem in a collapsed node expands the node's ancestors, as search does. With no problems, says so.
    /// </summary>
    /// <param name="next">True for the next problem, false for the previous one.</param>
    private void GoToProblem(bool next)
    {
        IReadOnlyList<Problem> all = CheckCurrent()?.All ?? [];
        if (all.Count == 0)
        {
            ShowMessage(NoProblems, error: false);
            return;
        }

        int cursor = _tree.CursorDocPart?.Start ?? _tree.CursorNode?.Start ?? 0;
        Problem? target;
        string? wrapped = null;
        if (next)
        {
            target = all.FirstOrDefault(problem => problem.Offset > cursor);
            if (target is null)
            {
                target = all[0];
                wrapped = WrappedToFirst;
            }
        }
        else
        {
            target = all.LastOrDefault(problem => problem.Offset < cursor);
            if (target is null)
            {
                target = all[^1];
                wrapped = WrappedToLast;
            }
        }

        RevealProblem(target);
        if (wrapped is not null)
        {
            ShowMessage(wrapped, error: false);
        }
    }

    /// <summary>The list of every problem, as <c>path  ✗ message</c> rows. Enter jumps to the chosen one, and Esc closes the list.</summary>
    private void ShowProblems()
    {
        IReadOnlyList<Problem> all = CheckCurrent()?.All ?? [];
        if (all.Count == 0)
        {
            ShowMessage(NoProblems, error: false);
            return;
        }

        var rows = all
            .Select(problem => $"{PathText.Format(_controller.Document, problem.Node, problem.Part)}  {ProblemMarks.MarkOf(problem.Severity)} {problem.Message}")
            .ToList();
        ProblemsDialog.Ask(Ui, this, "Problems", rows, chosen =>
        {
            if (!_sessionDisposed && chosen is { } index)
            {
                RevealProblem(all[index]);
            }
        });
    }

    /// <summary>Puts the cursor on a problem's part (or on its node, for a message about the node), with its ancestors expanded.</summary>
    private void RevealProblem(Problem problem) => _tree.RevealPart(problem.Node.Path, Math.Max(0, problem.PartIndex));

    /// <summary>
    /// The text of the problem the detail line shows for the focused node and part: the first problem on the focused part, else the first on the
    /// node. The count is how many other problems that choice stands for. Null when the node has none.
    /// </summary>
    private (string? Text, int More) ProblemFor(DocNode? node, DocPart? part)
    {
        if (node is null || CheckCurrent() is not { } problems)
        {
            return (null, 0);
        }

        IReadOnlyList<Problem> onNode = problems.On(node.Path);
        if (onNode.Count == 0)
        {
            return (null, 0);
        }

        List<Problem> onPart = part is null ? [] : onNode.Where(problem => ProblemMarks.Concerns(problem, part)).ToList();
        IReadOnlyList<Problem> chosen = onPart.Count > 0 ? onPart : onNode;
        Problem first = chosen[0];
        return ($"{ProblemMarks.MarkOf(first.Severity)} {first.Message}", chosen.Count - 1);
    }

    /// <summary>
    /// The problems of the document the controller holds now: null while the schema is None, else the marks of its diagnostics. The session
    /// returns the same validation for the same document instance, so this rebuilds the marks only when the document changed. It has no effect
    /// on the screen (the messages and hints follow in <see cref="SyncSchema"/>), so the views may call it while they draw. In text mode the
    /// text is not checked, and the marks of the last tree are returned (the tree is hidden then).
    /// </summary>
    private ProblemMarks? CheckCurrent()
    {
        if (_controller.Mode == EditMode.Text)
        {
            return _problems;
        }

        SchemaValidation validation = _schema.Update(_opened.Path, _controller.Document);
        if (!ReferenceEquals(validation, _validation))
        {
            _validation = validation;
            _problems = _schema.State == DocumentSchemaState.None ? null : ProblemMarks.Build(_controller.Document, validation);
        }

        return _problems;
    }

    /// <summary>
    /// Brings the schema's messages and the hints up to date with the current check, once per validation, and returns the title's fragment.
    /// Empty in text mode, where the text is not checked (the tree checks it again when it is shown).
    /// </summary>
    private string SyncSchema()
    {
        if (_controller.Mode == EditMode.Text)
        {
            return string.Empty;
        }

        CheckCurrent();
        if (!ReferenceEquals(_validation, _reported))
        {
            _reported = _validation;
            ShowSchemaMessages();
            ShowHints();
        }

        return RemoteFetching() ? FetchingTitle : _schema.Title;
    }

    /// <summary>
    /// Shows the schema's messages that were not shown before: a schema that failed or is not fetched, then the settings and reference problems.
    /// Each message is shown once, so a schema that stays broken does not repeat itself on every edit; a new one (another schema) is shown.
    /// </summary>
    private void ShowSchemaMessages()
    {
        var texts = new List<string>();
        if (_schema.SchemaUri is { } uri && _schema.SchemaMessage is { } message)
        {
            if (_schema.State == DocumentSchemaState.Failed)
            {
                texts.Add($"schema {uri.AbsoluteUri}: {message}");
            }
            else if (_schema.State == DocumentSchemaState.Unavailable)
            {
                // A host the user said no to is named instead of the schema; the schema's own line stays while another host may still be fetched.
                IReadOnlyList<string> denied = DeniedHosts();
                texts.AddRange(denied.Select(host => host + NotAllowedSuffix));
                if (denied.Count == 0 || denied.Count < RemoteHostCount())
                {
                    texts.Add($"schema {uri.AbsoluteUri} not checked: {message}");
                }
            }
        }

        texts.AddRange(_schema.Problems);
        string[] fresh = texts.Where(_announced.Add).ToArray();
        if (fresh.Length > 0)
        {
            ShowMessage(string.Join("; ", fresh), error: _schema.State == DocumentSchemaState.Failed);
        }
    }

    // ----- Schema picker (Ctrl+K) -----

    // The columns the picker's border, scroll bar and margin take: the catalog rows are cut to the rest of the screen's width.
    private const int PickerChromeColumns = 4;

    private const string PickerTitle = "Schema";
    private const string ReferenceTitle = "Schema reference";

    /// <summary>
    /// Ctrl+K in the tree: the schema picker for the file. Its rows are Automatic, None, Choose file…, the catalog entries, the recent schemas and
    /// URL…, and the file's current pick starts selected. A choice stores the pick (Automatic removes it) and records the schema as recent, and the
    /// session chooses the schema again at once. For a JSON document, a file or URL choice then asks whether the reference is written into the file,
    /// with No as the default: Yes writes it as one undoable edit and removes the pick, so that the file's own reference decides from then on.
    /// </summary>
    private void OpenSchemaPicker()
    {
        // A nested or embedded window's schema is the host's, forced: there is no picker to open.
        if (SchemaForced)
        {
            return;
        }

        // Ctrl+K is the retry of a fetch that failed: the failed documents are fetched again when the window is next idle.
        _remote?.ForgetFailures();
        string path = _opened.Path;
        CfgeditSettings settings = _schema.Settings;
        PickList list = SchemaPickRows.Build(
            _schema.Automatic(path, _controller.Document),
            settings.PickFor(path),
            _schema.CatalogEntries(path),
            settings.RecentSchemas,
            Math.Max(1, Ui.Screen.Width - PickerChromeColumns));
        SchemaPickDialog.Ask(Ui, this, PickerTitle, list.Rows, list.Initial, row => ChoosePickRow(row));
    }

    // The picker's choice: the row picked, or null when the picker was cancelled. The file dialog and the URL prompt are the picker's own (see ChooseSchemaFile).
    private void ChoosePickRow(PickRow? row)
    {
        if (_sessionDisposed || row is null)
        {
            return;
        }

        string? reference;
        switch (row.Kind)
        {
            case PickKind.Automatic:
                FinishSchemaChoice(null, removePick: true, offerReference: false);
                return;
            case PickKind.None:
                FinishSchemaChoice(null, removePick: false, offerReference: false);
                return;
            case PickKind.ChooseFile:
                // The file dialog is in the tab: the choice is stored when a file is chosen.
                ChooseSchemaFile(file =>
                {
                    if (!_sessionDisposed && file is not null)
                    {
                        FinishSchemaChoice(file, removePick: false, offerReference: true);
                    }
                });
                return;
            case PickKind.Url:
                // The prompt is in the tab: the choice is stored when it is answered.
                AskSchemaUrl(url =>
                {
                    if (!_sessionDisposed && url is not null)
                    {
                        FinishSchemaChoice(url, removePick: false, offerReference: true);
                    }
                });
                return;
            default:
                reference = row.Schema;
                break;
        }

        if (reference is not null)
        {
            FinishSchemaChoice(reference, removePick: false, offerReference: true);
        }
    }

    /// <summary>
    /// Stores a choice, asks about the reference when it applies, and shows what happened. <paramref name="schema"/> null is None (or Automatic with
    /// <paramref name="removePick"/>). The title and the marks follow the session's new choice.
    /// </summary>
    private void FinishSchemaChoice(string? schema, bool removePick, bool offerReference)
    {
        var notes = new List<string>();
        bool error = false;
        if (offerReference && schema is not null && _controller.File.Format is JsonFormat or YamlFormat or TomlFormat or XmlFormat)
        {
            string? text = ReferenceTextOf(schema);
            string? targetNamespace = text is not null && _controller.File.Format is XmlFormat ? PickedTargetNamespaceOf(schema) : null;
            EditOp? op = null;
            if (text is not null)
            {
                try
                {
                    op = SchemaReference.Write(_controller.Document, text, targetNamespace);
                }
                catch (CfgeditException ex)
                {
                    notes.Add("the reference is not written: " + ex.Message);
                    error = true;
                }
            }

            if (text is null)
            {
                notes.Add("the schema reference is not a usable path or URI, so it is not written");
                error = true;
            }
            else if (op is null && _controller.File.Format is JsonFormat && !error)
            {
                notes.Add("the document's root is not an object, so the reference is not written");
                error = true;
            }

            // A YAML scalar root takes no modeline: Write gives null and the question is not offered.
            else if (op is not null)
            {
                // The question is in the tab: the rest of the choice is done when it is answered.
                Confirm.Choose(Ui, this, ReferenceTitle, $"Write {ReferenceLine(text, targetNamespace)} into the file? Its reference then decides, and the pick is removed.", ["_No", "_Yes"], answer =>
                    CompleteSchemaChoice(schema, removePick, notes, error, answer == 1 ? op : null));
                return;
            }
        }

        CompleteSchemaChoice(schema, removePick, notes, error, null);
    }

    // The rest of a schema choice, once the reference question is answered: the reference is written when the user agreed (referenceOp is not null),
    // the pick is stored, and what happened is shown.
    private void CompleteSchemaChoice(string? schema, bool removePick, List<string> notes, bool error, EditOp? referenceOp)
    {
        if (_sessionDisposed)
        {
            return;
        }

        EditResult? edit = null;
        bool written = false;
        if (referenceOp is not null)
        {
            edit = _controller.Apply(referenceOp, out string? applyError);
            written = edit is not null;
            if (!written)
            {
                notes.Add("the reference is not written: " + applyError);
                error = true;
            }
        }

        string? settingsError = StoreSchemaChoice(schema, removePick || written);
        if (settingsError is not null)
        {
            notes.Add("not kept in the settings, for this session only: " + settingsError);
            error = true;
        }

        Refresh(edit?.Focus ?? _tree.CursorNode?.Path);
        string head = _schema.SchemaName is { } name ? $"schema: {name}" : NoSchemaMessage;
        if (written)
        {
            head += ", written as $schema";
        }

        notes.Insert(0, head);
        ShowMessage(string.Join("; ", notes), error);
    }

    /// <summary>
    /// Stores the pick (or removes it), records the schema as recent, and applies the settings to the session. When the settings file cannot be written
    /// the same change is made in memory, so the choice still applies to this session. Returns the message of the failed write, or null.
    /// </summary>
    private string? StoreSchemaChoice(string? schema, bool removePick)
    {
        string path = _opened.Path;
        CfgeditSettings current = _schema.Settings;
        string? error = removePick ? current.RemovePick(path) : current.SetPick(path, schema);
        if (error is null && schema is not null)
        {
            error = current.AddRecentSchema(schema);
        }

        CfgeditSettings next;
        if (error is null && current.FilePath is { } file)
        {
            next = CfgeditSettings.Load(file);
        }
        else
        {
            next = removePick ? current.WithoutPick(path) : current.WithPick(path, schema);
            if (schema is not null)
            {
                next = next.WithRecentSchema(schema);
            }
        }

        _schema.UseSettings(next);
        SettingsChanged?.Invoke(next);
        return error;
    }

    // The line the reference is written as in the document: the top-level member of JSON, the modeline of YAML, the #:schema line of TOML.
    private string ReferenceLine(string text, string? targetNamespace) => _controller.File.Format switch
    {
        YamlFormat => $"# yaml-language-server: $schema={text}",
        TomlFormat => $"#:schema {text}",
        XmlFormat when string.IsNullOrEmpty(targetNamespace) => $"xsi:noNamespaceSchemaLocation=\"{text}\"",
        XmlFormat => $"xsi:schemaLocation=\"{targetNamespace} {text}\"",
        _ => $"\"$schema\": \"{text}\"",
    };

    // The target namespace of a picked XSD: null for none, and when the schema is not an XSD for this document or does not load (the picker
    // already shows that failure on the title). The session loads it for this call only.
    private string? PickedTargetNamespaceOf(string schema)
    {
        try
        {
            return _schema.PickedSchemaTargetNamespace(SchemaReferences.ToUri(schema, _opened.Path), _controller.Document.Format);
        }
        catch (CfgeditException)
        {
            return null;
        }
    }

    // The text a document names the schema by, or null when the reference is not a usable path or URI.
    private string? ReferenceTextOf(string schema)
    {
        try
        {
            return SchemaReferences.ReferenceFor(schema, _opened.Path);
        }
        catch (CfgeditException)
        {
            return null;
        }
    }

    // The file dialog of Choose file…: the shared Open file dialog, filtered to the schema kind (.xsd for XML, else .json), started in the document's folder,
    // and hosted in the window's tab. The callback receives the full path chosen, or null when the dialog was cancelled.
    private void ChooseSchemaFile(Action<string?> done)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(_opened.Path)) ?? Path.GetFullPath(".");
        AllowedType schemaType = _controller.File.Format is XmlFormat ? new AllowedType("XSD schemas", ".xsd") : new AllowedType("JSON schemas", ".json");
        OpenFileDialog.Ask(Ui, this, [schemaType], folder, file => done(file is null ? null : Path.GetFullPath(file)));
    }

    // The URL… prompt, in the window's tab: the text is valid when it is a URI or a path (see SchemaReferences.ToUri). The callback receives the
    // reference, or null when cancelled.
    private void AskSchemaUrl(Action<string?> done)
    {
        string? reference = null;
        TextPromptDialog.Ask(Ui, this, "Schema URL", "URL", string.Empty, text =>
        {
            try
            {
                reference = SchemaPickRows.StoredText(SchemaReferences.ToUri(text.Trim(), _opened.Path));
                return null;
            }
            catch (CfgeditException ex)
            {
                return ex.Message;
            }
        }, accepted => done(accepted ? reference : null));
    }

    // ----- Text mode -----

    /// <summary>
    /// Alt+E in the tree, the table and an open field: the text of the document. An open field is committed first, and when the commit fails
    /// nothing happens. A table is left for the tree first, so the text opens at the cell's node.
    /// </summary>
    private void SwitchToText()
    {
        bool editing = InTable ? _tableView.IsEditing : _tree.IsEditing;
        if (editing && !CommitInline())
        {
            return;
        }

        if (InTable)
        {
            LeaveTable();
        }

        EnterTextMode();
    }

    /// <summary>The text of the document, with the cursor at the focused part's place in it.</summary>
    private void EnterTextMode()
    {
        int offset = _tree.CursorDocPart?.Start ?? _tree.CursorNode?.Start ?? 0;
        _controller.EnterText(offset);
        ShowText(_controller.CursorOffset);
    }

    /// <summary>
    /// Shows the text in the text view, with the caret at an offset. The view's line break is the file's, so Enter and a paste write
    /// the same line breaks as the file has. The syntax highlighting is the one of the file's format.
    /// </summary>
    private void ShowText(int offset, bool focus = true)
    {
        _search.Close();
        SourceText text = _controller.Text!;
        _showingText = true;
        try
        {
            _textView.LineBreak = _controller.Newline;
            _textView.LoadText(text.Text);
            _textView.ConfigureHighlighting(_controller.File.Format.Name, text.Text);
            MoveTextCursor(offset);
        }
        finally
        {
            _showingText = false;
        }

        _tree.Visible = false;
        _textView.Visible = true;
        if (focus) _textView.SetFocus();
        UpdateTitle();
        ShowHints();
    }

    /// <summary>Shows the tree, with the focus on a node (or the document when null), and the document as it is.</summary>
    private void ShowTree(NodePath? focus)
    {
        _textSearch.Close();
        _textView.Visible = false;
        _tree.Visible = true;
        _tree.SetDocument(_controller.Document, focus);
        _search.OnDocumentChanged();
        _tree.SetFocus();
        UpdateTitle();
        ShowHints();
    }

    /// <summary>Shows whichever mode the controller is in: the tree with its focus, or the text.</summary>
    private void ShowMode(NodePath? focus)
    {
        if (InTable)
        {
            // A save or a reload keeps the table, which is rebuilt from the document (it may stop applying, and then the tree shows).
            RefreshTable(focus);
            return;
        }

        if (_controller.Mode == EditMode.Tree)
        {
            ShowTree(focus);
            return;
        }

        ShowText(_controller.CursorOffset);
    }

    /// <summary>Takes the view's text and caret into the controller.</summary>
    private void SyncText()
    {
        if (_controller.Mode != EditMode.Text)
        {
            return;
        }

        _controller.SetText(_textView.Text, _textView.CaretOffset);
    }

    /// <summary>Moves the text view's caret to an offset in the text, clamped to the text.</summary>
    private void MoveTextCursor(int offset)
    {
        _textView.CaretOffset = Math.Clamp(offset, 0, _textView.Text.Length);
    }

    /// <summary>The offset in the text of a parse error's line and column, or the end of the text when the position is past it.</summary>
    private int ErrorOffset(CfgeditException error)
    {
        SourceText text = _controller.Text!;
        if (error.Line is not int line)
        {
            return 0;
        }

        try
        {
            return text.GetOffset(new LinePosition(line, error.Column ?? 1));
        }
        catch (ArgumentOutOfRangeException)
        {
            return text.Text.Length;
        }
    }

    /// <summary>
    /// F5 and Alt+E: parses the text. A text that parses shows the tree, with the focus on the node under the cursor. One that does not
    /// stays in text mode, with the cursor at the error and its message on the message line.
    /// </summary>
    private void ReparseText()
    {
        NodePath? focus = _controller.Reparse(out CfgeditException? error);
        if (error is null)
        {
            ShowTree(focus);
            return;
        }

        MoveTextCursor(ErrorOffset(error));
        ShowMessage(EditController.Describe(error), error: true);
    }

    /// <summary>
    /// Ctrl+S in text mode: the save flow of the text. The text parses, or the user agrees to save it as it is, which is then asked for
    /// with the error in the question.
    /// </summary>
    private void SaveFromText(Action<bool>? done = null)
    {
        InFlow<SaveResult>(
            finished => _controller.TextSaveFlowThen(AskExternalChange, ConfirmReload, AskUnparsedSave, finished),
            result =>
            {
                if (!_sessionDisposed)
                {
                    ShowSaveResult(result);
                    SyncMode();
                }

                done?.Invoke(result.Outcome == SaveOutcome.Saved);
            });
    }

    /// <summary>
    /// Shows the mode the controller is in when the window shows the other one. A flow can parse the text (which switches to the tree) and
    /// then be cancelled, so the window checks after each flow.
    /// </summary>
    private void SyncMode()
    {
        if (_textView.Visible != (_controller.Mode == EditMode.Text))
        {
            ShowMode(null);
        }
    }

    /// <summary>The question for text that does not parse. The cursor goes to the error, and Save is the default.</summary>
    private void AskUnparsedSave(CfgeditException error, Action<bool> answered)
    {
        string description = EditController.Describe(error);
        MoveTextCursor(ErrorOffset(error));
        ShowMessage(description, error: true);
        Confirm.Choose(Ui, this, "Save", Confirm.FileQuestion(_opened.Path, "Save anyway?", description), ["Cancel", "Save"], choice => answered(choice == 1));
    }

    private static bool IsPlain(Key key, char ch) => !key.IsCtrl && !key.IsAlt && key.AsRune.Value == ch;

    private static bool IsEditableTarget(DocNode node, DocPart part) => EditRules.KindOf(node, part) != EditorKind.None;

    private IApplication Ui => App ?? throw new InvalidOperationException("The window is not running in an application.");

    private string FileName => Path.GetFileName(_opened.Path);

    private void ShowDetail()
    {
        DocNode? node = _tree.CursorNode;
        DocPart? part = _tree.CursorDocPart;
        (string? problem, int more) = ProblemFor(node, part);
        string? description = problem is null && node is not null ? DescriptionOf(node, part) : null;
        _detail.Show(_tree.Document, node, part, problem, more, description);
    }

    /// <summary>
    /// The description of a focused part for the detail line and the help: the value's own description when the value is an allowed value that has
    /// one (see <see cref="ValueChoiceOf"/>), else the schema's help of the place (an XML attribute's own, for its name or value). Null when the
    /// schema says nothing.
    /// </summary>
    private string? DescriptionOf(DocNode node, DocPart? part) =>
        ValueChoiceOf(node, part)?.Description ?? HelpOfPart(node.Path, part)?.Description;

    /// <summary>
    /// The allowed value that a focused part's value is, when the schema describes that value: the value of a scalar, or an XML attribute's or
    /// text's value with an XSD enumeration. Null for any other part, when the value is none of the allowed values, or when that value has no
    /// description.
    /// </summary>
    private ValueChoice? ValueChoiceOf(DocNode? node, DocPart? part) =>
        node is not null && part is not null ? ValueRows.Described(ScalarChoicesOf(node, part), ChoiceKindOf(node, part), part.Value) : null;

    // ----- Editing -----

    /// <summary>
    /// Enter, F2 or Ctrl+Enter on the cursor's part. A boolean flips. A null says to use the type key. Otherwise the part opens the
    /// inline field, or the multi-line editor when the value needs it, or Ctrl+Enter, which always uses the multi-line editor when the
    /// value fits it. A part with no editor shows why.
    /// </summary>
    private void BeginEdit(bool multiline)
    {
        DocNode? node = _tree.CursorNode;
        DocPart? part = _tree.CursorDocPart;
        if (node is null || part is null)
        {
            return;
        }

        // A scalar the schema allows values for opens the choice list (Enter and F2 only; Ctrl+Enter still opens the multi-line editor).
        if (!multiline && EditRules.KindOf(node, part) is not EditorKind.None && ScalarChoicesOf(node, part) is { Count: > 0 } choices)
        {
            ChooseValue(node, part, choices, choice => CommitTreeChoice(node, part, choice), () => OpenEditorFor(node, part, multiline: false));
            return;
        }

        OpenEditorFor(node, part, multiline);
    }

    /// <summary>The editor a part takes as it always did: the type menu, the multi-line editor, or the inline field.</summary>
    private void OpenEditorFor(DocNode node, DocPart part, bool multiline)
    {
        switch (EditRules.KindOf(node, part))
        {
            case EditorKind.Type:
                ChangeTypeOf(node);
                break;
            case EditorKind.None:
                ShowMessage(EditRules.RefusalOf(part), error: false);
                break;
            case EditorKind.Multiline:
                OpenMultiline(node, part, part.Value);
                break;
            case EditorKind.Inline when multiline && EditRules.CanEditMultiline(part.Value):
                OpenMultiline(node, part, part.Value);
                break;
            case EditorKind.Inline:
                OpenInline(part.Value);
                break;
        }
    }

    private void OpenInline(string text)
    {
        CancelLiveCheck();
        if (InTable)
        {
            _tableView.OpenEditor(text, HandleFieldKey);
            ShowHints();
            return;
        }

        _search.Close();
        _tree.OpenEditor(text, HandleFieldKey);
        ShowHints();
    }

    /// <summary>The keys of the open field. Returns false for a key the field edits as text.</summary>
    private bool HandleFieldKey(Key key)
    {
        ClearMessage();
        if (key == Key.Enter)
        {
            CommitInline();
            return true;
        }

        // Alt+E is the text switch. The field would take it as its own (end of the line), so the switch is made here, and it commits the field first.
        if (key == Key.E.WithAlt)
        {
            SwitchToText();
            return true;
        }

        // Ctrl+K is the schema picker's key, and the field would take it as its own (kill to the end of the line). In a field it does nothing.
        if (key == Key.K.WithCtrl)
        {
            return true;
        }

        if (key == Key.Esc)
        {
            CloseInline();
            return true;
        }

        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            // The table has no next editable part: Tab does nothing there, and is not typed into the field.
            if (!InTable)
            {
                MoveEditable(key == Key.Tab ? 1 : -1);
            }

            return true;
        }

        if (key == Key.F4 || key == Key.Enter.WithCtrl)
        {
            EditMultilineFromField();
            return true;
        }

        if (key == Key.Space.WithCtrl)
        {
            SuggestForField();
            return true;
        }

        // The key is typed into the field after this returns, so the check runs on the text with it (see ScheduleLiveCheck).
        ScheduleLiveCheck();
        return false;
    }

    /// <summary>
    /// Commits the open field to the cursor's part. Returns true when the field closed. An error keeps the field open with the text as
    /// typed, and shows the error on the detail line.
    /// </summary>
    private bool CommitInline()
    {
        if (InTable)
        {
            return CommitTableInline();
        }

        DocNode node = _tree.CursorNode!;
        DocPart part = _tree.CursorDocPart!;
        string? error = SetValue(node.Path, part, _tree.EditorText!, out NodePath? focus);
        if (error is not null)
        {
            ShowMessage(error, error: true);
            return false;
        }

        CloseInline();
        if (focus is not null)
        {
            Refresh(focus);
        }

        return true;
    }

    private void CloseInline()
    {
        CancelLiveCheck();
        if (InTable)
        {
            _tableView.CloseEditor();
        }
        else
        {
            _tree.CloseEditor();
        }

        ShowHints();
    }

    /// <summary>F4 or Ctrl+Enter in the field: the text as typed goes to the multi-line editor. A cancel brings the field back with that text.</summary>
    private void EditMultilineFromField()
    {
        if (InTable)
        {
            int row = _tableView.CursorRow;
            int column = _tableView.CursorColumn;
            string tableText = _tableView.EditorText!;
            CloseInline();
            OpenTableMultiline(row, column, tableText, committed =>
            {
                if (!committed && !_sessionDisposed)
                {
                    OpenInline(tableText);
                }
            });

            return;
        }

        DocNode node = _tree.CursorNode!;
        DocPart part = _tree.CursorDocPart!;
        string text = _tree.EditorText!;
        CloseInline();
        OpenMultiline(node, part, text, committed =>
        {
            if (!committed && !_sessionDisposed)
            {
                OpenInline(text);
            }
        });
    }

    /// <summary>
    /// Shows the multi-line editor for a part, in the tab. <paramref name="done"/> (when given) receives true when it committed (or found nothing to
    /// change), and false when it was cancelled.
    /// </summary>
    private void OpenMultiline(DocNode node, DocPart part, string text, Action<bool>? done = null)
    {
        _search.Close();
        string title = $"Edit {PathText.KindName(node, part)} {PathText.Format(_controller.Document, node, part)}";
        MultilineEditor.Ask(Ui, this, title, text, value =>
        {
            string? error = SetValue(node.Path, part, value, out NodePath? focus);
            if (error is null && focus is not null)
            {
                Refresh(focus);
            }

            return error;
        }, committed => done?.Invoke(committed));
    }

    /// <summary>
    /// Moves the cursor to the next (or previous) part that has an editor, in visible-row order. When a field is open it is committed
    /// first, and an error keeps the cursor where it is. The next part opens its inline field or multi-line editor, when it has one.
    /// </summary>
    private void MoveEditable(int direction)
    {
        bool editing = _tree.IsEditing;
        if (editing && !CommitInline())
        {
            return;
        }

        TreeView.PartPosition? next = _tree.FindPart(direction, IsEditableTarget);
        if (next is null || !_tree.MoveCursorTo(next.Path, next.IsEnd, next.Part))
        {
            return;
        }

        if (editing && _tree.CursorNode is { } node && _tree.CursorDocPart is { } part
            && EditRules.KindOf(node, part) is EditorKind.Inline or EditorKind.Multiline)
        {
            BeginEdit(multiline: false);
        }
    }

    /// <summary>
    /// Sets a part to a text, as one edit. Returns the error to show, or null. <paramref name="focus"/> is the node to focus after the edit,
    /// or null when the text was unchanged and no edit was made.
    /// </summary>
    private string? SetValue(NodePath node, DocPart part, string text, out NodePath? focus)
    {
        focus = null;
        if (text == part.Value)
        {
            return null;
        }

        EditResult? result = _controller.Apply(new SetPart(node, part.Kind, part.AttributeIndex, text), out string? error);
        if (result is null)
        {
            return error ?? "the value cannot be changed";
        }

        focus = result.Focus ?? node;
        if (part.Kind == PartKind.Value && focus is not null)
        {
            WarnIfLoadersMayDiffer(focus);
        }

        return null;
    }

    /// <summary>
    /// After a .env value is written: a note when it is written in double quotes and holds <c>$</c> or <c>\</c>, as loaders may expand or
    /// escape those differently. The style is read from the entry as it was written, so the note is about what the file says.
    /// </summary>
    private void WarnIfLoadersMayDiffer(NodePath entry)
    {
        if (_controller.Document.Syntax is not EnvDocument syntax || _controller.Document.Resolve(entry) is not { Kind: NodeKind.EnvEntry } node)
        {
            return;
        }

        EnvEntry? written = syntax.Items.OfType<EnvEntry>().FirstOrDefault(item => item.Start == node.Start);
        if (written is not null && EnvEncoder.NeedsLoaderWarning(written.Value, written.Quote))
        {
            ShowMessage("note: loaders may expand $ or read \\ differently in double quotes", error: false);
        }
    }

    private void ApplyAndShow(EditOp op, NodePath fallback)
    {
        EditResult? result = _controller.Apply(op, out string? error);
        if (result is null)
        {
            ShowMessage(error ?? "the edit cannot be applied", error: true);
            return;
        }

        Refresh(result.Focus ?? fallback);
    }

    // ----- Structure keys -----

    /// <summary>
    /// The structure keys of the tree: add (a, i, A, I, +), delete (Delete), move (Alt+Up/Down, K, J, Alt+Left/Right), change the type (t),
    /// and duplicate (d). Alt+Shift+Up and Alt+Shift+Down nest the node into the container beside it, or out of its parent (see
    /// <see cref="NestFocused"/>). Returns false for a key they do not bind, Ctrl+D among them. They apply only while no field is open.
    /// </summary>
    private bool HandleStructureKey(Key key)
    {
        if (IsPlain(key, 'a'))
        {
            AddSibling(after: true);
        }
        else if (IsPlain(key, 'i'))
        {
            AddSibling(after: false);
        }
        else if (IsPlain(key, 'A'))
        {
            AddChild(first: false);
        }
        else if (IsPlain(key, 'I'))
        {
            AddChild(first: true);
        }
        else if (IsPlain(key, '+'))
        {
            AddAttribute();
        }
        else if (key == Key.Delete)
        {
            DeleteFocused();
        }
        else if (IsPlain(key, 'd'))
        {
            DuplicateFocused();
        }
        else if (key == Key.CursorUp.WithAlt.WithShift)
        {
            NestFocused(-1);
        }
        else if (key == Key.CursorDown.WithAlt.WithShift)
        {
            NestFocused(1);
        }
        else if (key == Key.CursorUp.WithAlt || IsPlain(key, 'K'))
        {
            MoveNodeBy(-1);
        }
        else if (key == Key.CursorDown.WithAlt || IsPlain(key, 'J'))
        {
            MoveNodeBy(1);
        }
        else if (key == Key.CursorLeft.WithAlt)
        {
            MoveAttributeBy(-1);
        }
        else if (key == Key.CursorRight.WithAlt)
        {
            MoveAttributeBy(1);
        }
        else if (IsPlain(key, 't'))
        {
            ChangeType();
        }
        else
        {
            return false;
        }

        return true;
    }

    /// <summary>Gets the node and part under the cursor. Returns false, with nothing set, when the tree shows nothing.</summary>
    private bool TryCursor(out DocNode node, out DocPart part)
    {
        DocNode? cursorNode = _tree.CursorNode;
        DocPart? cursorPart = _tree.CursorDocPart;
        if (cursorNode is null || cursorPart is null)
        {
            node = null!;
            part = null!;
            return false;
        }

        node = cursorNode;
        part = cursorPart;
        return true;
    }

    private static bool IsAttributePart(DocPart part) => part.Kind is PartKind.AttributeName or PartKind.AttributeValue;

    private static int AttributeCount(DocNode element) => element.Parts.Count(part => part.Kind == PartKind.AttributeName);

    private string Describe(DocNode node, DocPart part) => PathText.Format(_controller.Document, node, part);

    /// <summary>
    /// a and i: a sibling after (a) or before (i) the cursor's node. On an attribute part, an attribute after or before that attribute. On
    /// a JSON container's summary, a child at the end (a) or the start (i) of the container. The JSON root marker (<c>$</c>) adds beside the
    /// root value, in the document. A new element, container item or scalar item copies its sibling's shape with no dialog. Anything
    /// else asks for its kind.
    /// </summary>
    private void AddSibling(bool after)
    {
        if (!TryCursor(out DocNode node, out DocPart part))
        {
            return;
        }

        if (IsAttributePart(part))
        {
            AddAttributeAt(node, part.AttributeIndex + (after ? 1 : 0));
            return;
        }

        if (part.Kind == PartKind.Summary)
        {
            AddInto(node, part, first: !after);
            return;
        }

        DocNode? parent = node.Parent;
        if (parent is null)
        {
            ShowMessage("the root has no siblings", error: false);
            return;
        }

        int index = after ? _controller.Document.InsertionIndexAfter(node.Path) : _controller.Document.InsertionIndexBefore(node.Path);
        string title = (after ? "Add after " : "Add before ") + Describe(node, part);
        if (AddWithSchema(parent, index, title))
        {
            return;
        }

        if (IsShapeSource(node, parent))
        {
            AddShaped(node, parent, index);
            return;
        }

        AskAdd(parent, index, title);
    }

    /// <summary>
    /// A and I: a child at the end (A) or the start (I) of the cursor's XML element or JSON object or array, from any part of it. Attributes
    /// are added with +. Any other node says that it has no children.
    /// </summary>
    private void AddChild(bool first)
    {
        if (!TryCursor(out DocNode node, out DocPart part))
        {
            return;
        }

        if (node.Kind is NodeKind.XmlElement or NodeKind.JsonObject or NodeKind.JsonArray or NodeKind.TomlTable or NodeKind.TomlArray
            or NodeKind.YamlMapping or NodeKind.YamlSequence)
        {
            AddInto(node, part, first);
            return;
        }

        ShowMessage("this node has no children", error: false);
    }

    /// <summary>Asks for a child of a container, at its start or its end, and inserts it. The dialog's title names the container.</summary>
    private void AddInto(DocNode container, DocPart part, bool first)
    {
        int index = first ? 0 : container.Children.Count;
        string title = "Add to " + Describe(container, part);
        if (AddWithSchema(container, index, title))
        {
            return;
        }

        AskAdd(container, index, title);
    }

    // ----- Schema-aware adds (S3) -----

    /// <summary>The number of JSON kinds, which a restriction of the items' kinds is measured against.</summary>
    private static readonly int JsonKindCount = Enum.GetValues<JsonValueKind>().Length;

    /// <summary>
    /// The schema guide of the root that holds a place, and the place's pointer below that root: null in text mode, when the schema is not Ready,
    /// when no root holds the path, or when the path is not a place of the instance. A YAML stream has a guide per document; a JSON or TOML
    /// document has one root. The guide is made from the document as it is now (the check runs first, so a schema that changed is the one used).
    /// </summary>
    /// <param name="path">The path of the node the place is.</param>
    private (SchemaGuide Guide, string Pointer)? GuideAt(NodePath path)
    {
        if (_controller.Mode == EditMode.Text)
        {
            return null;
        }

        CheckCurrent();
        if (_schema.GuideFor(_controller.Document, path) is not { } found)
        {
            return null;
        }

        return SchemaPointers.Of(path, found.RootPath) is { } pointer ? (found.Guide, pointer) : null;
    }

    /// <summary>
    /// Adds a member of an object, or an item of an array, from the schema, when the schema says something about it: the property list for an
    /// object, the variants or the restricted kinds for an array. Returns false when the add is to go on as it always did (no schema, no
    /// suggestions, an array whose items are not restricted, or a parent that is not JSON).
    /// </summary>
    private bool AddWithSchema(DocNode parent, int index, string title)
    {
        if (_controller.Document.Format is XmlFormat)
        {
            return AddElementWithSchema(parent, index, title);
        }

        if (GuideAt(parent.Path) is not { } at)
        {
            return false;
        }

        SchemaGuide guide = at.Guide;
        string pointer = at.Pointer;
        ChildSuggestions children = guide.Children(pointer);
        if (parent.Kind is NodeKind.JsonObject or NodeKind.TomlTable or NodeKind.YamlMapping)
        {
            return AddMemberWithSchema(guide, parent, pointer, children, index, title);
        }

        if ((parent.Kind is NodeKind.JsonArray or NodeKind.TomlArray or NodeKind.YamlSequence) && ItemIsRestricted(children))
        {
            AddItemWithSchema(guide, parent, pointer, children, index, title);
            return true;
        }

        return false;
    }

    /// <summary>
    /// An XML element's add with an XSD: the elements the schema allows at the position (required marked <c>*</c>), then <c>Other element…</c>,
    /// <c>Text…</c> (for an element parent) and <c>Comment…</c>. An element is inserted with its skeleton as one undo step; a wildcard, and the
    /// other rows, open the Add dialog with that kind selected. Returns false when there is no XSD guide, so the add goes on as it always did.
    /// </summary>
    private bool AddElementWithSchema(DocNode parent, int index, string title)
    {
        if (parent.Kind is not (NodeKind.XmlElement or NodeKind.Document) || XmlGuideNow() is not { } guide)
        {
            return false;
        }

        bool element = parent.Kind == NodeKind.XmlElement;
        IReadOnlyList<XmlElementSuggestion> suggestions = guide.Elements(parent.Path, index);
        IReadOnlyList<ListRow> rows = SuggestionRows.Elements(suggestions, element);

        // The list is in the window's tab: the choice is made when the list is answered.
        ListRowsDialog.Ask(Ui, this, PathText.Format(_controller.Document, parent, null), rows, 0, picked =>
        {
            if (_sessionDisposed || picked is not int chosen)
            {
                return;
            }

            if (chosen < suggestions.Count)
            {
                XmlElementSuggestion suggestion = suggestions[chosen];
                XmlSkeleton? skeleton = suggestion.Wildcard ? null : guide.Skeleton(parent.Path, suggestion);
                if (skeleton is null)
                {
                    AskAdd(parent, index, title, AddKind.XmlElement);
                }
                else
                {
                    InsertXmlSkeleton(parent, index, skeleton);
                }

                return;
            }

            AddKind kind = SuggestionRows.ElementExtras(element)[chosen - suggestions.Count] switch
            {
                SuggestionRows.TextRow => AddKind.XmlText,
                SuggestionRows.CommentRow => AddKind.XmlComment,
                _ => AddKind.XmlElement,
            };
            AskAdd(parent, index, title, kind);
        });
        return true;
    }

    /// <summary>Inserts an XML skeleton at an index of a parent as one undo step, and puts the cursor on the new element's first value.</summary>
    private void InsertXmlSkeleton(DocNode parent, int index, XmlSkeleton skeleton)
    {
        SkeletonEdit built;
        try
        {
            built = XmlSkeletonInsert.Build(_controller.Document, parent.Path, index, skeleton);
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (_controller.Apply(built.Edit, out string? error) is null)
        {
            ShowMessage(error ?? "the node cannot be added", error: true);
            return;
        }

        Refresh(built.Node);
        FocusNew(built.Node, fromSkeleton: true);
    }

    // An item is restricted when the schema lists variants or allows fewer kinds than JSON has.
    private bool ItemIsRestricted(ChildSuggestions children) =>
        children.Variants.Count > 0 || (children.Item is { } item && item.Kinds.Distinct().Count() < JsonKindCount);

    /// <summary>The property list of an object: a property is added from its help, and Other key… asks for a plain key.</summary>
    private bool AddMemberWithSchema(SchemaGuide guide, DocNode parent, string pointer, ChildSuggestions children, int index, string title)
    {
        if (children.Suggestions.Count == 0)
        {
            if (children.OtherNames)
            {
                return false;
            }

            ShowMessage("the schema allows no more keys here", error: false);
            return true;
        }

        IReadOnlyList<ListRow> rows = SuggestionRows.Properties(children);

        // The property list is in the window's tab: the add goes on when it is answered.
        ListRowsDialog.Ask(Ui, this, PathText.Format(_controller.Document, parent, null), rows, 0, picked =>
        {
            if (_sessionDisposed || picked is not int chosen)
            {
                return;
            }

            if (chosen == children.Suggestions.Count)
            {
                AskAdd(parent, index, title);
                return;
            }

            Cfgedit.Core.Schema.Suggestion suggestion = children.Suggestions[chosen];
            AddFromHelp(guide, parent, index, pointer + "/" + SchemaPointers.Escape(suggestion.Name), suggestion.Name, suggestion.Help, title);
        });
        return true;
    }

    /// <summary>
    /// The variant list of an array, then the chosen variant's skeleton inserted at once (the cursor on its summary). Without variants, the
    /// item's own kinds decide as for a member: one kind inserts at once, several ask with the kinds limited.
    /// </summary>
    private void AddItemWithSchema(SchemaGuide guide, DocNode parent, string pointer, ChildSuggestions children, int index, string title)
    {
        string itemPointer = pointer + "/" + parent.Children.Count(child => !IsCommentNode(child)).ToString(CultureInfo.InvariantCulture);
        if (children.Variants.Count > 0)
        {
            IReadOnlyList<ListRow> rows = SuggestionRows.Variants(children);

            // The variant list is in the window's tab: the variant is inserted when it is answered.
            ListRowsDialog.Ask(Ui, this, PathText.Format(_controller.Document, parent, null), rows, 0, picked =>
            {
                if (_sessionDisposed || picked is not int chosen)
                {
                    return;
                }

                SchemaHelp variantHelp = children.Variants[chosen].Help;
                NewValue? variant = guide.Skeleton(itemPointer, variantHelp);
                if (variant is null)
                {
                    ShowMessage("the schema gives no value for that variant", error: true);
                    return;
                }

                InsertSkeleton(parent, index, null, variant, new SkeletonSource(guide, itemPointer, variantHelp));
            });
            return;
        }

        if (children.Item is { } item)
        {
            AddFromHelp(guide, parent, index, itemPointer, null, item, title);
        }
    }

    /// <summary>
    /// Adds the value a help describes at an index: at once when the help allows one kind (the skeleton, for a scalar the editor opens on it),
    /// else the Add dialog with the allowed kinds and the skeleton's kind chosen. A help with no allowed kind, or no skeleton, asks as the plain
    /// add does.
    /// </summary>
    private void AddFromHelp(SchemaGuide guide, DocNode parent, int index, string pointer, string? key, SchemaHelp help, string title)
    {
        NewValue? skeleton = guide.Skeleton(pointer, help);
        var source = new SkeletonSource(guide, pointer, help);

        // TOML has no null: a place that allows only null has nothing to add.
        if (skeleton is { Kind: JsonValueKind.Null } && _controller.Document.Format is TomlFormat)
        {
            ShowMessage(FormatSkeletons.TomlNoNull, error: false);
            return;
        }

        if (skeleton is not null && HasOneKind(help.Kinds))
        {
            InsertSkeleton(parent, index, key, skeleton, source);
            return;
        }

        AskSkeletonAdd(parent, index, key, help, skeleton, source, title);
    }

    // One kind to insert at once. True and false count as one (a boolean is one kind: its skeleton is false). Null does not count beside
    // another kind: a [X, null] place is one kind, and its skeleton is X's empty value (null only when its default is null, which the skeleton
    // keeps). Null alone is one kind.
    private static bool HasOneKind(IEnumerable<JsonValueKind> kinds)
    {
        List<JsonValueKind> list = kinds.ToList();
        int others = list
            .Where(kind => kind != JsonValueKind.Null)
            .Select(kind => kind is JsonValueKind.True or JsonValueKind.False ? JsonValueKind.True : kind)
            .Distinct()
            .Count();
        return others == 1 || (others == 0 && list.Contains(JsonValueKind.Null));
    }

    /// <summary>
    /// The Add dialog with the kinds limited to the allowed JSON kinds (in the dialog's order), the key filled in and the skeleton's kind chosen.
    /// The chosen kind is the skeleton's when it matches, and the skeleton is inserted; another kind gets its empty value.
    /// </summary>
    private void AskSkeletonAdd(DocNode parent, int index, string? key, SchemaHelp help, NewValue? skeleton, SkeletonSource source, string title)
    {
        ConfigDocument document = _controller.Document;
        IReadOnlyList<AddKind> allowed = FormatKinds.AllowedAdd(document, AddKinds.For(document, parent), help);
        if (allowed.Count == 0)
        {
            AskAdd(parent, index, title);
            return;
        }

        // The kind the skeleton inserts, for the starting kind and for the add that inserts it. A YAML or TOML skeleton is planned first (its
        // kind is its node's), so the dialog and the insert agree.
        AddKind? skeletonKind = SkeletonKindOf(document, parent, key, skeleton, source);
        AddKind? initial = skeletonKind is { } start && allowed.Contains(start) ? start : null;
        NodePath? added = null;
        bool fromSkeleton = false;
        string? note = null;
        AddDialog.Ask(Ui, this, title, allowed, parent, request =>
        {
            if (skeleton is { } value && skeletonKind is { } kind && request.Kind == kind)
            {
                string? skeletonError = ApplySkeleton(parent, index, request.Name, value, source, out NodePath node, out string? skipped);
                if (skeletonError is null)
                {
                    added = node;
                    fromSkeleton = true;
                    note = skipped;
                }

                return skeletonError;
            }

            if (_controller.Apply(AddKinds.Build(parent, index, request), out string? error) is not { } result)
            {
                return error ?? "the node cannot be added";
            }

            added = result.Focus;
            return null;
        }, answered =>
        {
            if (_sessionDisposed || !answered || added is null)
            {
                return;
            }

            Refresh(added);
            FocusNew(added, fromSkeleton);
            if (note is not null)
            {
                ShowMessage(note, error: false);
            }
        }, name: key, initial: initial);
    }

    /// <summary>Inserts a skeleton at once, and puts the cursor on it: the editor on a scalar, the summary on a container.</summary>
    private void InsertSkeleton(DocNode parent, int index, string? key, NewValue skeleton, SkeletonSource source)
    {
        string? error = ApplySkeleton(parent, index, key, skeleton, source, out NodePath node, out string? note);
        if (error is not null)
        {
            ShowMessage(error, error: true);
            return;
        }

        Refresh(node);
        FocusNew(node, fromSkeleton: true);
        if (note is not null)
        {
            ShowMessage(note, error: false);
        }
    }

    /// <summary>
    /// Applies the skeleton as one undo step. The key is the member's name in an object (a table or a mapping) and is not used in an array or a
    /// sequence. A YAML or TOML skeleton is written as that format's nodes; a TOML null that is left out gives <paramref name="skipped"/>.
    /// Returns the error to show, or null, with the inserted node's path.
    /// </summary>
    private string? ApplySkeleton(DocNode parent, int index, string? key, NewValue skeleton, SkeletonSource source, out NodePath node, out string? skipped)
    {
        node = parent.Path;
        skipped = null;
        ConfigDocument document = _controller.Document;
        if (document.Format is JsonFormat)
        {
            SkeletonEdit? built = SkeletonInsert.Build(document, parent.Path, index, parent.Kind == NodeKind.JsonObject ? key : null, skeleton);
            if (built is null)
            {
                return "the schema's value cannot be written";
            }

            if (_controller.Apply(built.Edit, out string? error) is null)
            {
                return error ?? "the node cannot be added";
            }

            node = built.Node;
            return null;
        }

        var notes = new List<string>();
        SkeletonNode? tree = TreeOf(document, parent, key, skeleton, source, notes);
        if (tree is null)
        {
            return notes.FirstOrDefault() ?? "the schema's value cannot be written";
        }

        SkeletonEdit planned = SkeletonInsert.BuildFormat(document, parent.Path, index, tree);
        if (_controller.Apply(planned.Edit, out string? failure) is null)
        {
            return failure ?? "the node cannot be added";
        }

        node = planned.Node;
        skipped = notes.FirstOrDefault();
        return null;
    }

    /// <summary>
    /// The YAML or TOML tree of a skeleton, under a key the parent takes (null in a sequence, an array or an item). Null when the value cannot be
    /// written; the TOML null notes go to <paramref name="notes"/>. Null for JSON, which has its own skeleton.
    /// </summary>
    private static SkeletonNode? TreeOf(ConfigDocument document, DocNode parent, string? key, NewValue skeleton, SkeletonSource source, List<string> notes)
    {
        string? memberKey = parent.Kind is NodeKind.JsonObject or NodeKind.TomlTable or NodeKind.YamlMapping ? key : null;
        return document.Format switch
        {
            YamlFormat => FormatSkeletons.Yaml(skeleton, memberKey),
            TomlFormat => FormatSkeletons.Toml(source, skeleton, memberKey, notes),
            _ => null,
        };
    }

    // The add kind a skeleton inserts, planned without a key (the kind does not depend on it): a JSON skeleton's own kind, or a YAML or TOML tree's.
    private static AddKind? SkeletonKindOf(ConfigDocument document, DocNode parent, string? key, NewValue? skeleton, SkeletonSource source)
    {
        if (skeleton is null)
        {
            return null;
        }

        if (document.Format is JsonFormat)
        {
            return AddKinds.AddKindOf(skeleton.Kind);
        }

        var notes = new List<string>();
        return TreeOf(document, parent, key, skeleton, source, notes) is { } tree ? FormatSkeletons.AddKindOf(tree) : null;
    }

    // A comment of any format: not a value, so it is not counted among the items or members a schema place has.
    private static bool IsCommentNode(DocNode node) => node.Kind is NodeKind.JsonComment or NodeKind.YamlComment or NodeKind.TomlComment;

    /// <summary>
    /// Moves the cursor to a node that was just added: a skeleton's container rests on its summary, anything else opens its first value's editor.
    /// </summary>
    private void FocusNew(NodePath node, bool fromSkeleton)
    {
        DocNode? created = _controller.Document.Resolve(node);
        if (fromSkeleton && created is { Kind: NodeKind.JsonObject or NodeKind.JsonArray or NodeKind.YamlMapping or NodeKind.YamlSequence or NodeKind.TomlTable or NodeKind.TomlArray } container)
        {
            int summary = container.Parts.ToList().FindIndex(part => part.Kind == PartKind.Summary);
            if (summary >= 0)
            {
                _tree.MoveCursorTo(node, isEnd: false, part: summary);
            }

            return;
        }

        OpenFirstValue(node);
    }

    /// <summary>+: an attribute at the end of the element the cursor is in.</summary>
    private void AddAttribute()
    {
        if (!TryCursor(out DocNode node, out _))
        {
            return;
        }

        if (node.Kind != NodeKind.XmlElement)
        {
            ShowMessage("attributes apply to XML elements only", error: false);
            return;
        }

        AddAttributeAt(node, AttributeCount(node));
    }

    /// <summary>
    /// True when a new node copies the shape of <paramref name="node"/>: an XML element inside an element, a JSON scalar, object or
    /// array inside an array, a TOML table, scalar or array inside a TOML array (an array of tables' item, or an item of an inline
    /// array), or a YAML scalar, mapping or sequence item of a sequence (an alias item asks for its kind: a copy of it would not be a
    /// value). A JSON or TOML member has a key, so it asks for one.
    /// </summary>
    private static bool IsShapeSource(DocNode node, DocNode parent)
    {
        bool xmlElement = node.Kind == NodeKind.XmlElement && parent.Kind == NodeKind.XmlElement;
        bool jsonItem = (node.Kind is NodeKind.JsonScalar or NodeKind.JsonObject or NodeKind.JsonArray) && parent.Kind == NodeKind.JsonArray;
        bool tomlItem = (node.Kind is NodeKind.TomlTable or NodeKind.TomlScalar or NodeKind.TomlArray) && parent.Kind == NodeKind.TomlArray;
        bool yamlItem = (node.Kind is NodeKind.YamlScalar or NodeKind.YamlMapping or NodeKind.YamlSequence) && parent.Kind == NodeKind.YamlSequence;
        return xmlElement || jsonItem || tomlItem || yamlItem;
    }

    /// <summary>Adds a node shaped like the sibling, and opens the editor on its first value.</summary>
    private void AddShaped(DocNode node, DocNode parent, int index)
    {
        ShapedInsert shaped;
        try
        {
            shaped = _controller.Document.ShapeLike(node.Path, parent.Path, index);
        }
        catch (ArgumentException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (_controller.Apply(shaped.Edit, out string? error) is null)
        {
            ShowMessage(error ?? "the node cannot be added", error: true);
            return;
        }

        // The edit's focus is its last step's, so the new node is named by the shape, not by the result.
        Refresh(shaped.Node);
        OpenFirstValue(shaped.Node);
    }

    /// <summary>
    /// Shows the add dialog for a parent and inserts what it asks for. The new node's first value opens in the editor. <paramref name="kind"/> is the
    /// kind the dialog starts on, when the place offers it (the XML element list's Other element…, Text… and Comment… rows use it).
    /// </summary>
    private void AskAdd(DocNode parent, int index, string title, AddKind? kind = null)
    {
        IReadOnlyList<AddKind> kinds = AddKinds.For(_controller.Document, parent);
        if (kinds.Count == 0)
        {
            // Strict JSON is the only document with nothing to add: its only addable things beside the root are comments.
            bool strictBeside = parent.Kind == NodeKind.Document && _controller.Document.Format is JsonFormat;
            ShowMessage(strictBeside ? "strict JSON has no comments, so nothing can be added beside the root" : "nothing can be added here", error: false);
            return;
        }

        NodePath? added = null;
        AddDialog.Ask(Ui, this, title, kinds, parent, request =>
        {
            if (_controller.Apply(AddKinds.Build(parent, index, request), out string? error) is not { } result)
            {
                return error ?? "the node cannot be added";
            }

            added = result.Focus;
            return null;
        }, answered =>
        {
            if (_sessionDisposed || !answered || added is null)
            {
                return;
            }

            Refresh(added);
            OpenFirstValue(added);
        }, initial: kind is { } start && kinds.Contains(start) ? start : null);
    }

    /// <summary>Asks for an attribute's name, inserts the attribute with an empty value, and opens the value's editor.</summary>
    private void AskAttribute(DocNode element, int index)
    {
        TextPromptDialog.Ask(Ui, this, "Add attribute", "Name", string.Empty, name =>
        {
            if (_controller.Apply(new InsertAttribute(element.Path, index, name, string.Empty), out string? error) is null)
            {
                return error ?? "the attribute cannot be added";
            }

            return null;
        }, done =>
        {
            if (_sessionDisposed || !done)
            {
                return;
            }

            OpenAttributeValue(element, index);
        });
    }

    // The namespace of the xsi attributes (xsi:type, xsi:nil, xsi:schemaLocation, xsi:noNamespaceSchemaLocation).
    private const string XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>
    /// Adds an attribute at an index of an element. With an XSD that declares the element, the list of the attributes it may still get (required
    /// first), then <c>Other attribute…</c> for the name prompt; an attribute the list gives is inserted with its value (its default or fixed value,
    /// else its first enumeration value, else empty) and its value's editor opens. Without such a schema, the name prompt, as always.
    /// </summary>
    private void AddAttributeAt(DocNode element, int index)
    {
        if (XmlGuideNow() is not { } guide)
        {
            AskAttribute(element, index);
            return;
        }

        // The guide's list holds the instance attributes of the xsi namespace (xsi:schemaLocation and the like) that .NET's validator expects on any
        // element. They are the document's own schema reference, which the picker writes, so the list leaves them out; Other attribute… still takes them.
        XmlAttributeSuggestions guided = guide.Attributes(element.Path);
        XmlAttributeSuggestions suggestions = new(guided.Suggestions.Where(item => item.NamespaceUri != XsiNamespace).ToList(), guided.OtherNames);
        if (suggestions.Suggestions.Count == 0 && !suggestions.OtherNames)
        {
            // An element the XSD does not declare has no help at all: the prompt, as for any element. A declared one has every attribute already.
            if (HelpContent.IsEmpty(guide.Help(element.Path, PartKind.ElementName, -1)))
            {
                AskAttribute(element, index);
            }
            else
            {
                ShowMessage("the schema allows no more attributes here", error: false);
            }

            return;
        }

        IReadOnlyList<ListRow> rows = SuggestionRows.Attributes(suggestions);

        // The list is in the window's tab: the attribute is added when it is answered.
        ListRowsDialog.Ask(Ui, this, PathText.Format(_controller.Document, element, null), rows, 0, picked =>
        {
            if (_sessionDisposed || picked is not int chosen)
            {
                return;
            }

            if (chosen == suggestions.Suggestions.Count)
            {
                AskAttribute(element, index);
                return;
            }

            XmlAttributeSuggestion suggestion = suggestions.Suggestions[chosen];
            if (suggestion.NeedsNamespace)
            {
                // A namespaced attribute needs a prefix, and the guide does not choose one: the name prompt takes it.
                ShowMessage($"{suggestion.LocalName} is in a namespace with no prefix in scope: declare the prefix, or use {SuggestionRows.OtherAttribute}", error: false);
                return;
            }

            string value = suggestion.Help.Default ?? suggestion.Help.Allowed.FirstOrDefault()?.Json ?? string.Empty;
            if (_controller.Apply(new InsertAttribute(element.Path, index, suggestion.Name, value), out string? error) is null)
            {
                ShowMessage(error ?? "the attribute cannot be added", error: true);
                return;
            }

            OpenAttributeValue(element, index);
        });
    }

    /// <summary>Moves the cursor to the value of the attribute at an index of an element, and opens its editor (the choice list for an enumeration).</summary>
    private void OpenAttributeValue(DocNode element, int index)
    {
        Refresh(element.Path);
        DocNode? current = _controller.Document.Resolve(element.Path);
        FirstValue.Target? value = current is null ? null : FirstValue.AttributeValue(current, index);
        if (value is { } target && _tree.MoveCursorTo(target.Node.Path, isEnd: false, part: target.Part))
        {
            BeginEdit(multiline: false);
        }
    }

    /// <summary>Moves the cursor to the first value of a node that was just inserted, and opens its editor, when it has one.</summary>
    private void OpenFirstValue(NodePath node)
    {
        DocNode? created = _controller.Document.Resolve(node);
        FirstValue.Target? target = created is null ? null : FirstValue.In(created);
        if (target is { } value && _tree.MoveCursorTo(value.Node.Path, isEnd: false, part: value.Part))
        {
            BeginEdit(multiline: false);
        }
    }

    /// <summary>Delete: the attribute under the cursor, or else the node, with no confirmation. Undo restores it.</summary>
    private void DeleteFocused()
    {
        if (!TryCursor(out DocNode node, out DocPart part))
        {
            return;
        }

        if (IsAttributePart(part))
        {
            ApplyAndShow(new DeleteAttribute(node.Path, part.AttributeIndex), node.Path);
            return;
        }

        ApplyAndShow(new DeleteNode(node.Path), node.Parent?.Path ?? node.Path);
    }

    /// <summary>Alt+Up/Down and K/J: the node moves among its siblings. At the end it says so.</summary>
    private void MoveNodeBy(int delta)
    {
        if (!TryCursor(out DocNode node, out _))
        {
            return;
        }

        MoveNode? move = _controller.Document.MoveBy(node.Path, delta);
        if (move is null)
        {
            ShowAtEnd(delta);
            return;
        }

        ApplyAndShow(move, node.Path);
    }

    /// <summary>
    /// Alt+Shift+Up and Alt+Shift+Down: the node enters the container beside it (at its end going up, at its start going down), or leaves
    /// its parent at that end of the parent. Next to a scalar it is an ordinary one-step move. An array item that enters an object asks
    /// for its key first: Esc cancels, and a key the object already has keeps the dialog open with the error. Where it cannot move it says
    /// so. An attribute under the cursor moves its element, not itself: attributes move with Alt+Left and Alt+Right.
    /// </summary>
    private void NestFocused(int delta)
    {
        if (!TryCursor(out DocNode node, out _))
        {
            return;
        }

        NestStep? step = _controller.Document.NestBy(node.Path, delta);
        if (step is null)
        {
            ShowAtEnd(delta);
            return;
        }

        if (step.NeedsKey && step.Op is MoveNodeTo into)
        {
            AskNestKey(node, into);
            return;
        }

        ApplyAndShow(step.Op, node.Path);
    }

    /// <summary>Asks for the key an array item takes when it enters an object, and moves it there. Esc changes nothing.</summary>
    private void AskNestKey(DocNode node, MoveNodeTo move)
    {
        NodePath? moved = null;
        TextPromptDialog.Ask(Ui, this, "Key for " + PathText.Format(_controller.Document, node, null), "Key", string.Empty, key =>
        {
            if (_controller.Apply(move with { NewKey = key }, out string? error) is not { } result)
            {
                return error ?? "the node cannot be moved";
            }

            moved = result.Focus;
            return null;
        }, done =>
        {
            if (_sessionDisposed || !done || moved is null)
            {
                return;
            }

            Refresh(moved);
        });
    }

    /// <summary>Alt+Left/Right: the attribute under the cursor moves among its element's attributes. At the end it says so.</summary>
    private void MoveAttributeBy(int delta)
    {
        if (!TryCursor(out DocNode node, out DocPart part))
        {
            return;
        }

        if (!IsAttributePart(part))
        {
            ShowMessage("only an attribute moves with Alt+Left and Alt+Right", error: false);
            return;
        }

        MoveAttribute? move = _controller.Document.MoveAttributeBy(node.Path, part.AttributeIndex, delta);
        if (move is null)
        {
            ShowAtEnd(delta);
            return;
        }

        ApplyAndShow(move, node.Path);
    }

    private void ShowAtEnd(int delta) => ShowMessage(delta < 0 ? "already first" : "already last", error: false);

    private static readonly JsonValueKind[] TypeKinds =
    [
        JsonValueKind.String,
        JsonValueKind.Number,
        JsonValueKind.True,
        JsonValueKind.False,
        JsonValueKind.Null,
        JsonValueKind.Object,
        JsonValueKind.Array,
    ];

    private static readonly string[] TypeNames = ["string", "number", "true", "false", "null", "object", "array"];

    /// <summary>
    /// t: the type menu of a JSON value, with the current type chosen. A container that has children asks before its contents are
    /// dropped, unless the change is to an array, which keeps them. A number keeps the text when it is a valid number, else 0; a string
    /// keeps the text of a scalar, else is empty.
    /// </summary>
    private void ChangeType()
    {
        if (!TryCursor(out DocNode node, out _))
        {
            return;
        }

        ChangeTypeOf(node);
    }

    /// <summary>The type menu of a node, as <see cref="ChangeType"/> shows it. Enter on a JSON true, false or null opens it too.</summary>
    private void ChangeTypeOf(DocNode node)
    {
        ConfigDocument doc = _controller.Document;
        if (doc.Format is EnvFormat)
        {
            // .env values are all strings: an information, not an error (the planner refuses the change with the same words).
            ShowMessage("`.env` values are all strings", error: false);
            return;
        }

        if (doc.Format is TomlFormat)
        {
            ChangeTomlTypeOf(node);
            return;
        }

        if (doc.Format is YamlFormat)
        {
            ChangeYamlTypeOf(node);
            return;
        }

        if (node.JsonKind is not { } current)
        {
            ShowMessage("types apply to JSON only", error: false);
            return;
        }

        string target = PathText.Format(doc, node, null);

        // The menu is in the window's tab: the change is made when the menu is answered.
        AskKind("Type of " + target, current, AllowedKindsOf(node.Path), picked =>
        {
            if (_sessionDisposed || picked is not { } kind || kind == current)
            {
                return;
            }

            ConfigDocument answered = _controller.Document;

            // An array of one element of the chosen kind unwraps: no value is given, and nothing is lost. Otherwise a change to an array keeps
            // the children (the value is wrapped, or a null has none), and a change to anything else asks before they are dropped.
            bool unwraps = answered.Unwraps(new ChangeJsonType(node.Path, kind, null));
            bool container = node.Kind is NodeKind.JsonObject or NodeKind.JsonArray;
            void ApplyKind()
            {
                string? value = unwraps ? null : kind switch
                {
                    JsonValueKind.Number => NumberText(answered, node),
                    JsonValueKind.String => ScalarText(node) ?? string.Empty,
                    _ => null,
                };
                ApplyAndShow(new ChangeJsonType(node.Path, kind, value), node.Path);
            }

            if (!unwraps && container && kind != JsonValueKind.Array && node.Children.Count > 0)
            {
                // The question is in the tab: the change is made only when Change is answered.
                Confirm.Choose(Ui, this, "Type", $"Discard the {node.Children.Count} children of {target}?", ["Change", "Cancel"], answer =>
                {
                    if (answer == 0 && !_sessionDisposed)
                    {
                        ApplyKind();
                    }
                });
                return;
            }

            ApplyKind();
        });
    }

    private static readonly TomlNewKind[] TomlTypeKinds =
    [
        TomlNewKind.String,
        TomlNewKind.Integer,
        TomlNewKind.Float,
        TomlNewKind.Boolean,
        TomlNewKind.DateTime,
        TomlNewKind.Table,
        TomlNewKind.Array,
    ];

    private static readonly string[] TomlTypeNames = ["string", "integer", "float", "boolean", "date-time", "table", "array"];

    /// <summary>
    /// The TOML type menu of a value, a table or an array, with the current type chosen. A date-time asks for its text, which starts as
    /// the current text. A table or array with children asks before they are dropped, unless the change is to an array, which keeps them. A refusal of the planner (a header table, say) is
    /// shown as information, as the .env note is.
    /// </summary>
    private void ChangeTomlTypeOf(DocNode node)
    {
        if (node.Kind is not (NodeKind.TomlScalar or NodeKind.TomlTable or NodeKind.TomlArray))
        {
            ShowMessage("types apply to values only", error: false);
            return;
        }

        ConfigDocument doc = _controller.Document;
        TomlNewKind current = CurrentTomlKind(node);
        string target = PathText.Format(doc, node, null);

        // The menu is in the window's tab: the rest is done when it is answered (and, for a date-time, when its text is).
        AskTypeOf("Type of " + target, TomlTypeKinds, TomlTypeNames, current, AllowedTomlKindsOf(node.Path), picked =>
        {
            if (_sessionDisposed || picked is not { } kind)
            {
                return;
            }

            if (kind == current && kind != TomlNewKind.DateTime)
            {
                return;
            }

            // An array of one element of the chosen kind unwraps: the element keeps its own value, so none is asked for.
            bool unwraps = _controller.Document.Unwraps(new ChangeTomlType(node.Path, kind, null));
            if (!unwraps && kind == TomlNewKind.DateTime)
            {
                string text = ScalarText(node) ?? string.Empty;
                string? entered = null;
                TextPromptDialog.Ask(Ui, this, "Date-time of " + target, "Value", text, typed =>
                {
                    entered = typed;
                    return null;
                }, accepted =>
                {
                    if (!_sessionDisposed && accepted)
                    {
                        FinishTomlTypeChange(node, kind, unwraps, entered, target);
                    }
                });
                return;
            }

            string? value = null;
            if (unwraps)
            {
                // No value: the element's text stays.
            }
            else if (kind == TomlNewKind.String)
            {
                value = ScalarText(node) ?? string.Empty;
            }

            FinishTomlTypeChange(node, kind, unwraps, value, target);
        });
    }

    // The rest of a TOML type change, once the kind and its value are known: the change is checked, the children are asked about, and the change is applied.
    private void FinishTomlTypeChange(DocNode node, TomlNewKind kind, bool unwraps, string? value, string target)
    {
        // The change is checked before anything is asked, so a refused change (a header table, say) says why and does not
        // ask to discard children it would not discard. Apply leaves the document as it is.
        var op = new ChangeTomlType(node.Path, kind, value);
        try
        {
            _ = _controller.Document.Apply(op);
        }
        catch (CfgeditException ex)
        {
            ShowMessage(EditController.Describe(ex), error: false);
            return;
        }

        // A change to an array keeps the children (the value is wrapped), and an unwrap keeps the element, so nothing is discarded.
        void Apply()
        {
            EditResult? result = _controller.Apply(op, out string? error);
            if (result is null)
            {
                ShowMessage(error ?? "the type cannot be changed", error: false);
                return;
            }

            Refresh(result.Focus ?? node.Path);
        }

        bool container = node.Kind is NodeKind.TomlTable or NodeKind.TomlArray;
        if (!unwraps && container && kind != TomlNewKind.Array && node.Children.Count > 0)
        {
            // The question is in the tab: the change is made only when Change is answered.
            Confirm.Choose(Ui, this, "Type", $"Discard the {node.Children.Count} children of {target}?", ["Change", "Cancel"], answer =>
            {
                if (answer == 0 && !_sessionDisposed)
                {
                    Apply();
                }
            });
            return;
        }

        Apply();
    }

    /// <summary>The TOML type a node has now: its table or array, or the kind of its scalar (a date-time of any form is a date-time).</summary>
    private static TomlNewKind CurrentTomlKind(DocNode node)
    {
        if (node.Kind == NodeKind.TomlTable)
        {
            return TomlNewKind.Table;
        }

        if (node.Kind == NodeKind.TomlArray)
        {
            return TomlNewKind.Array;
        }

        return node.TomlKind switch
        {
            TomlValueKind.String => TomlNewKind.String,
            TomlValueKind.Integer => TomlNewKind.Integer,
            TomlValueKind.Float => TomlNewKind.Float,
            TomlValueKind.Boolean => TomlNewKind.Boolean,
            _ => TomlNewKind.DateTime,
        };
    }

    private static readonly YamlNewKind[] YamlTypeKinds =
    [
        YamlNewKind.String,
        YamlNewKind.Number,
        YamlNewKind.Boolean,
        YamlNewKind.Null,
        YamlNewKind.Mapping,
        YamlNewKind.Sequence,
    ];

    private static readonly string[] YamlTypeNames = ["string", "number", "boolean", "null", "mapping", "sequence"];

    /// <summary>
    /// The YAML type menu of a scalar, a mapping or a sequence, with the current type chosen. A string keeps the text of a scalar, else is
    /// empty; a number, boolean or null takes the kind's default. A mapping or sequence with children asks before they are dropped, unless
    /// the change is to a sequence, which keeps them. An alias can only be wrapped in a sequence: its menu opens on sequence, and any other
    /// choice shows the planner's refusal. A refusal of the planner is shown as information.
    /// </summary>
    private void ChangeYamlTypeOf(DocNode node)
    {
        if (node.Kind is not (NodeKind.YamlScalar or NodeKind.YamlMapping or NodeKind.YamlSequence or NodeKind.YamlAlias))
        {
            ShowMessage("types apply to values only", error: false);
            return;
        }

        ConfigDocument doc = _controller.Document;
        bool alias = node.Kind == NodeKind.YamlAlias;
        YamlNewKind current = alias ? YamlNewKind.Sequence : CurrentYamlKind(node);
        string target = PathText.Format(doc, node, null);

        // The menu is in the window's tab: the change is made when the menu is answered.
        AskTypeOf("Type of " + target, YamlTypeKinds, YamlTypeNames, current, AllowedYamlKindsOf(node.Path), picked =>
        {
            if (_sessionDisposed || picked is not { } kind)
            {
                return;
            }

            if (!alias && kind == current)
            {
                return;
            }

            ConfigDocument answered = _controller.Document;

            // A sequence of one element of the chosen kind unwraps: no value is given, and the element keeps its own.
            bool unwraps = answered.Unwraps(new ChangeYamlType(node.Path, kind, null));
            string? value = !unwraps && kind == YamlNewKind.String ? ScalarText(node) ?? string.Empty : null;
            var op = new ChangeYamlType(node.Path, kind, value);
            if (!PreflightYaml(answered, op))
            {
                return;
            }

            // A change to a sequence keeps the children (a mapping is wrapped, a sequence stays), and an unwrap keeps the element, so nothing is discarded.
            void Apply()
            {
                EditResult? result = _controller.Apply(op, out string? error);
                if (result is null)
                {
                    ShowMessage(error ?? "the type cannot be changed", error: false);
                    return;
                }

                Refresh(result.Focus ?? node.Path);
            }

            bool container = node.Kind is NodeKind.YamlMapping or NodeKind.YamlSequence;
            if (!unwraps && container && kind != YamlNewKind.Sequence && node.Children.Count > 0)
            {
                // The question is in the tab: the change is made only when Change is answered.
                Confirm.Choose(Ui, this, "Type", $"Discard the {node.Children.Count} children of {target}?", ["Change", "Cancel"], answer =>
                {
                    if (answer == 0 && !_sessionDisposed)
                    {
                        Apply();
                    }
                });
                return;
            }

            Apply();
        });
    }

    /// <summary>
    /// Checks a YAML change before anything is asked: the planner's refusal is shown as information and false is returned, and the document is
    /// left as it is (Apply does not change it). True when the change would apply.
    /// </summary>
    private bool PreflightYaml(ConfigDocument doc, EditOp op)
    {
        try
        {
            _ = doc.Apply(op);
            return true;
        }
        catch (CfgeditException ex)
        {
            ShowMessage(EditController.Describe(ex), error: false);
            return false;
        }
    }

    /// <summary>The YAML type a node has now: a mapping or a sequence, or the kind of its scalar (integer and float are both numbers).</summary>
    private static YamlNewKind CurrentYamlKind(DocNode node)
    {
        if (node.Kind == NodeKind.YamlMapping)
        {
            return YamlNewKind.Mapping;
        }

        if (node.Kind == NodeKind.YamlSequence)
        {
            return YamlNewKind.Sequence;
        }

        return node.YamlKind switch
        {
            YamlValueKind.Boolean => YamlNewKind.Boolean,
            YamlValueKind.Integer or YamlValueKind.Float => YamlNewKind.Number,
            YamlValueKind.Null => YamlNewKind.Null,
            _ => YamlNewKind.String,
        };
    }

    /// <summary>
    /// The type menu. With the kinds a schema allows (<paramref name="allowed"/>), those come first, then a separator, then the others; without
    /// them every kind is listed in the usual order, with no separator. The menu is shown in the window's tab, with <paramref name="current"/>
    /// chosen; <paramref name="done"/> receives the kind picked, or null when the menu was cancelled with Esc. Used for a node's type in the tree
    /// and for a missing table cell's kind, so that both show the same menu.
    /// </summary>
    private void AskKind(string title, JsonValueKind current, IReadOnlyCollection<JsonValueKind>? allowed, Action<JsonValueKind?> done)
    {
        List<JsonValueKind?> rows = TypeMenu.Order(TypeKinds, allowed ?? TypeKinds).ToList();
        var items = rows.Select(kind => kind is { } known ? TypeNames[Array.IndexOf(TypeKinds, known)] : string.Empty).ToList();
        int separator = rows.IndexOf(null);
        ChoiceDialog.Ask(Ui, this, title, items, rows.IndexOf(current), separator < 0 ? null : separator, choice =>
            done(choice is { } picked ? rows[picked] : null));
    }

    /// <summary>The kinds the schema allows at a node's place, or null when there is no schema for it (the type menu then lists every kind).</summary>
    private IReadOnlyCollection<JsonValueKind>? AllowedKindsOf(NodePath path) =>
        GuideAt(path) is { } at ? at.Guide.Help(at.Pointer).Kinds : null;

    /// <summary>The TOML kinds the schema allows at a place, or null when there is no schema for it (every kind is listed then).</summary>
    private IReadOnlyCollection<TomlNewKind>? AllowedTomlKindsOf(NodePath path) =>
        GuideAt(path) is { } at ? FormatKinds.TomlAllowed(at.Guide.Help(at.Pointer)) : null;

    /// <summary>The YAML kinds the schema allows at a place, or null when there is no schema for it (every kind is listed then).</summary>
    private IReadOnlyCollection<YamlNewKind>? AllowedYamlKindsOf(NodePath path) =>
        GuideAt(path) is { } at ? FormatKinds.YamlAllowed(at.Guide.Help(at.Pointer)) : null;

    /// <summary>
    /// A format's type menu, in the window's tab, with <paramref name="current"/> chosen: the kinds the schema allows first, then a separator, then
    /// the others, in the menu's usual order (as <see cref="TypeMenu"/> orders them). <paramref name="done"/> receives the kind picked, or null when
    /// the menu is cancelled, or when the chosen row is the separator.
    /// </summary>
    private void AskTypeOf<T>(string title, IReadOnlyList<T> usual, IReadOnlyList<string> names, T current, IReadOnlyCollection<T>? allowed, Action<T?> done)
        where T : struct
    {
        IReadOnlyList<T?> rows = TypeMenu.Order(usual, allowed ?? usual);
        List<T?> ordered = rows.ToList();
        var items = ordered.Select(kind => kind is { } known ? names[usual.ToList().IndexOf(known)] : string.Empty).ToList();
        int separator = ordered.IndexOf(null);
        ChoiceDialog.Ask(Ui, this, title, items, ordered.IndexOf(current), separator < 0 ? null : separator, choice =>
            done(choice is { } picked ? rows[picked] : null));
    }

    private static string NumberText(ConfigDocument doc, DocNode node)
    {
        string? text = ScalarText(node);
        JsonDialect dialect = doc.Format is JsonFormat json ? json.Dialect : JsonDialect.Json;
        return text is not null && JsonSyntax.IsValidNumber(text, dialect) ? text : "0";
    }

    /// <summary>The value text of a scalar, as the tree shows it, or null for a container and for an XML node.</summary>
    private static string? ScalarText(DocNode node) => node.Parts.FirstOrDefault(part => part.Kind == PartKind.Value)?.Value;

    /// <summary>d: a copy of the node after it, with the cursor on the copy.</summary>
    private void DuplicateFocused()
    {
        if (!TryCursor(out DocNode node, out _))
        {
            return;
        }

        ApplyAndShow(new DuplicateNode(node.Path), node.Path);
    }

    // ----- Table editor -----

    /// <summary>The message of a search key in the table, which has no search.</summary>
    internal const string NotInTable = "not available in a table";

    /// <summary>The message when an edit leaves the table without a table in its place.</summary>
    internal const string TableNoLongerApplies = "the table no longer applies here";

    /// <summary>True while the table editor is shown, in place of the tree.</summary>
    private bool InTable => _table is not null;

    /// <summary>
    /// The table of a node, as the table editor shows it. With a schema, a JSON array of objects also gets a column for each required
    /// property of its items that no row has, its kind the schema's skeleton kind for the property (a new cell takes it while the column has no
    /// values). Without a schema the table is as it always was.
    /// </summary>
    private TableModel? TableAt(NodePath path)
    {
        ConfigDocument document = _controller.Document;
        TableModel? table = TableModel.TryCreate(document, path);
        if (table is null)
        {
            return null;
        }

        IReadOnlyList<TableExtra> extras = ExtraColumnsOf(table.Container);
        return extras.Count == 0 ? table : TableModel.TryCreate(document, table.Container, extras) ?? table;
    }

    // The required properties of the first item that the item does not have, with their skeleton kinds. The rows that have a property take it
    // from the table itself, so a name a row has is not added again.
    private List<TableExtra> ExtraColumnsOf(NodePath container)
    {
        // The table's extra columns are JSON cells only (a YAML or TOML table keeps its own columns).
        if (_controller.Document.Format is not JsonFormat || GuideAt(container) is not { } at)
        {
            return [];
        }

        var extras = new List<TableExtra>();
        foreach (string name in at.Guide.Children(at.Pointer + "/0").MissingRequired)
        {
            string propertyPointer = at.Pointer + "/0/" + SchemaPointers.Escape(name);
            extras.Add(new TableExtra(name, at.Guide.Skeleton(propertyPointer, at.Guide.Help(propertyPointer))?.Kind));
        }

        return extras;
    }

    /// <summary>
    /// T in the tree: the table of the cursor's node, shown in place of the tree. The cursor goes to the cursor's row (or the first row) and its
    /// first column. A node that is not a table gives the reason.
    /// </summary>
    private void EnterTable()
    {
        if (_tree.IsEditing && !CommitInline())
        {
            return;
        }

        DocNode? node = _tree.CursorNode;
        if (node is null)
        {
            return;
        }

        TableModel? model = TableFor(node);
        if (model is null)
        {
            ShowMessage(
                _controller.Document.Format is EnvFormat ? "the table editor is not available for .env files" : "no table here: " + RefusalOfTable(node),
                error: false);
            return;
        }

        _search.Close();
        _table = model;
        _tableView.SetTable(model, RowFor(model, node.Path) ?? 0, model.Columns.Count > 0 ? 0 : -1);
        _tree.Visible = false;
        _tableView.Visible = true;
        _tableView.SetFocus();
        UpdateTitle();
        ShowHints();
    }

    /// <summary>
    /// The table that T shows for a node, or null when T has nothing to show: the file is not .env, and the node is a table (see
    /// <see cref="TableAt"/>). The tree's hints offer T Table exactly when this is not null.
    /// </summary>
    private TableModel? TableFor(DocNode node) => _controller.Document.Format is EnvFormat ? null : TableAt(node.Path);

    /// <summary>
    /// Whether T has a table to show for a node, for the tree's hints, which ask on every cursor move. Building a table reads every row, so the
    /// last table found is kept: while the document is unchanged (an edit makes a new document) and the node is that table's container or one
    /// of its rows, the answer is the same without building it again. Moving along a long list therefore builds its table once.
    /// </summary>
    private bool HasTable(DocNode node)
    {
        ConfigDocument document = _controller.Document;
        if (document.Format is EnvFormat)
        {
            return false;
        }

        if (_hintTable is { } cached && ReferenceEquals(cached.Document, document)
            && (cached.Container.Equals(node.Path) || cached.Rows.Contains(node.Path)))
        {
            return true;
        }

        TableModel? table = TableModel.TryCreate(document, node.Path);
        if (table is not null)
        {
            _hintTable = table;
        }

        return table is not null;
    }

    /// <summary>Why a node is not a table, as the message of T says it: the list is empty, it is not a list of objects or values, or an element has no repeats.</summary>
    private static string RefusalOfTable(DocNode node)
    {
        if (node.Kind is NodeKind.JsonArray or NodeKind.TomlArray or NodeKind.YamlSequence)
        {
            return node.Children.All(child => child.Kind is NodeKind.JsonComment or NodeKind.TomlComment or NodeKind.YamlComment)
                ? "the list is empty"
                : "not a list of objects or values";
        }

        return node.Kind == NodeKind.XmlElement ? "no repeated elements" : "not a list of objects or values";
    }

    /// <summary>
    /// The table's keys: the table view's cursor keys first, then Enter and F2 (edit), Delete (clear or delete a row), d (duplicate a row), a and i
    /// (add a row), Alt+Up and Alt+Down (move a row), c and Y (copy), and Esc (leave). The controller's keys (Ctrl+Z, Ctrl+Y, Ctrl+S, Ctrl+Q and Ctrl+O)
    /// work as in the tree, and Alt+E leaves the table for the text.
    /// The search keys say they are not available. While the editor is open, the table takes no keys except those.
    /// </summary>
    private bool HandleTableKey(Key key)
    {
        if (_tableView.IsEditing && IsLeavingKey(key) && !CommitTableInline())
        {
            return true;
        }

        if (key == Key.Q.WithCtrl)
        {
            Quit();
            return true;
        }

        if (key == Key.O.WithCtrl)
        {
            BrowseFiles();
            return true;
        }

        if (key == Key.S.WithCtrl)
        {
            Save();
            return true;
        }

        if (key == Key.Z.WithCtrl)
        {
            Undo();
            return true;
        }

        if (key == Key.Y.WithCtrl)
        {
            Redo();
            return true;
        }

        if (key == Key.E.WithAlt)
        {
            SwitchToText();
            return true;
        }

        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            return true;
        }

        if (_tableView.IsEditing)
        {
            return base.OnKeyDown(key);
        }

        if (key == Key.Enter || key == Key.F2)
        {
            BeginTableEdit(multiline: false);
            return true;
        }

        // F1 and ? (typed as a plain key) show the help; an open field is handled above, so ? goes into it.
        if (key == Key.F1 || IsPlain(key, '?'))
        {
            ShowHelp();
            return true;
        }

        if (key == Key.Enter.WithCtrl)
        {
            BeginTableEdit(multiline: true);
            return true;
        }

        if (key == Key.Esc)
        {
            LeaveTable();
            return true;
        }

        if (key == Key.Delete)
        {
            ClearTableCell();
            return true;
        }

        if (IsPlain(key, 'd'))
        {
            DuplicateTableRow();
            return true;
        }

        if (IsPlain(key, 'a'))
        {
            AddTableRow(after: true);
            return true;
        }

        if (IsPlain(key, 'i'))
        {
            AddTableRow(after: false);
            return true;
        }

        if (key == Key.CursorUp.WithAlt)
        {
            MoveTableRow(-1);
            return true;
        }

        if (key == Key.CursorDown.WithAlt)
        {
            MoveTableRow(1);
            return true;
        }

        if (IsPlain(key, 'c'))
        {
            CopyTableCell(valueOnly: true);
            return true;
        }

        if (IsPlain(key, 'Y'))
        {
            CopyTableCell(valueOnly: false);
            return true;
        }

        if (key == Key.F.WithCtrl || IsPlain(key, '/') || key == Key.F3 || key == Key.F3.WithShift || IsPlain(key, 'n') || IsPlain(key, 'N'))
        {
            ShowMessage(NotInTable, error: false);
            return true;
        }

        if (_tableView.HandleKey(key))
        {
            return true;
        }

        return base.OnKeyDown(key);
    }

    /// <summary>
    /// Esc: the tree comes back with the cursor on the node of the cell the table was on. The tree keeps its collapsed set.
    /// </summary>
    private void LeaveTable() => LeaveTableAt(CursorCellPath());

    /// <summary>Shows the tree with the focus on a node, in place of the table, which is gone.</summary>
    private void LeaveTableAt(NodePath focus)
    {
        _tableView.CloseEditor();
        _table = null;
        _tableView.Visible = false;
        ShowTree(focus);
    }

    /// <summary>The node the table cursor is on: the cell's node when it has one, else the row's. The index column has the row's.</summary>
    private NodePath CursorCellPath()
    {
        TableModel table = _table!;
        int row = _tableView.CursorRow;
        NodePath rowPath = table.Rows[row];
        int column = _tableView.CursorColumn;
        return column < 0 ? rowPath : (table.Cell(row, column).Node?.Path ?? rowPath);
    }

    /// <summary>
    /// Enter or F2 on the cursor's cell. A nested cell leaves the table for the tree at its node. The index column says to select a cell. A
    /// value opens the editor that its part takes (see <see cref="EditRules"/>), and a missing cell opens an empty one.
    /// </summary>
    private void BeginTableEdit(bool multiline)
    {
        TableModel table = _table!;
        int row = _tableView.CursorRow;
        int column = _tableView.CursorColumn;
        if (column < 0)
        {
            ShowMessage("select a cell", error: false);
            return;
        }

        TableCell cell = table.Cell(row, column);
        if (cell.IsNested)
        {
            LeaveTableAt(cell.Node!.Path);
            return;
        }

        if (cell.Part is null)
        {
            // A column of booleans or nulls has no text to type: a missing cell there takes its kind from the type menu.
            if (cell.IsMissing && table.MissingKind(column) is { } columnKind
                && columnKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null)
            {
                ChooseMissingKind(row, column, columnKind);
                return;
            }

            if (multiline)
            {
                OpenTableMultiline(row, column, string.Empty);
            }
            else
            {
                OpenInline(string.Empty);
            }

            return;
        }

        DocNode node = cell.Node!;
        DocPart part = cell.Part;
        if (!multiline && EditRules.KindOf(node, part) is not EditorKind.None && ScalarChoicesOf(node, part) is { Count: > 0 } choices)
        {
            ChooseValue(node, part, choices, choice => CommitTableChoice(row, column, choice), () => OpenTableEditorFor(row, column, node, part, multiline: false));
            return;
        }

        OpenTableEditorFor(row, column, node, part, multiline);
    }

    /// <summary>The editor a table cell's part takes as it always did: the type menu, the multi-line editor, or the inline field.</summary>
    private void OpenTableEditorFor(int row, int column, DocNode node, DocPart part, bool multiline)
    {
        switch (EditRules.KindOf(node, part))
        {
            case EditorKind.Type:
                ChangeTypeOf(node);
                break;
            case EditorKind.None:
                ShowMessage(EditRules.RefusalOf(part), error: false);
                break;
            case EditorKind.Multiline:
                OpenTableMultiline(row, column, part.Value);
                break;
            case EditorKind.Inline when multiline && EditRules.CanEditMultiline(part.Value):
                OpenTableMultiline(row, column, part.Value);
                break;
            case EditorKind.Inline:
                OpenInline(part.Value);
                break;
        }
    }

    /// <summary>
    /// Enter on a missing cell of a column of booleans or nulls: the type menu, with the column's kind chosen. The chosen kind is inserted, and a
    /// string or a number then opens its inline editor. Esc changes nothing.
    /// </summary>
    private void ChooseMissingKind(int row, int column, JsonValueKind columnKind)
    {
        (string path, _, _) = DescribeCell(row, column);

        // The menu is in the window's tab: the kind is inserted when it is answered.
        AskKind("Type of " + path, columnKind, null, picked =>
        {
            if (_sessionDisposed || _table is null || picked is not { } kind)
            {
                return;
            }

            InsertMissingKind(row, column, kind);
        });
    }

    // Inserts the kind chosen for a missing cell, and opens the inline editor of a string or a number.
    private void InsertMissingKind(int row, int column, JsonValueKind kind)
    {
        string? text = kind switch
        {
            JsonValueKind.String => string.Empty,
            JsonValueKind.Number => "0",
            _ => null,
        };
        EditOp op;
        try
        {
            op = _table!.EditCell(row, column, kind, text);
        }
        catch (CfgeditException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (!ApplyTableOp(op) || _table is null)
        {
            return;
        }

        if (kind is JsonValueKind.String or JsonValueKind.Number)
        {
            BeginTableEdit(multiline: false);
        }
    }

    /// <summary>
    /// Shows the multi-line editor for a cell, in the tab. <paramref name="done"/> (when given) receives true when it committed, and false when it was
    /// cancelled.
    /// </summary>
    private void OpenTableMultiline(int row, int column, string text, Action<bool>? done = null)
    {
        (string path, string kind, _) = DescribeCell(row, column);
        MultilineEditor.Ask(Ui, this, $"Edit {kind} {path}", text, value => SetTableCell(row, column, value), committed => done?.Invoke(committed));
    }

    /// <summary>Commits the open field to its cell. Returns true when the field closed; an error keeps it open, and shows the error.</summary>
    private bool CommitTableInline()
    {
        string? error = SetTableCell(_tableView.CursorRow, _tableView.CursorColumn, _tableView.EditorText!);
        if (error is not null)
        {
            ShowMessage(error, error: true);
            return false;
        }

        CloseInline();
        return true;
    }

    /// <summary>
    /// Sets a cell to a text, as one edit: an existing part is set, and a missing cell is inserted in the column order (see
    /// <see cref="TableModel.EditCell"/>). A cell whose text is unchanged is not edited. Returns the error to show, or null when the table is
    /// shown again with the change.
    /// </summary>
    private string? SetTableCell(int row, int column, string value)
    {
        TableModel table = _table!;
        if (table.Cell(row, column).Part is { } part && part.Value == value)
        {
            return null;
        }

        EditOp op;
        try
        {
            op = table.EditCell(row, column, value);
        }
        catch (CfgeditException ex)
        {
            return ex.Message;
        }

        if (_controller.Apply(op, out string? error) is null)
        {
            return error ?? "the value cannot be changed";
        }

        RefreshTable(null);
        return null;
    }

    /// <summary>
    /// Delete: deletes the cursor's row when the cursor is on the index column, else clears the cell (its member, attribute, element or text). A
    /// missing cell has nothing to clear.
    /// </summary>
    private void ClearTableCell()
    {
        TableModel table = _table!;
        int row = _tableView.CursorRow;
        int column = _tableView.CursorColumn;
        if (column < 0)
        {
            ApplyTableOp(table.DeleteRow(row));
            return;
        }

        EditOp? op;
        try
        {
            op = table.ClearCell(row, column);
        }
        catch (CfgeditException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (op is null)
        {
            ShowMessage("the cell is already empty", error: false);
            return;
        }

        ApplyTableOp(op);
    }

    /// <summary>
    /// a and i: a row after the cursor's row, or before it (after the row above it, for the first row). The editor opens on the new row's first
    /// cell, when that cell takes a value.
    /// </summary>
    private void AddTableRow(bool after)
    {
        TableModel table = _table!;
        int afterRow = after ? _tableView.CursorRow : _tableView.CursorRow - 1;
        CompositeEdit op;
        try
        {
            op = table.AddRow(afterRow);
        }
        catch (CfgeditException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (!ApplyTableOp(op) || _table is null)
        {
            return;
        }

        int added = afterRow + 1;
        int column = _table.Columns.Count > 0 ? 0 : -1;
        _tableView.Place(added, column);
        if (column == 0 && !_table.Cell(added, 0).IsNested)
        {
            BeginTableEdit(multiline: false);
        }
    }

    /// <summary>
    /// d: a copy of the cursor's row after it, with the cursor on the copy in the same column.
    /// </summary>
    private void DuplicateTableRow()
    {
        TableModel table = _table!;
        int row = _tableView.CursorRow;
        int column = _tableView.CursorColumn;
        EditOp op;
        try
        {
            op = table.DuplicateRow(row);
        }
        catch (CfgeditException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        if (!ApplyTableOp(op) || _table is null)
        {
            return;
        }

        _tableView.Place(row + 1, column);
    }

    /// <summary>Alt+Up and Alt+Down: the cursor's row moves among the rows, and the cursor goes with it. At either end it says so.</summary>
    private void MoveTableRow(int delta)
    {
        TableModel table = _table!;
        int row = _tableView.CursorRow;
        int target = row + delta;
        if (target < 0 || target >= table.Rows.Count)
        {
            ShowAtEnd(delta);
            return;
        }

        if (!ApplyTableOp(table.MoveRow(row, target)))
        {
            return;
        }

        _tableView.Place(target, _tableView.CursorColumn);
    }

    /// <summary>Applies an edit of the table, and shows the table again. Returns false when the edit was refused (its error is shown) or the table no longer applies.</summary>
    private bool ApplyTableOp(EditOp op)
    {
        if (_controller.Apply(op, out string? error) is null)
        {
            ShowMessage(error ?? "the edit cannot be applied", error: true);
            return false;
        }

        RefreshTable(null);
        return InTable;
    }

    /// <summary>
    /// Rebuilds the table from the document, as an edit or an undo leaves it, and shows it with the cursor kept (on the row that holds
    /// <paramref name="focus"/>, when given). When the document no longer has a table there, the tree shows, with the message.
    /// </summary>
    private void RefreshTable(NodePath? focus)
    {
        NodePath container = _table!.Container;
        TableModel? model = TableAt(container);
        if (model is null)
        {
            LeaveTableAt(container);
            ShowMessage(TableNoLongerApplies, error: false);
            return;
        }

        int? focusRow = focus is null ? null : RowFor(model, focus);
        _table = model;
        _tableView.SetTable(model, focusRow ?? _tableView.CursorRow, _tableView.CursorColumn);
        UpdateTitle();
        ShowHints();
    }

    /// <summary>The index of the row that holds a node: the row whose path is the node's, or one of the node's ancestors'. Null when no row does.</summary>
    private static int? RowFor(TableModel model, NodePath node)
    {
        for (int row = 0; row < model.Rows.Count; row++)
        {
            NodePath rowPath = model.Rows[row];
            if (node.Count >= rowPath.Count && node.Prefix(rowPath.Count).Equals(rowPath))
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>
    /// The path, kind and logical value of a cell, as the detail line and the editors show them. The index column has its row's path. A missing
    /// cell has its row's path followed by the column's name, and the kind <c>missing</c>. An empty JSON string is shown as <c>""</c>.
    /// </summary>
    private (string Path, string Kind, string Value) DescribeCell(int row, int column)
    {
        TableModel table = _table!;
        ConfigDocument doc = _controller.Document;
        DocNode rowNode = doc.Resolve(table.Rows[row])!;
        if (column < 0)
        {
            return (PathText.Format(doc, rowNode, null), PathText.KindName(rowNode, null), string.Empty);
        }

        TableColumn tableColumn = table.Columns[column];
        TableCell cell = table.Cell(row, column);
        if (cell.IsMissing)
        {
            string path = PathText.WithName(doc, rowNode, tableColumn.Name, tableColumn.Kind == TableColumnKind.Attribute);
            return (path, "missing", string.Empty);
        }

        DocNode node = cell.Node ?? rowNode;
        if (cell.IsNested)
        {
            return (PathText.Format(doc, node, null), PathText.KindName(node, null), cell.Display);
        }

        if (cell.Part is not { } part)
        {
            return (PathText.Format(doc, node, null), PathText.KindName(node, null), string.Empty);
        }

        string value = node.JsonKind == JsonValueKind.String && part.Value.Length == 0 ? "\"\"" : part.Value;
        return (PathText.Format(doc, node, part), PathText.KindName(node, part), value);
    }

    /// <summary>The detail line of the table's cursor.</summary>
    private void ShowTableDetail()
    {
        if (_table is null)
        {
            return;
        }

        (string path, string kind, string value) = DescribeCell(_tableView.CursorRow, _tableView.CursorColumn);
        _detail.ShowCell(path, kind, value);
    }

    /// <summary>The path of the table's container, as the title shows it.</summary>
    private string TablePath()
    {
        DocNode container = _controller.Document.Resolve(_table!.Container)!;
        return PathText.Format(_controller.Document, container, null);
    }

    /// <summary>
    /// c and Y in the table: the cell's value (a nested cell's display, and nothing for a missing one), or the cell's path. The index column has
    /// neither, so it says to select a cell.
    /// </summary>
    private void CopyTableCell(bool valueOnly)
    {
        int row = _tableView.CursorRow;
        int column = _tableView.CursorColumn;
        if (column < 0)
        {
            ShowMessage("select a cell", error: false);
            return;
        }

        TableCell cell = _table!.Cell(row, column);
        string value = cell.IsMissing ? string.Empty : cell.IsNested ? cell.Display : cell.Part?.Value ?? string.Empty;
        CopyText(valueOnly ? value : DescribeCell(row, column).Path, valueOnly);
    }

    // ----- Undo, redo, save -----

    private void Undo()
    {
        bool hadStep = _controller.CanUndo;
        NodePath? focus = _controller.Undo();
        if (!hadStep)
        {
            ShowMessage(_controller.Message ?? "Nothing to undo", error: false);
            return;
        }

        Refresh(focus ?? _tree.CursorNode?.Path);
    }

    private void Redo()
    {
        bool hadStep = _controller.CanRedo;
        NodePath? focus = _controller.Redo();
        if (!hadStep)
        {
            ShowMessage(_controller.Message ?? "Nothing to redo", error: false);
            return;
        }

        Refresh(focus ?? _tree.CursorNode?.Path);
    }

    // Saves the document in tree mode. done (when given) receives true when the save succeeded; it is called once, when the save ends, which is
    // after the questions of the save (a changed file, a reload) are answered.
    private void Save(Action<bool>? done = null)
    {
        InFlow<SaveResult>(
            finished => _controller.SaveFlowThen(AskExternalChange, ConfirmReload, finished),
            result =>
            {
                if (!_sessionDisposed)
                {
                    ShowSaveResult(result);
                }

                done?.Invoke(result.Outcome == SaveOutcome.Saved);
            });
    }

    internal void InitializeSessionState()
    {
        _sessionText = (_controller.Text ?? _controller.Document.Source).Text;
        _sessionDirty = _controller.IsDirty;
    }

    internal bool PrepareSession() => !FieldOpen || CommitInline();

    /// <summary>
    /// Saves the session, for the host (Ctrl+S of a host's close, or the workspace's save). <paramref name="completed"/> is called exactly once with
    /// true when the save succeeded: at once when nothing waits, else when the save's questions are answered (a dialog of the tab, or an application-modal
    /// one when the tab cannot show it).
    /// </summary>
    internal void SaveSession(Action<bool> completed)
    {
        ArgumentNullException.ThrowIfNull(completed);
        if (!PrepareSession())
        {
            completed(false);
            return;
        }

        if (_controller.Mode == EditMode.Text)
        {
            SaveFromText(completed);
        }
        else
        {
            Save(completed);
        }
    }

    internal void ActivateSession()
    {
        _sessionActive = true;
        if (SharedSettings is not null)
            _schema.UseSettings(SharedSettings());
        CheckExternalChange();
        if (_sessionDisposed || Stopped) return;
        _externalTimer ??= App?.AddTimeout(ExternalCheckInterval, OnExternalTick);
        if (_remote is not null)
            _remoteTimer ??= App?.AddTimeout(RemoteCheckInterval, OnRemoteTick);
    }

    internal void DeactivateSession()
    {
        _sessionActive = false;
        StopExternalTimer();
        StopRemoteTimer();
    }

    /// <summary>
    /// Shows what a save flow did: the mode the controller is in now (a reload of a file that no longer parses returns to text), and the
    /// message. A save of text that does not parse says so, in the error style.
    /// </summary>
    private void ShowSaveResult(SaveResult result)
    {
        switch (result.Outcome)
        {
            case SaveOutcome.Saved:
                ShowMode(null);
                Saved = true;
                if (_controller.File.ParseError is { } parseError)
                {
                    ShowMessage("Saved, but it does not parse: " + EditController.Describe(parseError), error: true);
                    break;
                }

                ShowMessage("Saved", error: false);
                break;
            case SaveOutcome.Reloaded:
                ShowMode(null);
                ShowMessage("Reloaded", error: false);
                break;
            case SaveOutcome.Failed:
                UpdateTitle();
                ShowMessage(result.Error ?? "the file cannot be saved", error: true);
                break;
        }
    }

    // ----- External changes -----

    /// <summary>
    /// Checks the file for a change on disk, as the timer does, and shows what the controller did. A check that is not idle is skipped
    /// without calling the controller, so the change is seen by a later check and is not lost: the stat is only consumed by a check that runs.
    /// </summary>
    internal void CheckExternalChange()
    {
        if (Stopped || !IsIdle)
        {
            return;
        }

        NodePath? focus = _controller.Mode == EditMode.Tree && !InTable ? _tree.CursorNode?.Path : null;
        _controller.CheckExternalThen(focus, AskReloadOverMine, AskKeepDeleted, result =>
        {
            if (!_sessionDisposed)
            {
                ShowExternalResult(result);
            }
        });
    }

    // Shows what a check of the file on disk did (see CheckExternalChange).
    private void ShowExternalResult(ExternalResult result)
    {
        switch (result.Outcome)
        {
            case ExternalOutcome.Reloaded:
                ShowMode(result.Focus);
                if (!result.Quiet && _controller.Message is { } reloaded)
                {
                    ShowMessage(reloaded, error: false);
                }

                break;
            case ExternalOutcome.KeptMine:
                UpdateTitle();
                ShowMessage("Kept your changes; Ctrl+S overwrites the file", error: false);
                break;
            case ExternalOutcome.KeptDeleted:
                UpdateTitle();
                ShowMessage(_controller.Message ?? "The file was deleted on disk", error: false);
                break;
            case ExternalOutcome.Close:
                Stop();
                break;
            case ExternalOutcome.Failed:
                UpdateTitle();
                ShowMessage(result.Error ?? "the file cannot be read", error: true);
                break;
        }
    }

    /// <summary>
    /// True when no inline editor is open, no save or close flow runs, no dialog of the window's tab is open (see <see cref="DialogScope"/>), and
    /// this window is the application's top runnable. A dialog, the multi-line editor, the add dialog and the picker are each a runnable on top
    /// of it, so none of them is interrupted by a reload. A hosted dialog is not the top runnable, so the tab's open dialogs are checked too.
    /// </summary>
    private bool IsIdle => !_flowing && !_tree.IsEditing && !_tableView.IsEditing
        && (EditorHost is null || _sessionActive) && IsTopRunnableAncestor() && DialogScope.Of(this)?.HasOpenDialog != true;

    private bool IsTopRunnableAncestor()
    {
        View? top = App?.TopRunnableView as View;
        for (View? view = this; view is not null; view = view.SuperView)
            if (view == top) return true;
        return false;
    }

    /// <summary>
    /// Runs a save or close flow, with the external check held off while it runs. The flow calls <paramref name="finished"/> once, at its end
    /// (which is after its questions are answered); <paramref name="done"/> then receives the result.
    /// </summary>
    private void InFlow<T>(Action<Action<T>> flow, Action<T> done)
    {
        _flowing = true;
        SessionChanged?.Invoke();
        try
        {
            flow(result =>
            {
                _flowing = false;
                SessionChanged?.Invoke();
                done(result);
            });
        }
        catch
        {
            _flowing = false;
            SessionChanged?.Invoke();
            throw;
        }
    }

    /// <summary>The question for a changed file. Keep mine is the default, and Esc keeps the document. <paramref name="answered"/> gets true for Reload.</summary>
    private void AskReloadOverMine(bool discardsText, Action<bool> answered)
    {
        string? warning = discardsText ? "Reloading discards the text you typed." : null;

        Confirm.Choose(Ui, this, "Changed on disk", Confirm.FileQuestion(_opened.Path, "The file changed on disk. Reload it or keep your changes?", warning), ["Keep mine", "Reload"], choice => answered(choice == 1));
    }

    /// <summary>The question for a deleted file. Keep is the default, and Esc keeps the document. <paramref name="answered"/> gets true for Keep.</summary>
    private void AskKeepDeleted(Action<bool> answered)
    {
        string? warning = _controller.IsDirty ? "Close discards your unsaved changes." : null;

        Confirm.Choose(Ui, this, "Deleted on disk", Confirm.FileQuestion(_opened.Path, "The file was deleted or moved on disk. Keep it or close it?", warning), ["Keep", "Close"], choice => answered(choice != 1));
    }

    // The timer runs while the window runs: it starts when the window starts running and stops when it stops.
    protected override void OnIsRunningChanged(bool newIsRunning)
    {
        base.OnIsRunningChanged(newIsRunning);
        if (newIsRunning)
        {
            _externalTimer = App?.AddTimeout(ExternalCheckInterval, OnExternalTick);
            if (_remote is not null)
            {
                _remoteTimer = App?.AddTimeout(RemoteCheckInterval, OnRemoteTick);
            }

            return;
        }

        StopExternalTimer();
        StopRemoteTimer();
    }

    protected override void Dispose(bool disposing)
    {
        _sessionDisposed = true;
        StopExternalTimer();
        StopRemoteTimer();
        _remote?.Dispose();
        base.Dispose(disposing);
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

    // ----- Remote schemas (S6) -----

    // The remote tick: the work that waits for the window to be idle (see CheckRemoteSchemas) is retried once a second.
    private bool OnRemoteTick()
    {
        if (Stopped)
        {
            return false;
        }

        CheckRemoteSchemas();
        return true;
    }

    private void StopRemoteTimer()
    {
        if (_remoteTimer is not null)
        {
            App?.RemoveTimeout(_remoteTimer);
            _remoteTimer = null;
        }
    }

    /// <summary>
    /// Runs the remote schema work that the window's idle state allows, and does nothing when it is not idle (an inline editor, a dialog or a
    /// save or close flow runs), in text mode, or without remote fetching; the remote tick calls it again. In order: a reload that a finished
    /// fetch asked for; the fetches of the missing documents of allowed hosts; a question for each host with no decision yet (Fetch, Not now,
    /// Never for this host), one at a time; and the revalidation of a stale cached schema of an allowed host, which does not ask anything.
    /// </summary>
    internal void CheckRemoteSchemas()
    {
        if (Stopped || _remote is null || _controller.Mode == EditMode.Text || !IsIdle)
        {
            return;
        }

        bool changed = false;
        if (_remote.TakeReloadPending())
        {
            ReloadSchema();
            changed = true;
        }

        CheckCurrent();
        changed |= StartAllowedFetches();
        AskUnansweredHosts(changed);
    }

    // Asks the question of each host with no decision, one at a time: the next is asked when the last is answered, while the window is still idle.
    // Then the revalidation of a stale cached schema, and the title. changed says whether anything changed before the questions.
    private void AskUnansweredHosts(bool changed)
    {
        if (IsIdle && !Stopped && NextUnansweredHost() is { } host)
        {
            AskAboutHost(host, () =>
            {
                StartAllowedFetches();
                AskUnansweredHosts(changed: true);
            });
            return;
        }

        if (IsIdle && !Stopped && _remote is not null && _schema.SchemaUri is { } root && IsRemoteHttp(root) && PolicyOf(root.Host) == HostPolicy.Allow
            && _remote.FirstStaleCheck(root) && _remote.Cache.TryRead(root) is { IsStale: true } stale)
        {
            _remote.StartRevalidation(root, stale);
        }

        if (changed)
        {
            UpdateTitle();
        }
    }

    // A reload with the new document, shown on the tree as a refresh is.
    private void ReloadSchema()
    {
        _schema.Reload();
        CheckCurrent();

        // The "not in the cache" or "fetching" message no longer holds once the schema is in.
        if (_schema.State == DocumentSchemaState.Ready)
        {
            ClearMessage();
        }

        if (_controller.Mode == EditMode.Tree)
        {
            Refresh(InTable ? null : _tree.CursorNode?.Path);
        }
    }

    // Starts the fetch of each missing document whose host is allowed and that is not fetched yet. Returns true when one started.
    private bool StartAllowedFetches()
    {
        bool started = false;
        foreach (Uri uri in _schema.MissingRemote.ToList())
        {
            if (IsFetchable(uri) && PolicyOf(uri.Host) == HostPolicy.Allow)
            {
                _remote!.StartFetch(uri, _controller.Document);
                started = true;
            }
        }

        return started;
    }

    // The host of the first missing document that has no decision yet, or null.
    private string? NextUnansweredHost() =>
        _schema.MissingRemote.Where(IsFetchable).Select(uri => uri.Host).FirstOrDefault(host => PolicyOf(host) == HostPolicy.Ask);

    // A missing document that may still be fetched: an http or https address, not pending, not started and not failed.
    private bool IsFetchable(Uri uri) =>
        IsRemoteHttp(uri) && !_remote!.IsPending(uri) && !_remote.HasStarted(uri) && !_remote.HasFailed(uri);

    private static bool IsRemoteHttp(Uri uri) => uri.Scheme is "http" or "https";

    // The decision for a host: the one the user made in this session, else the settings' remoteHosts entry, else none.
    private HostPolicy PolicyOf(string host)
    {
        if (_remote!.SessionPolicy(host) is { } chosen)
        {
            return chosen;
        }

        if (_schema.Settings.RemoteHosts.TryGetValue(host, out RemoteHostDecision decision))
        {
            return decision == RemoteHostDecision.Allow ? HostPolicy.Allow : HostPolicy.Deny;
        }

        return HostPolicy.Ask;
    }

    // The hosts of the missing documents that are not allowed, in the order they were asked for. Empty without remote fetching.
    private IReadOnlyList<string> DeniedHosts()
    {
        if (_remote is null)
        {
            return [];
        }

        return _schema.MissingRemote.Where(IsRemoteHttp).Select(uri => uri.Host).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(host => PolicyOf(host) == HostPolicy.Deny).ToList();
    }

    // The number of distinct hosts of the missing remote documents.
    private int RemoteHostCount() =>
        _schema.MissingRemote.Where(IsRemoteHttp).Select(uri => uri.Host).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    // True while a fetch of a document the current schema is missing runs: the title says so.
    private bool RemoteFetching() => _remote is not null && _schema.MissingRemote.Any(_remote.IsPending);

    /// <summary>The number of remote fetches and revalidations that run, for the tests.</summary>
    internal int RemoteFetchesRunning => _remote?.PendingCount ?? 0;

    /// <summary>
    /// The question for one host: Fetch (the default, since the user opened the file that needs it), Not now (this session only), or Never for
    /// this host (kept in the settings as deny). Fetch stores allow. Esc is Not now.
    /// </summary>
    // The answer is recorded when the question is answered (in the tab, see DialogScope); answered runs after it, also when the window was disposed
    // meanwhile, so the caller's loop stops there.
    private void AskAboutHost(string host, Action answered)
    {
        Confirm.Choose(Ui, this, FetchQuestionTitle, $"Fetch the schema from {host}?", ["Fetch", "Not now", "Never for this host"], answer =>
        {
            if (_sessionDisposed || _remote is null)
            {
                return;
            }

            RecordHostAnswer(host, answer);
            answered();
        });
    }

    private void RecordHostAnswer(string host, int? answer)
    {
        if (answer == 0)
        {
            _remote!.SetSessionPolicy(host, HostPolicy.Allow);
            if (StoreRemoteHost(host, RemoteHostDecision.Allow) is { } allowError)
            {
                ShowMessage("not kept in the settings, for this session only: " + allowError, error: true);
            }

            return;
        }

        _remote!.SetSessionPolicy(host, HostPolicy.Deny);
        string text = host + NotAllowedSuffix;
        _announced.Add(text);
        string? error = answer == 2 ? StoreRemoteHost(host, RemoteHostDecision.Deny) : null;
        ShowMessage(error is null ? text : $"{text}; not kept in the settings, for this session only: {error}", error is not null);
    }

    // Stores a host's decision in the settings file, and reads the file back so that the session has it. Returns the message of a failed write, or null.
    private string? StoreRemoteHost(string host, RemoteHostDecision decision)
    {
        CfgeditSettings current = _schema.Settings;
        string? error = current.SetRemoteHost(host, decision);
        if (error is null && current.FilePath is { } file)
        {
            _schema.UseSettings(CfgeditSettings.Load(file));
            SettingsChanged?.Invoke(_schema.Settings);
        }

        return error;
    }

    // Shows the outcome of a remote fetch or revalidation (on the UI thread), then the title; the reload, if one is due, waits for idle.
    private void OnRemoteSettled(string? message)
    {
        if (Stopped)
        {
            return;
        }

        if (message is not null)
        {
            ShowMessage(message, error: true);
        }

        UpdateTitle();
        CheckRemoteSchemas();
    }

    // ----- Quit -----

    // Ctrl+Q: the host quits in a tab. Nested, the unsaved-changes flow runs, and the window stops when it may be left.
    private void Quit()
    {
        if (EditorHost is not null)
        {
            EditorHost.Quit();
            return;
        }

        CloseOrKeep("Quit", outcome =>
        {
            if (outcome == CloseOutcome.Closed)
            {
                Stop();
            }
        });
    }

    // Ctrl+O: the host's file browser, in a tab. Nested, the host owns the file list, and the key does nothing.
    private void BrowseFiles() => EditorHost?.Browse();

    /// <summary>
    /// The unsaved-changes flow of a quit. Closed means the file may be left; otherwise the window stays, and a reload or a failed save is shown.
    /// </summary>
    private void CloseOrKeep(string action, Action<CloseOutcome> done)
    {
        // The controller reports a save that closed the file as Closed, the same as a discard, so the choice is noted to tell them apart.
        bool saveChosen = false;
        InFlow<CloseResult>(
            finished => _controller.CloseFlowThen(
                answer => AskUnsaved(action, choice =>
                {
                    saveChosen = choice == UnsavedChoice.Save;
                    answer(choice);
                }),
                AskExternalChange,
                ConfirmReload,
                AskUnparsedSave,
                finished),
            result =>
            {
                if (_sessionDisposed)
                {
                    done(result.Outcome);
                    return;
                }

                if (result.Outcome == CloseOutcome.Closed && saveChosen)
                {
                    Saved = true;
                }

                switch (result.Outcome)
                {
                    case CloseOutcome.Reloaded:
                        ShowMode(null);
                        ShowMessage("Reloaded", error: false);
                        break;
                    case CloseOutcome.Failed:
                        UpdateTitle();
                        ShowMessage(result.Error ?? "the file cannot be saved", error: true);
                        break;
                }

                SyncMode();
                done(result.Outcome);
            });
    }

    private void AskUnsaved(string action, Action<UnsavedChoice> answered)
    {
        Confirm.Choose(Ui, this, action, Confirm.FileQuestion(_opened.Path, "Save changes?", "Discard removes your unsaved edits."), ["Save", "Discard", "Cancel"], choice => answered(choice switch
        {
            0 => UnsavedChoice.Save,
            1 => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel,
        }));
    }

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

    private void ConfirmReload(Action<bool> answered) =>
        Confirm.Choose(Ui, this, "Reload", Confirm.FileQuestion(_opened.Path, "Reload anyway?", "Reloading discards the undo history."), ["Reload", "Cancel"], choice => answered(choice == 0));

    private void Stop()
    {
        if (EditorHost is not null && EditorSession is not null)
        {
            EditorHost.Close(EditorSession);
            return;
        }
        Stopped = true;
        // The fetches that run are cancelled, and their outcomes are not posted: quitting does not wait for the network.
        _remote?.Cancel();
        App?.RequestStop(this);
    }

    // ----- Document state on screen -----

    /// <summary>Shows the document after a change, and updates the title.</summary>
    private void Refresh(NodePath? focus)
    {
        if (InTable)
        {
            RefreshTable(focus);
            return;
        }

        _tree.SetDocument(_controller.Document, focus);
        _search.OnDocumentChanged();
        UpdateTitle();
    }

    // The title, with the schema's fragment after the format (app.json* [json] schema: app ✗ 2 ! 1). The fragment is empty in text mode. Hosted, the
    // host's name is appended after an em dash (app.json [json] schema: cmdr — cmdr).
    private void UpdateTitle()
    {
        if (EditorHost is not null)
        {
            string text = (_controller.Text ?? _controller.Document.Source).Text;
            bool dirty = _controller.IsDirty;
            if (_sessionText != text)
            {
                _sessionText = text;
                SessionRevision++;
                SessionChanged?.Invoke();
            }
            if (_sessionDirty != dirty)
            {
                _sessionDirty = dirty;
                SessionChanged?.Invoke();
            }
        }
        string schema = SyncSchema();
        string mode = _table is not null ? $" [table {TablePath()}]"
            : _controller.Mode == EditMode.Tree ? string.Empty
            : " [text]";
        string info = $"[{_controller.File.Format.Name}]{mode}";
        _titleInfo = schema.Length == 0 ? info : $"{info} {schema}";
        _titleBar.SetTitle(NameText, Hosted ? $" {_titleInfo} — {_hostName}" : $" {_titleInfo}");
        ShowTitleInfo();
    }

    // In a tab the title bar is hidden: the information is the detail line's right part, and the line cuts it as it cuts the message line's. Embedded,
    // the file's label comes first, with two spaces before the information. In text mode the caret's place follows the information, with two spaces.
    // Nested, the title bar shows the caret's place as its position, and the detail line has no right part.
    private void ShowTitleInfo()
    {
        string position = TextPosition();
        if (EditorHost is null)
        {
            _titleBar.SetPosition(position);
            _detail.SetInfo(string.Empty);
            return;
        }

        string info = position.Length == 0 ? _titleInfo : $"{_titleInfo}  {position}";
        _detail.SetInfo(_fileLabel is null ? info : $"{_fileLabel}  {info}");
    }

    // The caret's place in text mode, as mdedit's edit mode shows it: the line and the column, then the line count. Empty in the tree and the table.
    private string TextPosition()
    {
        if (_controller.Mode != EditMode.Text || _textView.Document is not { } document)
        {
            return string.Empty;
        }

        var caret = document.GetLocation(_textView.CaretOffset);
        return $"{caret.Line}:{caret.Column}  {LineCountText(document.LineCount)}";
    }

    /// <summary>The line count as the status shows it: <c>1 line</c> for one line, else <c>n lines</c>.</summary>
    private static string LineCountText(int lines) => lines == 1 ? "1 line" : $"{lines} lines";

    // ----- Messages -----

    /// <summary>Shows a message on the detail line, and starts its expiry. A newer message replaces it and restarts the expiry.</summary>
    private void ShowMessage(string text, bool error)
    {
        _cancelExpiry?.Invoke();
        _detail.ShowMessage(text, error);
        _cancelExpiry = _schedule(MessageDuration, ExpireMessage);
    }

    /// <summary>Clears the message on the next key, or at its expiry. The detail line comes back, and the hints are shown again.</summary>
    private void ClearMessage()
    {
        if (!_detail.HasMessage)
        {
            return;
        }

        _cancelExpiry?.Invoke();
        _cancelExpiry = null;
        _detail.ClearMessage();
        InvalidateHints();
    }

    private void ExpireMessage()
    {
        _cancelExpiry = null;
        _detail.ClearMessage();
        InvalidateHints();
    }

    /// <summary>The hints are cached by their text. A message's end clears the cache, so that the hints are drawn again (the 06-06 lesson).</summary>
    private void InvalidateHints()
    {
        _shownHints = null;
        ShowHints();
    }

    private void ShowHints()
    {
        Hint hint = _controller.Mode == EditMode.Text
            ? CfgeditHints.TextMode
            : InTable
                ? (_tableView.IsEditing ? (SuggestionsAvailable() ? CfgeditHints.TableEditingWithSuggestions : CfgeditHints.TableEditing) : CfgeditHints.Table)
                : _tree.IsEditing ? (SuggestionsAvailable() ? CfgeditHints.EditingWithSuggestions : CfgeditHints.Editing)
                : TreeHint();
        // The right part is the palette's key and the quit key, or the quit key alone while a field is open (the palette is not available then).
        Hint right = FieldOpen
            ? Hosted ? CfgeditHints.HostedQuit(_hostName!) : CfgeditHints.Quit
            : Hosted ? CfgeditHints.HostedRight(_hostName!)
            : Embedded ? CfgeditHints.EmbeddedRight(_backTo!)
            : CfgeditHints.Right;
        string shown = $"{hint.Text}\n{right.Text}";
        if (shown == _shownHints)
        {
            return;
        }

        _shownHints = shown;
        _hints.Show(hint, right);
    }

    // ----- Values of a schema: choices, suggestions, the live warning and help (S3) -----

    // The messages of the value and help keys. The text is the one the user is shown, so the tests compare it exactly.
    private const string NoSuggestions = "no suggestions";
    private const string NoSchemaMessage = "no schema";
    private const string NothingToSay = "the schema says nothing about this";

    /// <summary>
    /// The allowed scalar values of a part's value, with their descriptions, from the schema. Empty for a part that is not the value of a scalar (JSON,
    /// YAML or TOML), and when the schema allows no scalar for it (no Ready schema included).
    /// </summary>
    private IReadOnlyList<ValueChoice> ScalarChoicesOf(DocNode node, DocPart part)
    {
        if (XmlValueHelp(node, part) is { } xmlHelp)
        {
            return ValueRows.XmlScalars(xmlHelp);
        }

        if (part.Kind != PartKind.Value || SchemaKindOf(node, part) is not { } kind || kind is JsonValueKind.Object or JsonValueKind.Array)
        {
            return [];
        }

        return HelpOf(node.Path) is { } help ? ValueRows.Scalars(help) : [];
    }

    /// <summary>The suggestions of a part's value (the allowed values, the examples and the default), from the schema. Empty when there are none.</summary>
    private IReadOnlyList<ValueChoice> SuggestionsOf(DocNode node, DocPart part)
    {
        if (XmlValueHelp(node, part) is { } xmlHelp)
        {
            return ValueRows.XmlSuggestions(xmlHelp);
        }

        if (part.Kind != PartKind.Value || SchemaKindOf(node, part) is null)
        {
            return [];
        }

        return HelpOf(node.Path) is { } help ? ValueRows.Suggestions(help) : [];
    }

    /// <summary>
    /// The XSD help of an XML value part: an attribute's value, or the text of an element. Null for any other part or document, and when the
    /// schema is not an XSD that is Ready (no guide).
    /// </summary>
    private SchemaHelp? XmlValueHelp(DocNode node, DocPart part)
    {
        if (node.Kind != NodeKind.XmlElement || part.Kind is not (PartKind.AttributeValue or PartKind.Text))
        {
            return null;
        }

        return XmlGuideNow() is { } xml ? xml.Help(node.Path, part.Kind, part.AttributeIndex) : null;
    }

    /// <summary>
    /// The XSD guide of the XML document as it is now, after the check (so the schema is the one chosen for it). Null in text mode, for a document
    /// that is not XML, and unless the schema is Ready and an XSD.
    /// </summary>
    private XmlSchemaGuide? XmlGuideNow()
    {
        if (_controller.Mode == EditMode.Text || _controller.Document.Format is not XmlFormat)
        {
            return null;
        }

        CheckCurrent();
        return _schema.XmlGuide(_controller.Document);
    }

    /// <summary>
    /// The help of a place and a part: an XML part's from the XSD guide (an element's name, its end name and its text, or an attribute's name and
    /// value); any other part's is the place's help (<see cref="HelpOf"/>).
    /// </summary>
    private SchemaHelp? HelpOfPart(NodePath path, DocPart? part)
    {
        if (part is not null && _controller.Document.Format is XmlFormat)
        {
            XmlSchemaGuide? xml = XmlGuideNow();
            return xml?.Help(path, part.Kind, part.AttributeIndex);
        }

        return HelpOf(path);
    }

    /// <summary>The kind a value choice list compares the current value with: a string for an XML value, else the JSON-like kind of the value.</summary>
    private JsonValueKind? ChoiceKindOf(DocNode node, DocPart part) =>
        XmlValueHelp(node, part) is not null ? JsonValueKind.String : SchemaKindOf(node, part);

    /// <summary>
    /// The schema's kind of a node's value: the JSON kind, or a YAML or TOML scalar's kind as the schema sees it (see <see cref="FormatKinds"/>). The
    /// part is the value's; a node's other parts have no kind here.
    /// </summary>
    private JsonValueKind? SchemaKindOf(DocNode node, DocPart part) =>
        part.Kind == PartKind.Value ? FormatKinds.SchemaKindOf(node, part.Value) : null;

    /// <summary>
    /// The schema's help for the place of a path, from the guide of the root that holds it. Null when there is no guide (no Ready schema, or a
    /// format with no instance view), or the path names no place of the instance.
    /// </summary>
    private SchemaHelp? HelpOf(NodePath path) =>
        GuideAt(path) is { } at ? at.Guide.Help(at.Pointer) : null;

    /// <summary>
    /// The node and part that the open inline field edits: the tree's cursor, or the table's cell when the cell has a part. Null when no field is open,
    /// or the cell is missing.
    /// </summary>
    private (DocNode Node, DocPart Part)? FieldTarget()
    {
        if (InTable)
        {
            if (_table is null || !_tableView.IsEditing || _tableView.CursorColumn < 0)
            {
                return null;
            }

            TableCell cell = _table.Cell(_tableView.CursorRow, _tableView.CursorColumn);
            return cell.Node is { } cellNode && cell.Part is { } cellPart ? (cellNode, cellPart) : null;
        }

        return _tree.IsEditing && _tree.CursorNode is { } node && _tree.CursorDocPart is { } part ? (node, part) : null;
    }

    private string? FieldTextOf() => InTable ? _tableView.EditorText : _tree.EditorText;

    private void SetFieldText(string text)
    {
        if (InTable)
        {
            _tableView.SetEditorText(text);
            return;
        }

        _tree.SetEditorText(text);
    }

    private bool SuggestionsAvailable() => FieldTarget() is { } target && SuggestionsOf(target.Node, target.Part).Count > 0;

    /// <summary>
    /// Enter or F2 on a scalar the schema allows values for: the choice list, with each value's description, the current value selected, and
    /// <c>Edit as text…</c> last. Enter on a value calls <paramref name="commit"/> with it (once); <c>Edit as text…</c> calls
    /// <paramref name="editAsText"/>; Esc does nothing. Nothing changes in the document until a choice is committed.
    /// </summary>
    private void ChooseValue(DocNode node, DocPart part, IReadOnlyList<ValueChoice> choices, Action<ValueChoice> commit, Action editAsText)
    {
        var rows = choices.Select(choice => ValueRows.Row(choice)).ToList();
        rows.Add(new ListRow(ValueRows.EditAsText, Dim: false, Extra: true));
        int current = ValueRows.IndexOf(choices, ChoiceKindOf(node, part), part.Value);

        // The list is in the window's tab: the value is committed, or the editor opened, when it is answered.
        ListRowsDialog.Ask(Ui, this, PathText.Format(_controller.Document, node, part), rows, Math.Max(0, current), picked =>
        {
            if (_sessionDisposed || picked is not int chosen)
            {
                return;
            }

            if (chosen == choices.Count)
            {
                editAsText();
                return;
            }

            commit(choices[chosen]);
        });
    }

    /// <summary>
    /// Commits a value choice on a tree part, as one edit: the same kind sets the text (a string or a number), another kind changes the type. A
    /// true, false or null chosen again is the value it is, and changes nothing.
    /// </summary>
    private void CommitTreeChoice(DocNode node, DocPart part, ValueChoice choice)
    {
        if (_controller.Document.Format is XmlFormat)
        {
            // An XML value is text: the choice's text is the value as written, whatever the schema's kind is.
            string? xmlError = SetValue(node.Path, part, choice.FieldText, out NodePath? xmlFocus);
            if (xmlError is not null)
            {
                ShowMessage(xmlError, error: true);
            }
            else if (xmlFocus is not null)
            {
                Refresh(xmlFocus);
            }

            return;
        }

        if (_controller.Document.Format is YamlFormat or TomlFormat)
        {
            if (IsTomlNull(choice))
            {
                ShowMessage(FormatSkeletons.TomlNoNull, error: false);
            }
            else if (FormatChoiceOp(node, part, choice) is { } formatOp)
            {
                ApplyAndShow(formatOp, node.Path);
            }

            return;
        }

        if (choice.Kind == node.JsonKind)
        {
            if (choice.Kind is JsonValueKind.String or JsonValueKind.Number)
            {
                string? error = SetValue(node.Path, part, choice.FieldText, out NodePath? focus);
                if (error is not null)
                {
                    ShowMessage(error, error: true);
                }
                else if (focus is not null)
                {
                    Refresh(focus);
                }
            }

            return;
        }

        ApplyAndShow(new ChangeJsonType(node.Path, choice.Kind, ChoiceValueText(choice)), node.Path);
    }

    /// <summary>The same as <see cref="CommitTreeChoice"/>, for a table cell.</summary>
    private void CommitTableChoice(int row, int column, ValueChoice choice)
    {
        TableModel table = _table!;
        if (_controller.Document.Format is XmlFormat)
        {
            // As the tree's choice: an XML value is the text as written.
            if (SetTableCell(row, column, choice.FieldText) is { } xmlError)
            {
                ShowMessage(xmlError, error: true);
            }

            return;
        }

        if (_controller.Document.Format is YamlFormat or TomlFormat)
        {
            TableCell cell = table.Cell(row, column);
            if (IsTomlNull(choice))
            {
                ShowMessage(FormatSkeletons.TomlNoNull, error: false);
            }
            else if (cell.Node is { } cellNode && cell.Part is { } cellPart && FormatChoiceOp(cellNode, cellPart, choice) is { } formatOp)
            {
                ApplyTableOp(formatOp);
            }

            return;
        }

        JsonValueKind? current = table.Cell(row, column).Node?.JsonKind;
        if (choice.Kind == current)
        {
            if (choice.Kind is JsonValueKind.String or JsonValueKind.Number && SetTableCell(row, column, choice.FieldText) is { } error)
            {
                ShowMessage(error, error: true);
            }

            return;
        }

        EditOp op;
        try
        {
            op = table.EditCell(row, column, choice.Kind, ChoiceValueText(choice));
        }
        catch (CfgeditException ex)
        {
            ShowMessage(ex.Message, error: true);
            return;
        }

        ApplyTableOp(op);
    }

    /// <summary>
    /// The edit that commits a value choice on a YAML or TOML scalar, or null when the value is what it is already. The same kind (a string, a
    /// number, a boolean) sets the text; another kind is a type change, as the type menu makes it. TOML integer or float is the choice's text: a
    /// number with a fraction or an exponent is a float, and an integral number stays a float when the value is one. TOML has no null, so a null
    /// choice is not offered by a TOML schema (it changes nothing here).
    /// </summary>
    private EditOp? FormatChoiceOp(DocNode node, DocPart part, ValueChoice choice)
    {
        if (_controller.Document.Format is YamlFormat)
        {
            YamlNewKind? yamlTarget = choice.Kind switch
            {
                JsonValueKind.String => YamlNewKind.String,
                JsonValueKind.Number => YamlNewKind.Number,
                JsonValueKind.True or JsonValueKind.False => YamlNewKind.Boolean,
                JsonValueKind.Null => YamlNewKind.Null,
                _ => null,
            };
            if (yamlTarget is not { } yaml)
            {
                return null;
            }

            if (yaml == CurrentYamlKind(node))
            {
                return SameKindChoiceOp(node, part, choice, yaml == YamlNewKind.Null ? null : choice.FieldText);
            }

            string? yamlText = yaml switch
            {
                YamlNewKind.Boolean => choice.Kind == JsonValueKind.True ? "true" : "false",
                YamlNewKind.String or YamlNewKind.Number => choice.FieldText,
                _ => null,
            };
            return new ChangeYamlType(node.Path, yaml, yamlText);
        }

        TomlNewKind current = CurrentTomlKind(node);
        TomlNewKind? tomlTarget = choice.Kind switch
        {
            JsonValueKind.String => TomlNewKind.String,
            JsonValueKind.Number => NumberKindOf(choice.FieldText, current),
            JsonValueKind.True or JsonValueKind.False => TomlNewKind.Boolean,
            _ => null,
        };
        if (tomlTarget is not { } toml)
        {
            return null;
        }

        if (toml == current)
        {
            return SameKindChoiceOp(node, part, choice, toml == TomlNewKind.Float ? FloatTextOf(choice.FieldText) : choice.FieldText);
        }

        string? tomlText = toml switch
        {
            TomlNewKind.Boolean => choice.Kind == JsonValueKind.True ? "true" : "false",
            TomlNewKind.Float => FloatTextOf(choice.FieldText),
            _ => choice.FieldText,
        };
        return new ChangeTomlType(node.Path, toml, tomlText);
    }

    // The same kind of a choice: a boolean is set when its value differs; a text (the choice's, in the form the kind takes) is set when it differs.
    private EditOp? SameKindChoiceOp(DocNode node, DocPart part, ValueChoice choice, string? text)
    {
        if (choice.Kind is JsonValueKind.True or JsonValueKind.False)
        {
            return SchemaKindOf(node, part) == choice.Kind ? null : new SetPart(node.Path, part.Kind, -1, choice.Kind == JsonValueKind.True ? "true" : "false");
        }

        if (text is null || part.Value == text)
        {
            return null;
        }

        return new SetPart(node.Path, part.Kind, -1, text);
    }

    // A null choice in a TOML document: TOML cannot write it, so the choice is refused with the message the adds give.
    private bool IsTomlNull(ValueChoice choice) => choice.Kind == JsonValueKind.Null && _controller.Document.Format is TomlFormat;

    // The TOML kind of a number choice: a float when its text has a fraction or an exponent, a float too when the value is one already, else an integer.
    private static TomlNewKind NumberKindOf(string text, TomlNewKind current) =>
        IsFloatText(text) || current == TomlNewKind.Float ? TomlNewKind.Float : TomlNewKind.Integer;

    // A TOML float's text: it has a fraction or an exponent, so an integral number gets ".0".
    private static string FloatTextOf(string text) => IsFloatText(text) ? text : text + ".0";

    private static bool IsFloatText(string text) => text.Contains('.', StringComparison.Ordinal) || text.Contains('e', StringComparison.Ordinal)
        || text.Contains('E', StringComparison.Ordinal);

    // The value text a change of kind takes: a string or a number as its text, nothing for true, false and null.
    private static string? ChoiceValueText(ValueChoice choice) =>
        choice.Kind is JsonValueKind.String or JsonValueKind.Number ? choice.FieldText : null;

    /// <summary>
    /// Ctrl+Space in the open field: the list of the value's suggestions (the allowed values, the examples and the default). Enter on one replaces the
    /// field's text and keeps the field open, uncommitted. With no suggestions, the message says so and the field is unchanged.
    /// </summary>
    private void SuggestForField()
    {
        var target = FieldTarget();
        IReadOnlyList<ValueChoice> suggestions = target is { } field ? SuggestionsOf(field.Node, field.Part) : [];
        if (target is not { } current || suggestions.Count == 0)
        {
            ShowMessage(NoSuggestions, error: false);
            return;
        }

        var rows = suggestions.Select(choice => ValueRows.Row(choice)).ToList();

        // The list is in the window's tab, over the open field: the field takes the suggestion when it is answered, if it is still open.
        ListRowsDialog.Ask(Ui, this, PathText.Format(_controller.Document, current.Node, current.Part), rows, 0, picked =>
        {
            if (!_sessionDisposed && picked is int chosen && FieldTarget() is not null)
            {
                SetFieldText(suggestions[chosen].FieldText);
            }
        });
    }

    /// <summary>
    /// Restarts the live check of the open field: it runs <see cref="LiveCheckDelay"/> after the last keystroke, so a run of keys is checked once. Nothing
    /// is scheduled unless the field edits a JSON string or number and the schema is Ready. Closing the field cancels it.
    /// </summary>
    private void ScheduleLiveCheck()
    {
        CancelLiveCheck();
        if (FieldTarget() is { } target && LiveCheckApplies(target.Node, target.Part))
        {
            _cancelLiveCheck = _schedule(LiveCheckDelay, RunLiveCheck);
        }
    }

    private void CancelLiveCheck()
    {
        _cancelLiveCheck?.Invoke();
        _cancelLiveCheck = null;
    }

    private bool LiveCheckApplies(DocNode node, DocPart part)
    {
        // An XML attribute's value and a text are checked as they are typed, when the schema is an XSD.
        if (_controller.Document.Format is XmlFormat)
        {
            bool xmlText = part.Kind == PartKind.Text && node.Kind is (NodeKind.XmlElement or NodeKind.XmlText or NodeKind.XmlCData);
            bool xmlValue = part.Kind == PartKind.AttributeValue && node.Kind == NodeKind.XmlElement;
            if (!xmlText && !xmlValue)
            {
                return false;
            }

            CheckCurrent();
            return _schema.State == DocumentSchemaState.Ready;
        }

        // A text or a number is checked as it is typed: a YAML or TOML date-time is not (its text is not a string value to be typed).
        bool typed = node.Kind switch
        {
            NodeKind.YamlScalar => node.YamlKind is YamlValueKind.String or YamlValueKind.Integer or YamlValueKind.Float,
            NodeKind.TomlScalar => node.TomlKind is TomlValueKind.String or TomlValueKind.Integer or TomlValueKind.Float,
            _ => node.JsonKind is JsonValueKind.String or JsonValueKind.Number,
        };
        if (part.Kind != PartKind.Value || !typed)
        {
            return false;
        }

        CheckCurrent();
        return _schema.State == DocumentSchemaState.Ready;
    }

    /// <summary>
    /// The check of the typed text, after the debounce. The field's text is applied to a copy of the document, which the controller does not change,
    /// and the copy is checked with the schema: the first diagnostic on the node shows as <c>! message</c> in the detail line's row. A text that does not
    /// parse as the value's kind shows the edit's own error instead, as Enter would. The check is a preview (see <see cref="SchemaSession.Preview"/>):
    /// the session's choice, cache and state stay those of the document, so the marks and the title are not affected.
    /// </summary>
    private void RunLiveCheck()
    {
        _cancelLiveCheck = null;
        if (FieldTarget() is not { } target || !LiveCheckApplies(target.Node, target.Part))
        {
            return;
        }

        (DocNode node, DocPart part) = target;
        ClearMessage();
        ConfigDocument document = _controller.Document;
        ConfigDocument typed;
        try
        {
            typed = document.Apply(new SetPart(node.Path, part.Kind, part.AttributeIndex, FieldTextOf() ?? string.Empty)).Document;
        }
        catch (CfgeditException ex)
        {
            _detail.ShowMessage(ex.Message, error: true);
            return;
        }

        // The preview keeps the session's cache, choice and state, so the document's own check is not run again afterwards.
        SchemaValidation validation = _schema.Preview(_opened.Path, typed);
        IReadOnlyList<Problem> onNode = ProblemMarks.Build(typed, validation).On(node.Path);

        // An XML node has a part of each kind per attribute, so the warning is the one on the edited part (the attribute's own).
        Problem? problem = document.Format is XmlFormat ? onNode.FirstOrDefault(found => ProblemMarks.Concerns(found, part)) : onNode.FirstOrDefault();
        string? warning = problem?.Message;
        if (warning is not null)
        {
            _detail.ShowMessage("! " + warning, error: false);
        }
    }

    /// <summary>
    /// F1 and <c>?</c>: the help of the focused place (in the table, of the focused cell, or of the row on the index column), in <see cref="HelpDialog"/>.
    /// The help of a value the schema describes (see <see cref="ValueChoiceOf"/>) is the value and its description; any other place's is the schema's
    /// title and description, type, allowed values with their descriptions, default, examples, constraints and flags, and where the schema says it.
    /// With no schema, the message is <c>no schema</c>; with no help for the place, <c>the schema says nothing about this</c>.
    /// </summary>
    private void ShowHelp()
    {
        CheckCurrent();
        if (_schema.State != DocumentSchemaState.Ready)
        {
            ShowMessage(NoSchemaMessage, error: false);
            return;
        }

        NodePath? path = InTable ? CursorCellPath() : _tree.CursorNode?.Path;
        if (path is null)
        {
            ShowMessage(NothingToSay, error: false);
            return;
        }

        string title = _controller.Document.Resolve(path) is { } node ? PathText.Format(_controller.Document, node, null) : "Help";
        (DocNode? focusedNode, DocPart? part) = FocusedPlace();
        if (ValueChoiceOf(focusedNode, part) is { } choice && choice.Description is { } description)
        {
            HelpDialog.Show(Ui, this, title, width => HelpContent.ValueLines(choice.Display, description, width));
            return;
        }

        SchemaHelp? help = HelpOfPart(path, part);
        if (help is null || HelpContent.IsEmpty(help))
        {
            ShowMessage(NothingToSay, error: false);
            return;
        }

        HelpDialog.Show(Ui, this, title, width => HelpContent.Lines(help, width));
    }

    /// <summary>True while F1 has something to show: a Ready schema with a guide (a JSON document, or an XML document with an XSD).</summary>
    private bool HelpAvailable()
    {
        CheckCurrent();
        return _schema.State == DocumentSchemaState.Ready && _controller.Mode != EditMode.Text
            && (_controller.Document.Format is XmlFormat || InstanceView.Roots(_controller.Document).Count > 0);
    }

    /// <summary>
    /// The node and part the cursor is on: the tree's cursor node and part, or in the table the focused cell's node and part. Both are null on the
    /// row's index column, where the focus is the row, and for a missing cell.
    /// </summary>
    private (DocNode? Node, DocPart? Part) FocusedPlace()
    {
        if (!InTable)
        {
            return (_tree.CursorNode, _tree.CursorDocPart);
        }

        int column = _tableView.CursorColumn;
        if (_table is null || column < 0)
        {
            return (null, null);
        }

        TableCell cell = _table.Cell(_tableView.CursorRow, column);
        return (cell.Node, cell.Part);
    }

    /// <summary>The tree's hints: the problems' F8 and the help's F1, each at the end of the left part when it applies.</summary>
    private Hint TreeHint()
    {
        (bool problems, bool help, bool table) = TreeFlags();
        if (Hosted)
        {
            return CfgeditHints.Hosted(problems, help, table);
        }

        return Embedded ? CfgeditHints.Embedded(problems, help, table, _browseHint) : CfgeditHints.Tree(problems, help, table);
    }

    /// <summary>
    /// What the tree's hints and palette depend on: the document has schema problems, the schema can say what it knows about the place (Help),
    /// and the cursor's node can be shown as a table.
    /// </summary>
    private (bool Problems, bool Help, bool Table) TreeFlags()
    {
        bool problems = CheckCurrent() is { All.Count: > 0 };
        bool help = HelpAvailable();
        bool table = _tree.CursorNode is { } node && HasTable(node);
        return (problems, help, table);
    }

    /// <summary>
    /// The commands the palette lists now: those of text mode, of the table editor, or of the tree with the flags of its hints (see
    /// <see cref="TreeFlags"/>). The one chosen runs as its key does, once the palette has closed.
    /// </summary>
    private IReadOnlyList<PaletteCommand> PaletteCommands()
    {
        if (_controller.Mode == EditMode.Text)
        {
            return CfgeditHints.TextCommands(_hostName, _backTo, CopyFilePath, _browseName);
        }

        if (InTable)
        {
            return CfgeditHints.TableCommands(HelpAvailable(), _hostName, _backTo, CopyFilePath, _browseName);
        }

        (bool problems, bool help, bool table) = TreeFlags();
        return CfgeditHints.TreeCommands(_hostName, _backTo, problems, help, table, xml: _controller.Document.Format is XmlFormat, copyFilePath: CopyFilePath, browseName: _browseName);
    }

    /// <summary>
    /// Ctrl+P: shows the command palette over the window, and runs the command chosen. While the search field has the focus, the focus first
    /// goes to the content of its search (the tree, or the text in text mode), so the commands are that content's and the chosen key does not type
    /// into the field; cancelling gives the focus back to the field.
    /// </summary>
    private void ShowPalette()
    {
        if (_controller.Mode == EditMode.Text)
        {
            CommandPalette.Show(Ui, _textSearch.Bar, () => _textView.SetFocus(), PaletteCommands);
            return;
        }

        CommandPalette.Show(Ui, _search.Bar, ((ISearchHost)this).FocusTree, PaletteCommands);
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
