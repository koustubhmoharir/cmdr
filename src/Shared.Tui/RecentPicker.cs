using Shared.Core;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// An alternate way to open the selected row of a <see cref="RecentPicker{T}"/>: the key that opens it, with the loader it uses. The
/// loader works as the picker's <c>tryOpen</c> does (see <see cref="RecentPicker{T}"/>).
/// </summary>
/// <typeparam name="T">The loaded config.</typeparam>
/// <param name="Key">The key that, pressed in the list, opens the selected row with <paramref name="TryOpen"/>.</param>
/// <param name="TryOpen">Loads the config at a path, as the picker's <c>tryOpen</c> does.</param>
public sealed record PickerOpen<T>(Key Key, Func<string, (T? Value, string? Error)> TryOpen);

/// <summary>
/// An action on the selected row of a <see cref="RecentPicker{T}"/> that does not open it: its key runs <see cref="Run"/> on the
/// selected path, and the picker stays open and redraws. With no row selected, the key does nothing. The caller handles a
/// missing file.
/// </summary>
/// <param name="Key">The key that, pressed in the list, runs the action.</param>
/// <param name="Run">Runs on the path of the selected row.</param>
public sealed record PickerAction(Key Key, Action<string> Run);

/// <summary>
/// The screen shown by an application with no arguments: the recently opened config files, numbered. Enter opens the selected
/// one (<see cref="Opened"/> is then set and the window stops); Esc or Ctrl+Q quits with nothing opened. With
/// <paramref name="openFile"/>, Ctrl+O opens a file chosen in a file dialog that starts in the selected file's folder (or the current
/// directory when no row is selected), and the picker shows even when the recent list is empty.
/// </summary>
/// <typeparam name="T">The loaded config. <see cref="Opened"/> holds the value <c>tryOpen</c> returned for the config opened.</typeparam>
public sealed class RecentPicker<T> : Window
    where T : class
{
    // The key hint row of the Open file dialog: the dialog's file-list keys (see TableView_KeyDown in the fork's FileDialog).
    internal const string OpenDialogHints = OpenFileDialog.KeyHints;

    private readonly IApplication _app;
    private readonly RecentFiles? _recent;
    private readonly Func<string, (T? Value, string? Error)> _tryOpen;
    private readonly PickerOpen<T>? _alternate;
    private readonly PickerAction? _action;
    private readonly bool _openFile;
    private readonly Action<string> _showError;
    private readonly Func<string?, string?> _pickFile;
    private readonly Func<string, string?> _repoRootOf;
    private readonly string? _home;
    private readonly NumberTyping _typing = new();
    private readonly TitleBar _titleBar;
    private readonly RecentList _list;
    private readonly Label _empty;
    private readonly HintsLine _hints;

    /// <summary>
    /// Creates the picker over the recent list. Opened files and removals are saved to the list's store. A null
    /// <paramref name="recent"/> is a list with no store: it is always empty and nothing is saved.
    /// </summary>
    /// <param name="app">The running application. The picker stops it.</param>
    /// <param name="recent">The recent list, or null when there is no store.</param>
    /// <param name="tryOpen">
    /// Loads the config at a path. Returns the loaded value with a null error when the config opened, or a null value with the
    /// message to show when it did not. The value is kept as <see cref="Opened"/>, so it is not loaded twice. Returns a null value
    /// with a null error when the user cancelled inside the load (for example by declining a question): the picker then stays as it
    /// is, with the list unchanged and no error shown.
    /// </param>
    /// <param name="title">The title, on a title bar on the first row, above the list. It is not clickable.</param>
    /// <param name="hint">
    /// The key hints on the bottom row. A click on a key's label performs the key, as typing it does. Lists the Open file key when
    /// <paramref name="openFile"/> is set.
    /// </param>
    /// <param name="openFile">
    /// Whether the Open file action is enabled: Ctrl+O shows a file dialog, filtered by <paramref name="fileTypes"/>, started in the folder of
    /// the selected row's file (the current directory when no row is selected).
    /// </param>
    /// <param name="alternate">
    /// An alternate way to open the selected row, or null for none. Its key opens the row with its loader, as Enter opens it with
    /// <paramref name="tryOpen"/>: the file is recorded at the front of the list when it opens, and an error or a cancel is handled the same way.
    /// </param>
    /// <param name="fileTypes">
    /// The file types the Open file dialog offers, the first being selected. Null offers <c>.json</c> config files, as cmdr and logvu
    /// need.
    /// </param>
    /// <param name="itemsName">
    /// What the rows are called in the empty-list message: "No recent {<paramref name="itemsName"/>}". The default "configs" is what
    /// cmdr, logvu and cfgedit need.
    /// </param>
    /// <param name="errorTitle">The title of the box that shows a file's load error. The default "Configuration" is what cmdr, logvu and cfgedit need.</param>
    /// <param name="action">An action on the selected row that leaves the picker open, or null for none. See <see cref="PickerAction"/>.</param>
    public RecentPicker(
        IApplication app,
        RecentFiles? recent,
        Func<string, (T? Value, string? Error)> tryOpen,
        string title,
        Hint hint,
        bool openFile,
        PickerOpen<T>? alternate = null,
        IReadOnlyList<IAllowedType>? fileTypes = null,
        string itemsName = "configs",
        string errorTitle = "Configuration",
        PickerAction? action = null)
        : this(app, recent, tryOpen, title, hint, openFile, MessageBoxError(app, errorTitle), pickFile: null, alternate, fileTypes, itemsName: itemsName, action: action)
    {
    }

    /// <summary>
    /// Creates the picker with replaceable dialogs, so that tests can run the picker without showing them. The public
    /// constructor passes null for both.
    /// </summary>
    /// <param name="showError">Shows an error message. Null shows it in an error dialog.</param>
    /// <param name="pickFile">
    /// Returns the path chosen in the file dialog, or null when cancelled. Its argument is the folder the dialog starts in: the folder of the
    /// selected row's file, or null for the current directory when no row is selected. Null shows the file dialog.
    /// </param>
    /// <param name="alternate">The alternate way to open the selected row, or null for none. See the public constructor.</param>
    /// <param name="repoRootOf">
    /// The outermost git repository of a directory, or null for none. Null checks the file system. Tests pass their own, so that the
    /// colours do not depend on the folders above the test's files.
    /// </param>
    /// <param name="itemsName">What the rows are called in the empty-list message. See the public constructor.</param>
    /// <param name="action">An action on the selected row that leaves the picker open, or null for none. See the public constructor.</param>
    internal RecentPicker(
        IApplication app,
        RecentFiles? recent,
        Func<string, (T? Value, string? Error)> tryOpen,
        string title,
        Hint hint,
        bool openFile,
        Action<string>? showError,
        Func<string?, string?>? pickFile,
        PickerOpen<T>? alternate = null,
        IReadOnlyList<IAllowedType>? fileTypes = null,
        Func<string, string?>? repoRootOf = null,
        string itemsName = "configs",
        PickerAction? action = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(tryOpen);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(hint);

        _app = app;
        _recent = recent;
        _tryOpen = tryOpen;
        _alternate = alternate;
        _action = action;
        _openFile = openFile;
        _showError = showError ?? MessageBoxError(app, "Configuration");
        _pickFile = pickFile ?? (folder => ShowOpenDialog(app, fileTypes ?? [new AllowedType("Config files", ".json")], folder));
        _repoRootOf = repoRootOf ?? RepoOf;
        _home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        // No window frame: the title bar is the first row, then the list, and the hints are the last row.
        BorderStyle = LineStyle.None;

        _list = new RecentList(OnListKey)
        {
            X = 0,
            Y = 1,
            Width = Dim.Fill(),
            Height = Dim.Fill(1),
            // Type-to-search would take the digit keys; numbers select instead.
            KeystrokeNavigator = null,
        };
        _list.Accepting += (_, e) =>
        {
            e.Handled = true;
            OpenSelected(_tryOpen);
        };

        _empty = new Label
        {
            X = 0,
            Y = 1,
            Width = Dim.Fill(),
            Height = 1,
            Text = openFile ? $"No recent {itemsName}. Press Ctrl+O to open one." : $"No recent {itemsName}.",
            Visible = false,
        };

        _titleBar = new TitleBar { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        _titleBar.SetTitle(string.Empty, title);

        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };
        _hints.Show(hint);

        Add(_titleBar, _list, _empty, _hints);
        Rebuild(0);
        _list.SetFocus();
    }

    /// <summary>The config the user opened, or null when the user quit the picker.</summary>
    public T? Opened { get; private set; }

    /// <summary>The path of the config the user opened, or null when the user quit the picker.</summary>
    public string? OpenedPath { get; private set; }

    /// <summary>
    /// Whether the user quit with Ctrl+Q, as opposed to Esc or nothing. Both leave <see cref="Opened"/> null; a caller that
    /// shows the picker over a running application can use this to quit the application too.
    /// </summary>
    public bool QuitRequested { get; private set; }

    // The rows' list and the empty-state line, for the tests.
    internal ListView Rows => _list;

    internal Label EmptyLine => _empty;

    internal HintsLine HintsRow => _hints;

    /// <summary>Esc keeps its default Quit binding; Ctrl+Q quits too.</summary>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Q.WithCtrl)
        {
            QuitRequested = true;
            _app.RequestStop(this);
            return true;
        }

        return base.OnKeyDown(key);
    }

    // The recent list's entries, or none without a store.
    private IReadOnlyList<string> Entries => _recent?.Files ?? Array.Empty<string>();

    // Digits select a row; Del removes it; Ctrl+O opens a file. Any other key ends a number being typed.
    private bool OnListKey(Key key)
    {
        if (DigitOf(key) is char digit)
        {
            int? index = _typing.Type(digit, DateTimeOffset.UtcNow, Entries.Count);
            if (index is int selected)
            {
                SelectRow(selected);
            }

            return true;
        }

        _typing.Reset();
        if (key == Key.Delete)
        {
            Remove();
            return true;
        }

        if (_alternate is { } alternate && key == alternate.Key)
        {
            OpenSelected(alternate.TryOpen);
            return true;
        }

        if (_action is { } action && key == action.Key)
        {
            RunSelected(action.Run);
            return true;
        }

        if (_openFile && key == Key.O.WithCtrl)
        {
            // The dialog runs after this key is handled, so it is not nested in the key dispatch that asked for it.
            _app.Invoke(() => OpenFile());
            return true;
        }

        return false;
    }

    // Opens the selected row with the loader.
    private void OpenSelected(Func<string, (T? Value, string? Error)> tryOpen)
    {
        if (_list.SelectedItem is not int row || row < 0 || row >= Entries.Count)
        {
            return;
        }

        OpenPath(Entries[row], tryOpen);
    }

    // Runs a picker action on the selected row's path. The picker stays: the rows are rebuilt, with the selection kept, so that
    // the state of the files shown is current when the action returns.
    private void RunSelected(Action<string> run)
    {
        if (_list.SelectedItem is not int row || row < 0 || row >= Entries.Count)
        {
            return;
        }

        run(Entries[row]);
        Rebuild(row);
    }

    // Ctrl+O: the file dialog starts in the folder of the selected row's file, or in the current directory when no row is selected.
    private void OpenFile()
    {
        string? startFolder = null;
        if (_list.SelectedItem is int row && row >= 0 && row < Entries.Count)
        {
            // A folder that does not exist is ignored by OpenFileDialog, which then starts in the current directory.
            string? folder = Path.GetDirectoryName(Path.GetFullPath(Entries[row]));
            startFolder = string.IsNullOrEmpty(folder) ? null : folder;
        }

        string? path = _pickFile(startFolder);
        if (path is null)
        {
            return;
        }

        OpenPath(path, _tryOpen);
    }

    // Loads the config at the path. A config that does not open shows its error and the picker stays. A load the user cancelled
    // (no value, no error) leaves the picker as it is, with no error. One that opens is moved to the front of the recent list
    // (saved) and the picker stops with it as the result.
    private void OpenPath(string path, Func<string, (T? Value, string? Error)> tryOpen)
    {
        (T? value, string? error) = tryOpen(path);
        if (value is null)
        {
            if (error is null)
            {
                return;
            }

            _showError(error);
            Rebuild(Math.Clamp(_list.SelectedItem ?? 0, 0, Math.Max(0, Entries.Count - 1)));
            return;
        }

        _recent?.Add(path);
        _recent?.TrySave();
        Opened = value;
        OpenedPath = path;
        _app.RequestStop(this);
    }

    private void Remove()
    {
        if (_list.SelectedItem is not int row || row < 0 || row >= Entries.Count)
        {
            return;
        }

        _recent?.Remove(Entries[row]);
        _recent?.TrySave();

        // Without the Open file action the picker has nothing to show once the list is empty, so it stops, as it does for
        // cmdr. With it, the picker stays and shows the empty state.
        if (Entries.Count == 0 && !_openFile)
        {
            _app.RequestStop(this);
            return;
        }

        Rebuild(Math.Min(row, Entries.Count - 1));
    }

    // Rebuilds the rows from the recent list and selects the row at the index. An empty list has no row to select.
    private void Rebuild(int selected)
    {
        IReadOnlyList<RecentRow> rows = RecentRows.Build(Entries, File.Exists, _home, _repoRootOf);
        _list.Source = new RecentRowsSource(rows);
        _empty.Visible = rows.Count == 0;
        if (rows.Count > 0)
        {
            SelectRow(selected);
        }
    }

    /// <summary>Shows a load error in a message box with the given title.</summary>
    private static Action<string> MessageBoxError(IApplication app, string title) =>
        message => MessageBox.ErrorQuery(app, title, message, "_OK");

    // The outermost git repository of a directory, or null. The check is guarded inside RepoRoot.HasGitEntry.
    private static string? RepoOf(string directory) => RepoRoot.Outermost(directory, RepoRoot.HasGitEntry);

    private void SelectRow(int row)
    {
        _list.SelectedItem = row;
        _list.EnsureSelectedItemVisible();
    }

    // The file dialog for a config file, started in the start folder (see OpenFileDialog). Returns the chosen path, or null when cancelled.
    private static string? ShowOpenDialog(IApplication app, IReadOnlyList<IAllowedType> fileTypes, string? startFolder) =>
        OpenFileDialog.Ask(app, fileTypes, startFolder);

    // The digit a key types, or null. Keys with Ctrl or Alt are not digits.
    private static char? DigitOf(Key key)
    {
        if (key.IsCtrl || key.IsAlt)
        {
            return null;
        }

        System.Text.Rune rune = key.AsRune;
        return rune.Value is >= '0' and <= '9' ? (char)rune.Value : null;
    }

    /// <summary>The list. Key handling is delegated to the picker, which sees the keys before the list's own handling.</summary>
    private sealed class RecentList : ListView
    {
        private readonly Func<Key, bool> _onKey;

        public RecentList(Func<Key, bool> onKey)
        {
            _onKey = onKey;
            CanFocus = true;
            ShowMarks = false;
        }

        protected override bool OnKeyDown(Key key) => _onKey(key) || base.OnKeyDown(key);
    }
}
