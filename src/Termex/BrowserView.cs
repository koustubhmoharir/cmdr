using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The browser tab of the workspace: the path of the folder, which can be typed, the folder's list, a find row while finding, and the
/// hints. Files are opened and tabs selected through the host, which owns the documents.
/// </summary>
/// <remarks>
/// The list keeps the folder's cursor, marks and search. This view keeps the path and find text, the focus, and the commands, and it
/// handles a key only when the focused part does not use it. The commands live in the other parts of this class.
/// </remarks>
internal sealed partial class BrowserView : View
{
    private readonly IApplication _app;
    private readonly IBrowserHost _host;
    private readonly FileListView _list;
    private readonly TextField _path;
    private readonly Label _status;
    private readonly View _findRow;
    private readonly TextField _find;
    private readonly HintsLine _hints;
    private readonly FolderNameCache _names = new();
    private string _startFolder;
    private string? _startFile;
    private string? _reportedFolder;
    private bool _activated;
    private bool _wasSearching;
    private View? _focusOnActivate;
    private int _statusWidth = -1;
    private int _listReserve = -1;
    private FileTypeFilter? _fileType;

    /// <summary>Asks for a name. The title and the text it starts with. Null when cancelled. Replaced by tests.</summary>
    internal Func<string, string, string?> AskName { get; set; }

    /// <summary>Asks a question with buttons, the first being the default. Returns the index of the button, or null. Replaced by tests.</summary>
    internal Func<string, string, string[], int?> Choose { get; set; }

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
        _startFolder = Path.GetFullPath(startFolder);
        AskName = (title, initial) => TextInputDialog.Ask(app, title, initial);
        Choose = (title, message, choices) => Confirm.Choose(app, title, message, choices);
        ShowMenu = (anchor, groups) => CommandPalette.ShowContext(app, anchor, groups);
        ShowPalette = commands => CommandPalette.Show(app, commands);
        CanFocus = true;
        X = 0;
        Y = 0;
        Width = Dim.Fill();
        Height = Dim.Fill();

        _list = new FileListView(app) { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1) };
        _list.Changed += OnListChanged;
        _list.Notice += host.ShowInfo;
        _list.FileActivated += entry => host.OpenFile(entry.FullPath);
        _list.ContextRequested += point => ShowContextMenu(point);
        _listReserve = 1;

        _path = new PathField { X = 0, Y = 0, Width = Dim.Fill(1), Height = 1, Text = _startFolder };
        var completion = new AppendAutocomplete(_path) { SuggestionGenerator = new PathCompletion(() => Folder, _names) };
        _path.Autocomplete = completion;
        _path.HasFocusChanged += (_, e) =>
        {
            // The path shows the folder again once the user leaves it, whatever was typed.
            if (!e.NewValue) _path.Text = Folder;
        };

        _status = new Label { X = 0, Y = 0, Width = 0, Height = 1 };

        _find = new TextField { X = 6, Y = 0, Width = Dim.Fill(), Height = 1 };
        _find.Autocomplete = null;
        _find.ValueChanged += (_, e) => _list.Search(e.NewValue ?? string.Empty);
        // The row can take the focus, because the field in it cannot take it while its container cannot.
        _findRow = new View { X = 0, Y = Pos.AnchorEnd(2), Width = Dim.Fill(), Height = 1, Visible = false, CanFocus = true };
        _findRow.Add(new Label { X = 0, Y = 0, Width = 6, Height = 1, Text = "Find: " }, _find);

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        ShowHints();

        Add(_path, _status, _list, _findRow, _hints);
        UpdateStatus();
    }

    /// <summary>The folder shown, or the folder that will be shown before the first activation.</summary>
    public string Folder => _list.Folder.Length > 0 ? _list.Folder : _startFolder;

    /// <summary>The path of the cursor's entry, or null when no row is shown.</summary>
    public string? CurrentPath => _list.Current?.FullPath;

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

        _list.Reveal(path);
    }

    /// <summary>Remembers the file to show on the first activation: its folder is shown with it selected.</summary>
    /// <param name="file">A file path.</param>
    public void StartAt(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_activated)
        {
            _list.Reveal(file);
            return;
        }

        _startFile = Path.GetFullPath(file);
        _startFolder = Path.GetDirectoryName(_startFile) ?? _startFolder;
        _path.Text = Folder;
    }

    /// <summary>
    /// Shows the browser. The first time it lists the start folder, or the file revealed before; later it reads the folder again. The focus goes
    /// back to the part that had it when the browser was left, else to the list.
    /// </summary>
    public void Activate()
    {
        if (!_activated)
        {
            _activated = true;
            if (_startFile is { } file)
            {
                _startFile = null;
                _list.Reveal(file);
            }
            else
            {
                _list.Open(_startFolder);
            }
        }
        else
        {
            _list.Refresh();
        }

        (_focusOnActivate ?? _list).SetFocus();
        _focusOnActivate = null;
        ShowFolderInPath();
        UpdateStatus();
    }

    /// <summary>Remembers the part with the focus, for <see cref="Activate"/>.</summary>
    public void Deactivate()
    {
        _focusOnActivate = _path.HasFocus ? _path : _find.HasFocus && _findRow.Visible ? _find : _list;
    }

    /// <summary>Gives the focus to the list, as when the browser is shown again.</summary>
    public void FocusList() => _list.SetFocus();

    /// <summary>Reads the folder again, keeping the selection. Does nothing before the first activation.</summary>
    public void Refresh()
    {
        if (_activated) _list.Refresh();
    }

    // The parts, for the tests.
    internal TextField PathBox => _path;
    internal TextField FindField => _find;
    internal View FindRow => _findRow;
    internal FileListView List => _list;
    internal Label StatusLabel => _status;
    internal HintsLine Hints => _hints;

    /// <summary>The focused part, of the path, the list and the find field.</summary>
    private View FocusedPart => _path.HasFocus ? _path : _find.HasFocus ? _find : _list;

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.L.WithCtrl)
        {
            FocusPath();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            ShowFind();
            return true;
        }

        if (key == Key.F1.WithShift)
        {
            ShowCopyItemsOfCursor();
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowCommandPalette();
            return true;
        }

        if (key == Key.Esc)
        {
            return Escape();
        }

        // In the find field, Tab takes the focus to the list, which shows the results; Shift+Tab cycles as elsewhere.
        if (key == Key.Tab && _find.HasFocus)
        {
            _list.SetFocus();
            return true;
        }

        if (key == Key.Tab || key == Key.Tab.WithShift)
        {
            return CycleFocus(key == Key.Tab.WithShift ? -1 : 1);
        }

        if (_path.HasFocus)
        {
            if (key == Key.Enter)
            {
                OpenTypedPath();
                return true;
            }

            return false;
        }

        if (_find.HasFocus)
        {
            // Enter and Down take the focus to the list too.
            if (key == Key.Enter || key == Key.CursorDown)
            {
                _list.SetFocus();
                return true;
            }

            return false;
        }

        return ListKey(key);
    }

    // The keys that act on the list's cursor, marks and folder. The list has the focus for these.
    private bool ListKey(Key key)
    {
        if (key == Key.N.WithCtrl) return Run(NewFolder);
        if (key == Key.R.WithCtrl || key == Key.F2) return Run(Rename);
        if (key == Key.Delete) return Run(Delete);
        if (key == Key.F5) return Run(_list.Refresh);
        return false;
    }

    private static bool Run(Action action)
    {
        action();
        return true;
    }

    // Esc, one step per press: a load or a running search is cancelled; otherwise a search is ended and its find row closed; otherwise the
    // marks are cleared; otherwise the browser is left.
    private bool Escape()
    {
        if (_path.HasFocus)
        {
            _path.Text = Folder;
            _list.SetFocus();
            return true;
        }

        if (_find.HasFocus)
        {
            CloseFindRow(focusList: true);
            return true;
        }

        if (_list.Cancel()) return true;
        if (_list.IsSearching || _findRow.Visible)
        {
            CloseFindRow(focusList: true);
            return true;
        }

        if (_list.MarkedCount > 0)
        {
            _list.ClearMarks();
            return true;
        }

        _host.LeaveBrowser();
        return true;
    }

    // Tab and Shift+Tab move the focus through the path, the list and the find field (while it is shown).
    private bool CycleFocus(int step)
    {
        View[] order = _findRow.Visible ? [_path, _list, _find] : [_path, _list];
        int index = Array.IndexOf(order, FocusedPart);
        View next = order[(index + step + order.Length) % order.Length];
        next.SetFocus();
        return true;
    }

    private void OnListChanged()
    {
        bool searchEnded = _wasSearching && !_list.IsSearching;
        _wasSearching = _list.IsSearching;

        // The list ended the search by itself (a result was opened, the folder changed). A search that the user emptied is not closed here.
        if (searchEnded && _findRow.Visible && _find.Text.Length > 0) CloseFindRow(focusList: false);
        ShowFolderInPath();
        UpdateStatus();
        if (Folder == _reportedFolder) return;
        _reportedFolder = Folder;
        _host.BrowserChanged();
    }

    // All of them fit in 80 columns. The other keys are in the menu.
    private void ShowHints()
    {
        Hint left = KeyHints.Join(
            KeyHints.Bound(Key.Enter, "Enter Open"),
            KeyHints.Bound(Key.CursorLeft, "← Up"),
            KeyHints.Bound(Key.F.WithCtrl, "^F Find"),
            KeyHints.Bound(Key.Space, "Space Mark"),
            KeyHints.Bound(Key.R.WithCtrl, "^R Rename"),
            KeyHints.Bound(Key.Delete, "Del Delete"));
        Hint right = KeyHints.Join(KeyHints.Bound(Key.F10, "F10 Menu"), KeyHints.Bound(Key.Q.WithCtrl, "^Q Quit"));
        _hints.Show(left, right);
    }

    // The path row's text follows the folder, except while the user types in it.
    private void ShowFolderInPath()
    {
        if (_path.HasFocus) return;
        if (_path.Text != Folder)
        {
            _path.Text = Folder;
            _path.Autocomplete?.ClearSuggestions();
        }
    }

    // The status at the right of the path row: loading, the search, or the count, then the marks and the type filter. The path field gets the
    // width that is left.
    private void UpdateStatus()
    {
        string text = StatusText();
        int width = TextWidth.Columns(text);
        if (width != _statusWidth)
        {
            _statusWidth = width;
            _status.Width = width;
            _status.X = Pos.AnchorEnd(width);
            _path.Width = Dim.Fill(width == 0 ? 1 : width + 1);
        }

        if (_status.Text != text) _status.Text = text;
    }

    private string StatusText()
    {
        if (_list.IsLoading) return "Reading…";
        var parts = new List<string>();
        string count = _list.Entries.Count.ToString("N0", CultureInfo.InvariantCulture);
        if (_list.IsSearching)
        {
            parts.Add($"{count} found");
            if (_list.IsSearchRunning) parts.Add("searching…");
            if (_list.IsSearchTruncated) parts.Add($"first {FolderSearch.DefaultMaxResults.ToString("N0", CultureInfo.InvariantCulture)}");
        }
        else
        {
            parts.Add(_list.Entries.Count == 1 ? "1 item" : $"{count} items");
        }

        if (_list.MarkedCount > 0) parts.Add($"{_list.MarkedCount.ToString("N0", CultureInfo.InvariantCulture)} marked");
        if (_fileType is { } type) parts.Add(type.Name);
        return string.Join(", ", parts);
    }

    // The list's height leaves the hints row, and the find row when it is shown.
    private void UpdateListHeight()
    {
        int reserve = _findRow.Visible ? 2 : 1;
        if (reserve == _listReserve) return;
        _listReserve = reserve;
        _list.Height = Dim.Fill(reserve);
    }
}
