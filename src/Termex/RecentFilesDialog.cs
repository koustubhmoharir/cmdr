using Shared.Core;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The Recent files dialog: the recent files as the groups of <see cref="RecentTree"/>, in a tree (see <see cref="RecentFilesView"/>). It is the
/// popup of the menu's Recent files entry, styled as the command palette (see <see cref="FilterDialogBase{TResult}"/>). Typing filters the files by
/// name, and the keys move the cursor over the tree (see <see cref="RecentLayout"/>). Enter opens a file or toggles a node, Del removes a file from
/// the recent list, and Esc closes the dialog.
/// </summary>
/// <remarks>
/// <para>
/// <b>Result.</b> The result is the path of the file that was opened, or null when the dialog was closed without opening one. Opening a file
/// records it at the front of the recent list through the open function, which is the application's own open path. Removals are saved here.
/// </para>
/// <para>
/// <b>Collapsed nodes.</b> The collapsed state is the set of node keys the application keeps (see <see cref="Show"/>), so it lasts for the session.
/// A filter shows every node expanded, and the state comes back when the filter is cleared.
/// </para>
/// </remarks>
internal sealed class RecentFilesDialog : FilterDialogBase<string?>
{
    /// <summary>The width limit of the dialog, including its border. The dialog is no wider than this, and no wider than the screen less a margin.</summary>
    internal const int MaxWidth = 120;

    // The columns and rows the dialog leaves around it on the screen: two on each side, and two rows top and bottom.
    private const int ScreenMargin = 4;

    private readonly RecentFiles? _recent;
    private readonly string _context;
    private readonly string _home;
    private readonly Func<string, string?> _repoRootOf;
    private readonly Func<string, bool> _exists;
    private readonly Func<string, bool> _open;
    private readonly Action<string> _showError;
    private readonly HashSet<string> _collapsed;
    private readonly RecentFilesView _tree;
    private readonly Label _path;
    private readonly Label _empty;
    private readonly HintsLine _hints;

    private RecentLayout _layout = RecentLayout.Build([], 0, new HashSet<string>(), expandAll: false);
    private RecentCursor? _cursor;
    private int _layoutWidth = -1;

    /// <summary>
    /// Creates the dialog over the recent list. It is not shown until it is run; see <see cref="Show"/>.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="recent">The recent list, or null when there is no store: the list is then empty and nothing is saved.</param>
    /// <param name="collapsed">The keys of the collapsed nodes. The dialog changes it as the nodes are collapsed and expanded. Not null.</param>
    /// <param name="context">The folder the groups are relative to. Not empty.</param>
    /// <param name="home">The home folder, shown as <c>~</c>. Not empty.</param>
    /// <param name="repoRootOf">The nearest repository root at or above a folder, or null when there is none.</param>
    /// <param name="exists">Whether a file exists. A file that does not is shown as missing.</param>
    /// <param name="open">Opens a file, as the application does for a file chosen in the browser. Returns true when it opened, and the dialog then closes.</param>
    /// <param name="showError">Shows an error message, such as that a file no longer exists.</param>
    /// <exception cref="ArgumentNullException">A reference argument is <c>null</c>.</exception>
    internal RecentFilesDialog(
        IApplication app,
        RecentFiles? recent,
        HashSet<string> collapsed,
        string context,
        string home,
        Func<string, string?> repoRootOf,
        Func<string, bool> exists,
        Func<string, bool> open,
        Action<string> showError)
        : base(app, "Recent files", MaxWidth)
    {
        ArgumentNullException.ThrowIfNull(collapsed);
        ArgumentException.ThrowIfNullOrEmpty(context);
        ArgumentException.ThrowIfNullOrEmpty(home);
        ArgumentNullException.ThrowIfNull(repoRootOf);
        ArgumentNullException.ThrowIfNull(exists);
        ArgumentNullException.ThrowIfNull(open);
        ArgumentNullException.ThrowIfNull(showError);

        _recent = recent;
        _collapsed = collapsed;
        _context = context;
        _home = home;
        _repoRootOf = repoRootOf;
        _exists = exists;
        _open = open;
        _showError = showError;

        _tree = new RecentFilesView { X = 0, Y = 1, Width = Dim.Fill(), Height = Dim.Fill(2) };
        _tree.Clicked = OnClicked;
        _tree.Opened = cursor =>
        {
            _cursor = cursor;
            Open(cursor);
        };
        _path = new Label { X = 1, Y = Pos.AnchorEnd(2), Width = Dim.Fill(SidePadding), Height = 1 };
        _empty = new Label { X = 1, Y = 1, Width = Dim.Fill(SidePadding), Height = 1, Visible = false };
        _hints = new HintsLine { X = 1, Y = Pos.AnchorEnd(1), Width = Dim.Fill(SidePadding), Height = 1 };
        _hints.Show(KeyHints.Join(
            KeyHints.Bound(Key.Enter, "Enter Open"),
            KeyHints.Bound(Key.Delete, "Del Remove"),
            KeyHints.Bound(Key.Esc, "Esc Close")));

        Add(_tree, _path, _empty, _hints);
        Filter.SetFocus();

        // The rows depend on the width, which is known only once the tree is laid out. A change of it makes the layout again, keeping the cursor.
        _tree.ViewportChanged += (_, _) =>
        {
            if (_tree.Viewport.Width != _layoutWidth)
            {
                Relayout(_cursor is { } cursor ? _layout.IdOf(cursor) : null, index: null);
            }
        };
        Filter.ValueChanged += (_, _) => Relayout(keep: null, index: null);
        Relayout(keep: null, index: null);
    }

    /// <summary>The files as the list shows them, for the tests: the rows of the layout.</summary>
    internal RecentLayout TreeLayout => _layout;

    /// <summary>The place of the cursor, for the tests, or null when the tree has none.</summary>
    internal RecentCursor? TreeCursor => _cursor;

    /// <summary>The tree, for the tests.</summary>
    internal RecentFilesView Tree => _tree;

    /// <summary>The line below the tree that shows the selected path, for the tests.</summary>
    internal Label PathLine => _path;

    /// <summary>The line shown when the tree has no files, for the tests.</summary>
    internal Label EmptyLine => _empty;

    /// <summary>The key hints row, for the tests.</summary>
    internal HintsLine HintsRow => _hints;

    /// <summary>The filter text. Setting it filters the tree as typing does, for the tests.</summary>
    internal string FilterText
    {
        get => Filter.Text;
        set => Filter.Text = value;
    }

    /// <summary>
    /// Shows the dialog over the recent list, and returns the path of the file opened, or null when the dialog was closed without one. The dialog
    /// is app-modal: it runs until it closes. The collapsed set is the caller's, so the nodes it names stay collapsed the next time the dialog is shown.
    /// </summary>
    /// <param name="app">The application.</param>
    /// <param name="recent">The recent list, or null when there is no store.</param>
    /// <param name="collapsed">The keys of the collapsed nodes, changed by the dialog. Not null.</param>
    /// <param name="context">The folder the groups are relative to. Not empty.</param>
    /// <param name="repoRootOf">The nearest repository root at or above a folder, or null when there is none.</param>
    /// <param name="open">Opens a file. Returns true when it opened.</param>
    /// <returns>The path of the file opened, or null.</returns>
    public static string? Show(IApplication app, RecentFiles? recent, HashSet<string> collapsed, string context, Func<string, string?> repoRootOf, Func<string, bool> open)
    {
        ArgumentNullException.ThrowIfNull(app);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        using var dialog = new RecentFilesDialog(app, recent, collapsed, context, home, repoRootOf, File.Exists, open,
            message => MessageBox.ErrorQuery(app, "Open file", message, "_OK"));
        app.Run(dialog);
        return dialog.Result;
    }

    /// <inheritdoc/>
    protected override int DesiredHeight(int available) => Math.Max(1, available - ScreenMargin);

    /// <inheritdoc/>
    protected override int DesiredWidth(int available) => Math.Min(MaxWidth, Math.Max(1, available - ScreenMargin));

    /// <inheritdoc/>
    protected override bool OnFilterKey(Key key)
    {
        int page = Math.Max(1, _tree.Viewport.Height);
        if (key == Key.CursorUp)
        {
            MoveTo(_layout.Up);
        }
        else if (key == Key.CursorDown)
        {
            MoveTo(_layout.Down);
        }
        else if (key == Key.CursorLeft)
        {
            Navigate(_layout.Left);
        }
        else if (key == Key.CursorRight)
        {
            Navigate(_layout.Right);
        }
        else if (key == Key.PageUp)
        {
            MoveTo(cursor => _layout.Page(cursor, -page));
        }
        else if (key == Key.PageDown)
        {
            MoveTo(cursor => _layout.Page(cursor, page));
        }
        else if (key == Key.Home)
        {
            MoveTo(_ => _layout.First());
        }
        else if (key == Key.End)
        {
            MoveTo(_ => _layout.Last());
        }
        else if (key == Key.Enter)
        {
            Activate();
        }
        else if (key == Key.Delete)
        {
            Remove();
        }
        else
        {
            return false;
        }

        return true;
    }

    // Moves the cursor by a key of the layout that changes no collapsed state. Nothing happens without a cursor.
    private void MoveTo(Func<RecentCursor, RecentCursor> move)
    {
        if (_cursor is { } cursor)
        {
            ApplyMove(new RecentMove(move(cursor), RecentEffect.None));
        }
    }

    // Applies a key of the layout that may ask for a change of the collapsed state. Nothing happens without a cursor.
    private void Navigate(Func<RecentCursor, RecentMove> move)
    {
        if (_cursor is { } cursor)
        {
            ApplyMove(move(cursor));
        }
    }

    // Applies a key's result: a collapse or an expansion makes the layout again, keeping the node selected; a move only moves the cursor.
    private void ApplyMove(RecentMove move)
    {
        if (move.Effect == RecentEffect.None)
        {
            _cursor = move.Cursor;
            _tree.Show(_layout, _cursor);
            ShowPath();
            return;
        }

        string id = _layout.IdOf(move.Cursor);
        if (move.Effect == RecentEffect.Collapse)
        {
            _collapsed.Add(id);
        }
        else
        {
            _collapsed.Remove(id);
        }

        Relayout(keep: id, index: null);
    }

    // Enter: a file opens; a header or node toggles.
    private void Activate()
    {
        if (_cursor is not { } cursor)
        {
            return;
        }

        if (_layout.FileAt(cursor) is not null)
        {
            Open(cursor);
            return;
        }

        ApplyMove(_layout.Toggle(cursor));
    }

    // A click on a glyph toggles its node; a click on anything else selects that place.
    private void OnClicked(RecentCursor cursor, bool onGlyph)
    {
        if (onGlyph)
        {
            ApplyMove(_layout.Toggle(cursor));
            return;
        }

        _cursor = cursor;
        _tree.Show(_layout, _cursor);
        ShowPath();
    }

    // Opens a file: a file that no longer exists shows an error and stays; otherwise the application opens it, and the dialog closes when it did.
    private void Open(RecentCursor cursor)
    {
        if (_layout.FileAt(cursor) is not { } file)
        {
            return;
        }

        if (!_exists(file.FullPath))
        {
            _showError($"File no longer exists: {file.FullPath}");
            return;
        }

        if (_open(file.FullPath))
        {
            Finish(file.FullPath);
        }
    }

    // Removes the selected file from the recent list and saves it. The cursor moves to the item that takes the removed file's place, or the last one.
    private void Remove()
    {
        if (_cursor is not { } cursor || _layout.FileAt(cursor) is not { } file)
        {
            return;
        }

        int index = _layout.IndexOf(cursor);
        _recent?.Remove(file.FullPath);
        _recent?.TrySave();
        Relayout(keep: null, index: index);
    }

    // Makes the layout again from the recent list, the filter, the collapsed nodes and the width, and places the cursor: on the place with the
    // keep identifier when it is still there, else at the index when one is given, else on the first file.
    private void Relayout(string? keep, int? index)
    {
        string filter = Filter.Text;
        IReadOnlyList<string> files = _recent?.Files ?? [];
        IReadOnlySet<string> pinned = _recent?.Pinned ?? new HashSet<string>();
        IReadOnlyList<RecentGroup> groups = RecentTree.Build(files, _context, _repoRootOf, _exists, Directory.Exists, pinned, _home, filter);
        int width = _tree.Viewport.Width;
        _layout = RecentLayout.Build(groups, width, _collapsed, expandAll: filter.Length > 0);
        _layoutWidth = width;

        RecentCursor? cursor = keep is null ? null : _layout.Find(keep);
        if (cursor is null && index is int at && _layout.Targets.Count > 0)
        {
            cursor = _layout.At(at);
        }

        if (cursor is null && _layout.Targets.Count > 0)
        {
            cursor = _layout.FirstFile() ?? _layout.First();
        }

        _cursor = cursor;
        _tree.Show(_layout, _cursor);
        _empty.Text = files.Count == 0 ? "No recent files." : "No recent file matches the filter.";
        _empty.Visible = _layout.Targets.Count == 0;
        ShowPath();
    }

    // The path line shows the place under the cursor, or nothing when there is none.
    private void ShowPath() => _path.Text = _cursor is { } cursor ? _layout.PathLine(cursor, _home) : string.Empty;
}
