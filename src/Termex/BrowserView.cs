using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex;

/// <summary>
/// A browser tab or a temporary browser above a document. Each pane has its path, its list and its find row. The
/// commands, the menus and the file operations act on the active pane, which is the one that last had the focus. Files are opened and tabs
/// selected through the host, which owns the documents.
/// </summary>
/// <remarks>
/// A pane handles the keys of its own parts. This view handles the keys the parts leave to it: the split, the switch between the lists, and the
/// commands. Only permanent tabs support splits and file management.
/// </remarks>
internal sealed partial class BrowserView : View
{
    private readonly IApplication _app;
    private readonly IBrowserHost _host;
    // The columns after the name, in the formats the host keeps. A choice of a format replaces them in every pane.
    private IReadOnlyList<FileListColumn> _columns;
    private readonly List<BrowserPane> _panes = [];
    private readonly View _divider;
    private readonly HintsLine _hints;
    internal static readonly Key ServersKey = Key.L.WithCtrl.WithShift;
    private Hint? _serversHint;
    private bool _isTemporary;

    internal bool IsTemporary
    {
        get => _isTemporary;
        set
        {
            _isTemporary = value;
            ShowHints();
        }
    }

    private BrowserCopyTarget? _copyTarget;

    /// <summary>Where Alt+C of a temporary browser copies the entries, or null when it has no such key.</summary>
    internal BrowserCopyTarget? CopyTarget
    {
        get => _copyTarget;
        set
        {
            _copyTarget = value;
            ShowHints();
        }
    }

    internal void ShowServerCount(int count)
    {
        _serversHint = count > 0 ? KeyHints.Bound(ServersKey, $"^⇧L Servers ({count})") : null;
        ShowHints();
    }
    private BrowserPane _active;
    private string _startFolder;
    private string? _startFile;
    // The folder and the Find in files text that the host was told last (see ReportFolder).
    private (string Folder, string? Search) _reportedLabel;
    private bool _activated;
    private View? _focusOnActivate;

    /// <summary>
    /// Asks for a name, in the browser's tab: the title, the text it starts with, and the callback that receives the name, or null when cancelled.
    /// Replaced by tests.
    /// </summary>
    internal Action<string, string, Action<string?>> AskName { get; set; }

    /// <summary>Asks for a path and creation options; replaced by tests.</summary>
    internal Action<string, string, string[], BrowserPathDialog.Answer, Action<BrowserPathDialog.Answer?>> AskPath { get; set; }

    /// <summary>
    /// Asks a question with buttons, the first being the default, in the browser's tab: the title, the message, the buttons, and the callback that
    /// receives the index of the button, or null when cancelled. Replaced by tests.
    /// </summary>
    internal Action<string, IReadOnlyList<DialogField>, string[], Action<int?>> Choose { get; set; }

    /// <summary>Reads an archive for Extract. Null reads it with <see cref="ArchiveContents.Read"/>; a test replaces it.</summary>
    internal Func<string, CancellationToken, ArchiveContents>? ReadArchive { get; set; }

    /// <summary>Why an item cannot go to the Trash, or null when it can. Its exceptions are no warning. Replaced by tests.</summary>
    internal Func<string, string?> TrashUnavailable { get; set; } = TrashBin.Unavailable;

    /// <summary>Reads the details of the entries of the lists. Called off the UI thread. Replaced by tests.</summary>
    internal Func<FolderEntry, FileDetails> ReadDetails { get; set; } = FileDetailsReader.Read;

    /// <summary>Removes a file's download mark, and returns why it could not (see <see cref="FileUnblocker"/>). Replaced by tests.</summary>
    internal Func<string, string?> UnblockFile { get; set; } = FileUnblocker.Unblock;

    // Read by the work off the UI thread, whose result a disposed view drops.
    private volatile bool _disposed;

    /// <summary>Shows a context menu beside an anchor. Replaced by tests.</summary>
    internal Action<System.Drawing.Rectangle, IReadOnlyList<PaletteCommand>[]> ShowMenu { get; set; }

    /// <summary>Shows the command palette. Replaced by tests.</summary>
    internal Action<IReadOnlyList<PaletteCommand>> ShowPalette { get; set; }

    /// <summary>Creates the browser. It shows nothing until it is activated.</summary>
    /// <param name="app">The application.</param>
    /// <param name="host">The workspace's services.</param>
    /// <param name="startFolder">The folder shown on the first activation, unless a file is revealed first.</param>
    public BrowserView(IApplication app, IBrowserHost host, string startFolder)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(host);
        _app = app;
        _host = host;
        _columns = FileListColumns.ForThisSystem(formats: host.Formats);
        _startFolder = Path.GetFullPath(startFolder);
        AskName = (title, initial, done) => TextInputDialog.Ask(app, this, title, initial, done);
        AskPath = (title, folder, buttons, initial, done) => BrowserPathDialog.Ask(app, this, title, folder, buttons, initial, done);
        Choose = (title, message, choices, chosen) => Confirm.Choose(app, this, title, message, choices, chosen);
        ShowMenu = (anchor, groups) => CommandPalette.ShowContext(app, anchor, groups);
        ShowPalette = commands => CommandPalette.Show(app, commands);
        CanFocus = true;
        X = 0;
        Y = 0;
        Width = Dim.Fill();
        Height = Dim.Fill();

        // The hints come first, so that the first pane can follow its find bar.
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        BrowserPane first = CreatePane();
        _panes.Add(first);
        _active = first;
        first.SetPathText(_startFolder);

        _divider = new BrowserDivider { X = Pos.Right(first), Y = 0, Width = 1, Height = Dim.Fill(1), Visible = false };
        _hints.ViewportChanged += (_, _) => ShowHints();
        ShowHints();

        Add(first, _divider, _hints);
        LayoutPanes();
        UpdateDimming();
    }

    /// <summary>The folder shown by the active pane, or the folder that will be shown before the first activation.</summary>
    public string Folder => _active.List.Folder.Length > 0 ? _active.List.Folder : _startFolder;

    /// <summary>The path of the cursor's entry in the active pane, or null when no row is shown.</summary>
    public string? CurrentPath => _active.IsPreviewing ? _active.PreviewPath : _active.List.Current?.FullPath;

    /// <summary>The pane that has the focus, or had it last. The commands act on it.</summary>
    internal BrowserPane Active => _active;

    /// <summary>The other pane of a split, or null when the browser shows one pane.</summary>
    internal BrowserPane? Other => _panes.Count < 2 ? null : _panes.Single(pane => pane != _active);

    /// <summary>Shows the folder of a path with the path's entry selected. Before the first activation the path is remembered instead.</summary>
    /// <param name="path">A file or a folder.</param>
    public void Reveal(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!_activated)
        {
            StartAt(path);
            return;
        }

        _active.List.Reveal(path);
    }

    /// <summary>Remembers the file to show on the first activation: its folder is shown with it selected.</summary>
    /// <param name="file">A file path.</param>
    public void StartAt(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_activated)
        {
            _active.List.Reveal(file);
            return;
        }

        _startFile = Path.GetFullPath(file);
        _startFolder = Path.GetDirectoryName(_startFile) ?? _startFolder;
        _active.SetPathText(Folder);
    }

    /// <summary>
    /// Shows the browser. The first time it lists the start folder, or the file revealed before; later it reads the folders of both panes again. The
    /// focus goes back to the part that had it when the browser was left, else to the active list.
    /// </summary>
    public void Activate()
    {
        if (!_activated)
        {
            _activated = true;
            if (_pendingSession is { } session) ActivateSession(session);
            else if (_startFile is { } file)
            {
                _startFile = null;
                _active.List.Reveal(file);
            }
            else
            {
                _active.List.Open(_startFolder);
            }
        }
        else
        {
            RefreshAll();
        }

        (_focusOnActivate ?? ActiveBody).SetFocus();
        _focusOnActivate = null;
        foreach (BrowserPane pane in _panes) pane.ShowFolderInPath();
        ReportFolder();
    }

    /// <summary>Remembers the part with the focus, for <see cref="Activate"/>.</summary>
    public void Deactivate()
    {
        _focusOnActivate = FocusedPart;
    }

    /// <summary>Gives the focus to the active list, or to its preview while one shows, as when the browser is shown again.</summary>
    public void FocusList() => ActiveBody.SetFocus();

    // The part of the active pane that shows the folder or the file: its preview while one shows, else its list.
    private View ActiveBody => _active.IsPreviewing ? _active.Preview.FocusedPart : _active.List;

    /// <summary>Reads the folders of both panes again, keeping the selections. Does nothing before the first activation.</summary>
    public void Refresh()
    {
        if (_activated) RefreshAll();
    }

    // The parts of the active pane, for the tests.
    internal TextField PathBox => _active.PathBox;
    internal TextField FindField => _active.FindField;
    internal View FindRow => _active.FindRow;
    internal ContentFindArea ContentFind => _active.ContentFind;
    internal FileListView List => _active.List;
    internal Label StatusLabel => _active.StatusLabel;
    internal HintsLine Hints => _hints;
    internal View Divider => _divider;

    // The part of the active pane that has the focus: its path, its find field, a field of its content find, or else its list.
    private View FocusedPart =>
        _active.PathBox.HasFocus ? _active.PathBox
        : _active.FindField.HasFocus ? _active.FindField
        : _active.ContentFind.FocusedField ?? ActiveBody;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        // A preview has its own menu on F10, and no folder menu. A shown preview usually takes F10 itself; this is for the parts beside it.
        if (_active.IsPreviewing && (key == Key.F10 || key == Key.F10.WithShift))
        {
            if (key == Key.F10) ShowPreviewMenu(_active);
            return true;
        }

        if (key == Key.F10 && !_active.List.HasFocus)
        {
            _active.List.SetFocus();
            _active.List.NewKeyDownEvent(key);
            return true;
        }

        // The folder menu, from the list or from the location or a find's field.
        if (key == Key.F10.WithShift)
        {
            _active.List.SetFocus();
            ShowFolderMenu(FolderMenuPoint(_active.List));
            return true;
        }

        // Pins the folder, from the list or from the location or a find's field, which keeps the focus.
        if (key == Key.B.WithCtrl.WithShift && !_active.IsPreviewing)
        {
            TogglePinFolder();
            return true;
        }

        if (key == Key.L.WithCtrl || key == Key.D.WithAlt)
        {
            _active.FocusPath();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            ShowFind();
            return true;
        }

        if (key == Key.F.WithAlt)
        {
            _active.ShowContentFind();
            return true;
        }

        // The file types, from the list or from the location or a find's field. A preview shows no list to filter.
        if (key == Key.E.WithAlt && !_active.IsPreviewing)
        {
            ChooseFileType();
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowCommandPalette();
            return true;
        }

        if (key == Key.T.WithCtrl && IsTemporary) return Run(() => _host.NewBrowserTab(this));

        if (key == Key.F6 && IsTemporary) return false;

        if (key == Key.F6)
        {
            ToggleSplit();
            return true;
        }

        if (key == Key.F6.WithShift && !IsTemporary)
        {
            _host.NewBrowserTab(this);
            return true;
        }

        if (key == Key.Esc)
        {
            return Escape();
        }

        // In the find field, Tab takes the focus to the list, which shows the results; Shift+Tab cycles as elsewhere.
        if (key == Key.Tab && _active.FindField.HasFocus)
        {
            _active.List.SetFocus();
            return true;
        }

        if (_active.PathBox.HasFocus && (key == Key.Tab || key == Key.Tab.WithShift))
        {
            if (!PathMatchesFolder() || (key == Key.Tab.WithShift && _active.PathPopup.Visible))
            {
                OpenTypedPath();
                return true;
            }
        }

        // In a list of a split, Tab and Shift+Tab take the focus to the other pane's list.
        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            if ((_active.List.HasFocus || _active.IsPreviewing) && Other is { } other)
            {
                // The other pane's list is hidden while its preview shows, so the focus goes to the part that is shown.
                (other.IsPreviewing ? other.Preview.FocusedPart : other.List).SetFocus();
                return true;
            }

            return CycleFocus(key == Key.Tab.WithShift ? -1 : 1);
        }

        // Alt+0 folds the rows of a find, from its field or its list. The path has no rows, so it is not one of the places.
        if (key == Key.D0.WithAlt && _active.List.IsSearching && !_active.IsPreviewing && !_active.PathBox.HasFocus)
        {
            _active.List.ToggleCollapseAll();
            return true;
        }

        if (_active.PathBox.HasFocus)
        {
            if (key == Key.Enter)
            {
                OpenTypedPath();
                return true;
            }
            if (key == Key.CursorDown)
            {
                if (PathMatchesFolder()) _active.List.SetFocus();
                return true;
            }

            return false;
        }

        if (_active.FindField.HasFocus) return FindFieldKey(key);

        return ListKey(key);
    }

    private bool PathMatchesFolder() =>
        Path.TrimEndingDirectorySeparator(_active.PathBox.Text) == Path.TrimEndingDirectorySeparator(Folder);

    // Down focuses the current row; Enter acts on it.
    // Ctrl+B pins the cursor's row. The letters are the field's own, and the other keys are left to the field.
    private bool FindFieldKey(Key key)
    {
        if (key == Key.CursorUp) return true;

        if (key == Key.CursorDown || key == Key.Enter)
        {
            _active.List.SetFocus();
            if (key == Key.Enter) _active.List.NewKeyDownEvent(key);
            return true;
        }

        if (key == Key.B.WithCtrl && _active.IsNameFind)
        {
            TogglePinCursor();
            return true;
        }

        return false;
    }

    // The keys that act on the active list's cursor, marks and folder. The list has the focus for these.
    private bool ListKey(Key key)
    {
        // A shown preview has no list actions: its file is not changed by the list's commands, and its keys are the preview's.
        if (_active.IsPreviewing) return false;

        // The keys of the content find's fields come here too, and Ctrl+B is their caret's.
        if (key == Key.B.WithCtrl && _active.List.HasFocus)
        {
            TogglePinCursor();
            return true;
        }

        if (_active.IsNameFind && NameFindKey(key)) return true;

        // Alt+S opens the sort menu. A search's rows are not sorted, so during a search the key does nothing.
        if (key == Key.S.WithAlt && !_active.List.IsSearching) return Run(() => ChooseColumnMenu(FileListColumnMenu.Sort));
        if (key == Key.N.WithCtrl) return Run(() => NewItem(FileButton));
        if (key == Key.C.WithAlt && CopyTarget is not null) return Run(CopyToTarget);
        if (IsTemporary) return key == Key.F5 ? Run(RefreshActive)
            : key == Key.Enter.WithCtrl && Run(OpenWithSelected);
        if (key == Key.N.WithCtrl.WithShift) return Run(() => NewItem(FolderButton));
        if (key == Key.R.WithCtrl || key == Key.F2) return Run(Rename);
        if (key == Key.Delete) return Run(() => Delete(permanent: false));
        if (key == Key.Delete.WithShift) return Run(() => Delete(permanent: true));
        if (key == Key.C.WithAlt) return Run(() => CopyOrMove(FileJobKind.Copy));
        if (key == Key.M.WithAlt) return Run(() => CopyOrMove(FileJobKind.Move));
        if (key == Key.X.WithAlt) return Run(Extract);
        if (key == Key.F5) return Run(RefreshActive);
        if (key == Key.Enter.WithCtrl) return Run(OpenWithSelected);
        return false;
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    // Esc unwinds one step at a time. Only a temporary browser closes at the end.
    private bool Escape()
    {
        if (!_active.EscapeStep() && IsTemporary) _host.LeaveBrowser();
        return true;
    }

    // Tab and Shift+Tab move the focus through the path, the list and the find field (while it is shown) of the active pane. The content find's
    // fields are cycled by the find itself, so the list's cycle stops at its text field.
    private bool CycleFocus(int step)
    {
        // A shown preview has no path or find field, so there is nothing to cycle through in a single pane. A name find has no path, only its field.
        if (_active.IsPreviewing) return true;
        View[] order = _active.IsNameFind ? [_active.List, _active.FindField]
            : _active.ContentFind.Visible ? [_active.PathBox, _active.List, _active.ContentFind.TextField]
            : [_active.PathBox, _active.List];
        int index = Array.IndexOf(order, FocusedPart);
        View next = order[(index + step + order.Length) % order.Length];
        next.SetFocus();
        return true;
    }

    // The panes are one or two, side by side. Two panes share the width, with the divider's column between them; a pane that is not active has
    // its path dimmed and read-only.
    // The first pane is always the one on the left, so after a split is closed the pane that stays is placed from its own position.
    private void LayoutPanes()
    {
        bool split = _panes.Count > 1;
        BrowserPane left = _panes[0];
        left.X = 0;
        left.Width = split ? Dim.Percent(50) : Dim.Fill();
        _divider.X = Pos.Right(left);
        _divider.Visible = split;
        if (split)
        {
            _panes[1].X = Pos.Right(_divider);
            _panes[1].Width = Dim.Fill();
        }
    }

    private void UpdateDimming()
    {
        foreach (BrowserPane pane in _panes) pane.SetActive(pane == _active);
    }

    // A new pane: it is wired to the host, and reports its changes to the browser, and it becomes the active pane when it takes the focus.
    private BrowserPane CreatePane()
    {
        var pane = new BrowserPane(_app, _columns, entry => ReadDetails(entry), () => _host.RecentFiles(Folder).Store)
        {
            X = 0,
            Y = 0,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
        };
        _hints.Follow(pane.Preview.FindBar);
        pane.FindField.HasFocusChanged += (_, _) => OnFindFocusChanged();
        pane.ContentFind.FieldFocusChanged += OnFindFocusChanged;
        pane.Changed += OnPaneChanged;
        pane.List.Notice += _host.ShowInfo;
        pane.Notice += _host.ShowInfo;
        pane.PreviewOpenRequested += (path, place) => OpenFromPane(pane, path, place);
        pane.PreviewChanged += ShowHints;
        pane.List.FileActivated += entry => OpenFromPane(pane, entry.FullPath);
        pane.List.FolderActivated += entry => ShowRecentFolder(pane, entry.FullPath);
        pane.List.LineActivated += (entry, line) =>
        {
            if (pane.List.ContentQuery is { } query)
            {
                _host.OpenFileAt(entry.FullPath, query.Pattern, line.LineNumber, BrowserPane.FirstMatchColumn(line));
            }
        };
        pane.List.ContextRequested += point => ShowItemMenu(point);
        pane.List.BlankContextRequested += point => ShowFolderMenu(point);
        pane.Preview.MenuRequested += at => ShowPreviewMenu(pane, at);
        pane.List.HeaderContextRequested += ShowColumnMenu;
        pane.FileTypesRequested += () =>
        {
            MakeActive(pane);
            ChooseFileType();
        };
        pane.HasFocusChanged += (_, e) =>
        {
            if (e.NewValue) MakeActive(pane);
        };
        return pane;
    }

    private void MakeActive(BrowserPane pane)
    {
        if (pane == _active) return;
        _active = pane;
        UpdateDimming();
        ShowHints();
        ReportFolder();
    }

    // A field of a find gained or lost the focus: the hints are the field's or the list's, so they follow the focus between them.
    private void OnFindFocusChanged()
    {
        if (_hints is not null) ShowHints();
    }

    // A list changed: its hints follow a find session that starts or ends, and the host is told of the folder.
    private void OnPaneChanged()
    {
        if (_hints is not null) ShowHints();
        ReportFolder();
    }

    // Tells the host when the folder of the active pane, or the text of its Find in files, changed, so that the tab label follows them.
    private void ReportFolder()
    {
        var label = (Folder, Search: ContentSearchText);
        if (label == _reportedLabel) return;
        _reportedLabel = label;
        _host.BrowserChanged();
    }

    /// <summary>The text of the Find in files that the active pane searches, or null. The browser's tab label shows it.</summary>
    internal string? ContentSearchText => _active.SearchedContentText;

    /// <summary>The text of the open find of the active pane, and whether it is the Find in files, or null when no find has text.</summary>
    internal (string Text, bool InFiles)? ActiveFind => _active.OpenFindText;

    /// <summary>
    /// F6: with one side, opens the split with the active pane's folder; with two, closes the active side and keeps the other (see
    /// <see cref="CloseSplit"/>).
    /// </summary>
    internal void ToggleSplit()
    {
        if (IsTemporary) return;
        if (_panes.Count > 1) CloseSplit();
        else OpenSplit();
        _host.SplitChanged();
    }

    // The other pane opens the active pane's folder, with the same sort and file type. The cursor goes to the same entry when it is in the folder.
    private void OpenSplit()
    {
        if (!_activated) return;
        BrowserPane source = _active;
        BrowserPane pane = CreatePane();
        _panes.Add(pane);
        Add(pane);
        LayoutPanes();
        CopyViewOf(pane, source);
        pane.List.Open(source.Folder, CursorNameIn(source));
        MakeActive(pane);
        UpdateDimming();
        pane.List.SetFocus();
        ShowHints();
    }

    // The sort and the file type of the source pane, which a new pane or a new tab takes over.
    private static void CopyViewOf(BrowserPane target, BrowserPane source)
    {
        target.SetFileType(source.FileType);
        target.List.Sort(source.List.SortColumn, source.List.SortAscending);
    }

    // Closes the active side. The other side keeps its folder, find, results, cursor and marks, fills the width and becomes the active side, with the focus on
    // the part that shows its folder or file. It is made active before the closed one is removed, so that the focus events of the removal cannot select the
    // closed side. The closed side is disposed, which cancels its work.
    private void CloseSplit()
    {
        BrowserPane drop = _active;
        BrowserPane keep = _panes.Single(pane => pane != drop);
        MakeActive(keep);
        _panes.Remove(drop);
        Remove(drop);
        _hints.Unfollow(drop.Preview.FindBar);
        drop.Dispose();
        LayoutPanes();
        UpdateDimming();
        ShowHints();
        ActiveBody.SetFocus();
        ReportFolder();
    }

    /// <summary>
    /// Takes the state of another browser for a new tab, before its first activation: the folder, the cursor's entry, the sort and the file type of the
    /// source's active pane. A source that was never shown gives its start folder and file instead. The new browser has one pane and no find.
    /// </summary>
    /// <param name="source">The browser whose state is taken.</param>
    internal void TakeStateFrom(BrowserView source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (_activated) throw new InvalidOperationException("The browser was shown already, so it cannot take another browser's state.");
        if (!source._activated)
        {
            if (source._startFile is { } file) StartAt(file);
            else
            {
                _startFolder = source._startFolder;
                _active.SetPathText(_startFolder);
            }

            return;
        }

        BrowserPane from = source._active;
        CopyViewOf(_active, from);
        if (CursorNameIn(from) is { } name) StartAt(Path.Combine(source.Folder, name));
        else
        {
            _startFolder = source.Folder;
            _active.SetPathText(_startFolder);
        }
    }

    // The name of the cursor's entry when it is directly in the folder shown, so that another pane can put its cursor on the same entry.
    private static string? CursorNameIn(BrowserPane pane)
    {
        if (pane.List.Current is not { } entry) return null;
        string? parent = Path.GetDirectoryName(entry.FullPath);
        return parent is not null && PathComparison.Comparer.Equals(Path.TrimEndingDirectorySeparator(parent), Path.TrimEndingDirectorySeparator(pane.Folder))
            ? entry.Name
            : null;
    }

    // Reads the folders of both panes again, each keeping its selection. The active pane's folder is what the tab label shows.
    private void RefreshAll()
    {
        foreach (BrowserPane pane in _panes) pane.Reread();
    }

    private void RefreshActive()
    {
        _active.List.Refresh();
        _active.RefreshGit();
    }

    // The other pane's list, read again after a file operation. The active pane is read by the operation itself.
    private void RefreshOther()
    {
        if (Other is { } other) { other.List.Refresh(); other.RefreshGit(); }
    }

    // The actions of what the active pane shows at the left, in a fixed order, and the menu keys at the right (see PaneHints). Del, Enter, Esc and the
    // plain arrows have no hints.
    private void ShowHints()
    {
        var left = new List<Hint>();
        if (IsTemporary)
        {
            left.Add(KeyHints.Bound(Key.F6, "F6 Editor"));
            left.Add(KeyHints.Bound(Key.T.WithCtrl, "^T Move to tab"));
        }

        if (_active.IsPreviewing)
        {
            string? format = _active.Preview.FormatCommandName;
            Hint[] preview = FilePreview.PaneHintItems(_active.Preview.ShowsCursor, _active.Preview.ShowsMessage, format);

            // Alt+T comes after ^F Find, the second of the preview's hints, and after the hint of Formatted that follows it.
            int afterFind = left.Count + (format is null ? 2 : 3);
            left.AddRange(preview);
            PaneHints.Show(_hints, left, 0, afterFind, PaneHints.PreviewMenu);
            return;
        }

        // The hints that belong to the state itself, with those before them, stay before ⇧F10 Folder on a narrow row.
        int stateHints = 0;
        int beforeTabs;
        if (_active.IsNameFind)
        {
            left.AddRange(_active.FindField.HasFocus ? NameFieldHints : NameListHints);
            beforeTabs = left.Count;
        }
        else if (_active.ContentFind.HasFieldFocus)
        {
            left.AddRange(ContentFieldHints);
            stateHints = beforeTabs = left.Count;
        }
        else
        {
            if (CopyTarget is { } target)
            {
                left.Add(KeyHints.Bound(Key.C.WithAlt, $"Alt+C Copy into {target.Name}"));
                stateHints = left.Count;
            }

            if (_active.List.IsSearching)
            {
                left.Add(KeyHints.Bound(Key.D.WithCtrl, "^D Hide"));
                left.Add(KeyHints.Bound(Key.CursorLeft.WithAlt, "Alt+← → Scope"));
                left.Add(KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold"));
                beforeTabs = left.Count;
            }
            else
            {
                if (!IsTemporary)
                {
                    left.Add(KeyHints.Bound(Key.C.WithAlt, "Alt+C Copy"));
                    left.Add(KeyHints.Bound(Key.M.WithAlt, "Alt+M Move"));
                    left.Add(KeyHints.Bound(Key.R.WithCtrl, "^R Rename"));
                }

                // A running server is a state to see, so its hint also stays before ⇧F10 Folder.
                if (_serversHint != null)
                {
                    left.Add(_serversHint);
                    stateHints = left.Count;
                }

                // There is no ^F hint while a find is open.
                if (!_active.ContentFind.Visible) left.Add(KeyHints.Bound(Key.F.WithCtrl, "^F Find"));
                beforeTabs = left.Count;
                left.Add(KeyHints.Bound(Key.N.WithCtrl, "^N New"));
                left.Add(KeyHints.Bound(Key.Space, "Space Mark"));
            }

        }

        PaneHints.Show(_hints, left, stateHints, beforeTabs, PaneHints.ItemMenu, PaneHints.FolderMenu);
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _disposed = true;
        base.Dispose(disposing);
    }

    // The line between the two panes of a split: a dim bar in each row above the hints.
    private sealed class BrowserDivider : View
    {
        // The colour of the bar, the same as the separators of the lists.
        private static readonly Color BarColor = new(0x80, 0x80, 0x80);

        protected override bool OnDrawingContent(DrawContext? context)
        {
            Attribute normal = GetAttributeForRole(VisualRole.Normal);
            var bar = new Attribute(BarColor, normal.Background);
            for (int y = 0; y < Viewport.Height; y++)
            {
                Move(0, y);
                SetAttribute(bar);
                AddStr(y == 1 ? "┼" : "│");
            }

            return true;
        }
    }
}
