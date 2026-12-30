using System.Text;
using Shared.Core;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using Point = System.Drawing.Point;

namespace Shared.Tui.Files;

/// <summary>
/// The keys and the mouse of <see cref="FileListView"/>, and the marks. A key the list does not use is left unhandled, so that the owner sees
/// it (Delete, Ctrl+R, Esc, the function keys, Tab and so on).
/// </summary>
public sealed partial class FileListView
{
    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (_disposed)
        {
            return false;
        }

        if (key == PopoverMenu.DefaultKey)
        {
            return RaiseContextAtCursor();
        }

        if (IsSearching && FindKey(key))
        {
            return true;
        }

        // A name find types into its owner's field, so the owner sees the letters and Backspace.
        if (IsNameFind && IsTypedByOwner(key))
        {
            return false;
        }

        if (key == Key.CursorUp.WithAlt)
        {
            Up();
            return true;
        }

        if (key == Key.CursorLeft.WithAlt)
        {
            Back();
            return true;
        }

        if (key == Key.CursorRight.WithAlt)
        {
            Forward();
            return true;
        }

        if (MoveTarget(key) is { } row)
        {
            if (key.IsShift && !IsLoading && CanMark)
            {
                ExtendRun(row);
            }
            else
            {
                // Up with no row above it is the owner's to take, so that the owner can move to the field above the rows. The key is handled as it is
                // otherwise: the cursor stays on the first row.
                bool atTop = key == Key.CursorUp && _cursor <= 0;
                _run = null;
                MoveCursorTo(row);
                if (atTop)
                {
                    UpFromTop?.Invoke();
                }
            }

            return true;
        }

        if (key == Key.CursorLeft)
        {
            Up();
            return true;
        }

        if (key == Key.Backspace)
        {
            Back();
            return true;
        }

        if (key == Key.Backspace.WithShift)
        {
            Forward();
            return true;
        }

        if (key == Key.Enter)
        {
            ActivateCurrent();
            return true;
        }

        if (key == Key.CursorRight)
        {
            if (!IsLoading && Current is { } entry)
            {
                if (entry.IsFolder)
                {
                    Open(entry.FullPath);
                }
                else
                {
                    PreviewRequested?.Invoke(entry);
                }
            }

            return true;
        }

        if (key == Key.Space && CanMark)
        {
            _run = null;
            ToggleMarkAt(_cursor);
            return true;
        }

        if (key == Key.InsertChar && CanMark)
        {
            _run = null;
            ToggleMarkAt(_cursor);
            if (_cursor + 1 < _entries.Length)
            {
                MoveCursorTo(_cursor + 1);
            }

            return true;
        }

        if (key == Key.A.WithCtrl && CanMark)
        {
            MarkAll();
            return true;
        }

        Rune rune = TypedRune(key);
        if (rune != default)
        {
            int? target = _typeAhead.Type(TypeAheadEntries(), _cursor, rune.ToString(), _clock());
            if (target is { } found)
            {
                _run = null;
                MoveCursorTo(found);
            }

            return true;
        }

        return false;
    }

    // The character a key types, or default for a key that types none. Space is not one: it marks the row, as it does not start a type-ahead.
    private static Rune TypedRune(Key key)
    {
        Rune rune = key.AsRune;
        return rune != default && !Rune.IsControl(rune) && rune != new Rune(' ') ? rune : default;
    }

    // Whether a name find leaves a key to its owner, which types it into its field: Backspace, Shift+Backspace and the letters. A control or Alt
    // combination is not typed, so Ctrl+A marks the rows as it does in any find.
    private static bool IsTypedByOwner(Key key) =>
        key == Key.Backspace || key == Key.Backspace.WithShift || (!key.IsCtrl && !key.IsAlt && TypedRune(key) != default);

    // The entries that typed letters jump between. A line row of a content search stands for its file, so it is given a nameless entry that no letters
    // match: the jump lands on the file's own row, never on one of its lines. A header with no folder has no entry, and is given the same nameless one.
    private IReadOnlyList<FolderEntry> TypeAheadEntries()
    {
        var nameless = new FolderEntry(string.Empty, string.Empty, false, false, null, null);
        var entries = new FolderEntry[_entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            entries[i] = _entries[i] is not { } entry ? nameless : _shown[i].Line is null ? entry : entry with { Name = string.Empty };
        }

        return entries;
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (_disposed || mouse.Position is not { } point)
        {
            return base.OnMouseEvent(mouse);
        }

        int delta = ListScroll.WheelDelta(mouse.Flags);
        if (delta != 0)
        {
            SetOffset(_rows.Viewport.Y + delta);
            return true;
        }

        // The header is the list's first row, unless a content search has none: then the rows start on that row.
        if (point.Y == 0 && RowsTop > 0)
        {
            return HeaderClicked(mouse, point.X);
        }

        int row = point.Y - RowsTop + _rows.Viewport.Y;
        bool onRow = row >= 0 && row < _entries.Length;

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked))
        {
            if (!onRow)
            {
                return false;
            }

            _run = null;
            MoveCursorTo(row);
            ActivateCurrent();
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
        {
            SetFocus();
            if (!onRow)
            {
                return true;
            }

            _run = null;
            if (mouse.Flags.HasFlag(MouseFlags.Ctrl) && CanMark)
            {
                MoveCursorTo(row);
                ToggleMarkAt(row);
            }
            else if (mouse.Flags.HasFlag(MouseFlags.Shift) && CanMark)
            {
                if (!IsLoading)
                {
                    MarkBetween(_cursor, row);
                }

                MoveCursorTo(row);
            }
            else
            {
                MoveCursorTo(row);
            }

            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            SetFocus();
            if (onRow)
            {
                _run = null;
                MoveCursorTo(row);
                if (!IsMarked(_shown[row]))
                {
                    _marks.Clear();
                    Notify();
                }

                ContextRequested?.Invoke(ScreenPointOfRow(row));
            }
            else if (point.Y >= RowsTop)
            {
                (BlankContextRequested ?? ContextRequested)?.Invoke(mouse.ScreenPosition);
            }

            return true;
        }

        return false;
    }

    // The keys of a find session that differ from a listing's: Left and Right move in the tree of results and never change the folder, Alt+Left and
    // Alt+Right move between the folders the search has been in, Alt+Up does nothing, and Ctrl+D hides the folder under the cursor. In a content search
    // Backspace and Shift+Backspace move between the folders too, as in a name find they type. Returns false for the other keys, which a listing handles
    // as it does.
    private bool FindKey(Key key)
    {
        if (key == Key.CursorLeft.WithAlt || (key == Key.Backspace && SearchMode == FindMode.Content))
        {
            ScopeBack();
            return true;
        }

        if (key == Key.CursorRight.WithAlt || (key == Key.Backspace.WithShift && SearchMode == FindMode.Content))
        {
            ScopeForward();
            return true;
        }

        if (key == Key.CursorUp.WithAlt)
        {
            return true;
        }

        if (key == Key.CursorLeft)
        {
            LeftInFind();
            return true;
        }

        if (key == Key.CursorRight)
        {
            RightInFind();
            return true;
        }

        if (key == Key.D.WithCtrl)
        {
            HideCurrent();
            return true;
        }

        return false;
    }

    /// <summary>
    /// What Enter does on the cursor's row, which an owner's Open command runs too. It opens the entry when it is a folder, else raises
    /// <see cref="FileActivated"/> for it. In a find with words a folder, or a header, narrows the search to it instead, and a line row of a content
    /// search raises <see cref="LineActivated"/> for its file and line. In an empty find a folder raises <see cref="FolderActivated"/>, as the owner
    /// shows it, since no search runs there. Nothing happens while a folder is loading.
    /// </summary>
    public void ActivateCurrent()
    {
        if (IsLoading || Current is not { } entry)
        {
            return;
        }

        if (_shown[_cursor].Line is { } line)
        {
            LineActivated?.Invoke(entry, line);
            return;
        }

        if (entry.IsFolder)
        {
            if (!IsSearching)
            {
                Open(entry.FullPath);
            }
            else if (IsEmptyFind)
            {
                FolderActivated?.Invoke(entry);
            }
            else
            {
                Narrow(entry.FullPath);
            }
        }
        else
        {
            FileActivated?.Invoke(entry);
        }
    }

    // The row a movement key goes to, or null for a key that is not a movement. Shift is ignored here, so that the caller sees the same row
    // with and without it. Alt is not a movement (Alt+Up, Alt+Left and Alt+Right are handled before).
    private int? MoveTarget(Key key)
    {
        if (key.IsAlt)
        {
            return null;
        }

        Key bare = key.NoShift;
        int page = Math.Max(1, _rows.Viewport.Height);
        if (!key.IsCtrl)
        {
            if (bare == Key.CursorUp)
            {
                return _cursor - 1;
            }

            if (bare == Key.CursorDown)
            {
                return _cursor + 1;
            }

            if (bare == Key.PageUp)
            {
                return _cursor - page;
            }

            if (bare == Key.PageDown)
            {
                return _cursor + page;
            }
        }

        Key unmodified = bare.NoCtrl;
        if (unmodified == Key.Home)
        {
            return 0;
        }

        if (unmodified == Key.End)
        {
            return _entries.Length - 1;
        }

        return null;
    }

    // A Shift movement: the run starts on the cursor's row, the first time, and the marks are the marks it started with plus the rows from the
    // run's start to the new cursor. The run's own marks are replaced as it grows or shrinks.
    private void ExtendRun(int row)
    {
        _run ??= (_cursor, new HashSet<string>(_marks, PathComparison.Comparer));
        (int anchor, HashSet<string> marksBefore) = _run.Value;
        MoveCursorTo(row);
        _marks.Clear();
        _marks.UnionWith(marksBefore);
        AddMarks(anchor, _cursor);
        Notify();
    }

    // Marks the rows from one row to another, both included, without unmarking any.
    private void MarkBetween(int first, int last)
    {
        AddMarks(first, last);
        Notify();
    }

    // Marks the rows from one row to another, both included, except the headers: a header is never marked. The rows are as shown.
    private void AddMarks(int first, int last)
    {
        int from = Math.Max(0, Math.Min(first, last));
        int to = Math.Max(first, last);
        for (int i = from; i <= to && i < _shown.Length; i++)
        {
            if (!_shown[i].IsHeader && _shown[i].Entry is { } entry)
            {
                _marks.Add(entry.FullPath);
            }
        }
    }

    // Whether a row is marked. A header is never marked, though its path may be marked by a row of the owner's with the same folder.
    private bool IsMarked(FindRow row) => !row.IsHeader && row.Entry is { } entry && _marks.Contains(entry.FullPath);

    private void ToggleMarkAt(int row)
    {
        if (IsLoading || row < 0 || row >= _shown.Length || _shown[row].IsHeader || _shown[row].Entry is not { } entry)
        {
            return;
        }

        if (!_marks.Remove(entry.FullPath))
        {
            _marks.Add(entry.FullPath);
        }

        Notify();
    }

    private void MarkAll()
    {
        if (IsLoading)
        {
            return;
        }

        _run = null;
        _marks.Clear();
        AddMarks(0, _shown.Length - 1);
        Notify();
    }

    // Asks for the context menu at the cursor's row, scrolled into view; on the first row of an empty list, whose owner may still have commands
    // for the folder.
    private bool RaiseContextAtCursor()
    {
        EnsureCursorVisible();
        ContextRequested?.Invoke(ScreenPointOfRow(_cursor));
        return true;
    }

    // A click on the header sorts by the column under it; the gutter belongs to the name's header, and the blank right of the last column does nothing.
    // A column without a sort does nothing. A right click on the name's header asks for the sort menu, except in a name find, and a right click on a
    // column with a menu asks for the menu; any other right click does nothing.
    private bool HeaderClicked(Mouse mouse, int x)
    {
        bool left = mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked);
        bool right = mouse.Flags.HasFlag(MouseFlags.RightButtonClicked);
        if (!left && !right)
        {
            return false;
        }

        SetFocus();
        FileListLayout.Result layout = LayoutFor(_rows.Viewport.Width);
        if (right)
        {
            if (x < layout.NameWidth)
            {
                // A name find keeps the order of its rows, so there is nothing to sort by there.
                if (!IsNameFind)
                {
                    HeaderContextRequested?.Invoke(FileListColumnMenu.Sort, HeaderCell(0, layout.NameWidth));
                }
            }
            else if (ShownAt(layout, x) is { } menuColumn && _columns[menuColumn.Index].Menu is { } menu)
            {
                HeaderContextRequested?.Invoke(menu, HeaderCell(menuColumn));
            }

            return true;
        }

        // A name find keeps the order of its rows, so a click on the header sorts nothing there.
        if (IsNameFind)
        {
            return true;
        }

        FolderSortColumn? column = null;
        if (x < layout.NameWidth)
        {
            column = FolderSortColumn.Name;
        }
        else if (ShownAt(layout, x) is { } sortColumn)
        {
            column = _columns[sortColumn.Index].Sort;
        }

        if (column is { } sortBy)
        {
            SortBy(sortBy);
        }

        return true;
    }

    // The screen point of a row's name, for the context menu.
    private Point ScreenPointOfRow(int row) => _rows.ViewportToScreen(new Point(2, row - _rows.Viewport.Y));
}
