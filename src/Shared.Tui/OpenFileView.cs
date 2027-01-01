using System.Globalization;
using System.Text;
using Shared.Core;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui;

/// <summary>
/// The dialog of <see cref="OpenFileDialog"/>: the path row, the file list and the name find of the file browser, which choose one file. Its result is
/// the full path of the file, or null when it was cancelled.
/// </summary>
internal sealed class OpenFileView : Dialog<string?>, IScopedDialog
{
    private const int MaxDialogWidth = 110;
    private const int MaxDialogHeight = 32;

    // The columns of the status that the path keeps beside it. A narrower row has no status.
    private const int MinPathWidth = 24;

    private readonly IApplication _app;
    private readonly IReadOnlyList<IAllowedType> _types;
    private readonly string _startFolder;
    private readonly PathField _path;
    private readonly PathBreadcrumbs _crumbs;
    private readonly PathListAutocomplete _completion;
    private readonly Label _status;
    private readonly ListFindRow _findRow;
    private readonly FileListView _list;
    private readonly Button _type;
    private readonly Button _open;
    private readonly Button _cancel;
    private readonly HintsLine _hints;
    private int _current;

    // The folder the find was opened in, so that a find ends when another folder is shown. Empty while the first folder is still read.
    private string _findFolder = string.Empty;
    private bool _wasSearching;

    // What the list showed when the message on the hints line was written. The message goes when that changes.
    private (string Folder, string? Entry, string Terms)? _message;

    /// <summary>Creates the dialog over a folder. It is not shown until it is run or hosted.</summary>
    /// <param name="app">The application.</param>
    /// <param name="types">The file types offered. The first is selected. "All files" is added when none of them is it.</param>
    /// <param name="folder">The folder shown first.</param>
    internal OpenFileView(IApplication app, IReadOnlyList<IAllowedType> types, string folder)
    {
        _app = app;
        _startFolder = folder;
        _types = types.Any(type => type is AllowedTypeAny) ? [.. types] : [.. types, new AllowedTypeAny()];
        Title = "Open file";
        Width = Dim.Func(_ => Extent(SuperView?.Viewport.Width ?? app.Screen.Width, MaxDialogWidth, 60, 4));
        Height = Dim.Func(_ => Extent(SuperView?.Viewport.Height ?? app.Screen.Height, MaxDialogHeight, 20, 2));

        _path = new PathField { X = 0, Y = 0, Width = Dim.Fill(1), Height = 1, OnViewBackground = true };
        // Ctrl+F is the find, so the path leaves it to the dialog rather than moving the caret right as the field binds it.
        _path.KeyBindings.Remove(Key.F.WithCtrl);
        TextFieldCopy.SendToTerminal(_path);
        _completion = new PathListAutocomplete(_path, this, () => Folder, new FolderNameCache(), PathCompletionMode.Locator);
        _path.Autocomplete = _completion;
        _crumbs = new PathBreadcrumbs { X = 0, Y = 0, Width = Dim.Fill(1), Height = 1, OnViewBackground = true };
        _status = new Label { X = 0, Y = 0, Width = 0, Height = 1 };
        _findRow = new ListFindRow(text => _list!.Search(text), FindFieldKey) { Y = 2 };
        _list = new FileListView(app, FileListColumns.ForThisSystem(), FileDetailsReader.Read)
        {
            X = 0,
            Y = 2,
            Width = Dim.Fill(),
            Height = Dim.Fill(2),
            CanMark = false,
            Filter = FilterOf(_types[0]),
        };

        _type = NewButton(string.Empty, ChooseType);
        _type.X = 0;
        _open = NewButton("Open", OpenCurrent);
        _open.IsDefault = true;
        _cancel = NewButton("Cancel", RequestStop);
        _open.X = Pos.Align(Alignment.End, AlignmentModes.AddSpaceBetweenItems);
        _cancel.X = Pos.Align(Alignment.End, AlignmentModes.AddSpaceBetweenItems);
        _hints = new HintsLine { X = 0, Y = Pos.AnchorEnd(1), Width = Dim.Fill(), Height = 1 };

        // The crumbs come after the hints, so that Tab goes through the path, the find, the list and the buttons, and they draw over the path.
        Add(new TabRule { X = 0, Y = 1, Width = Dim.Fill(), Height = 1 }, _path, _status, _findRow, _list, _type, _open, _cancel, _hints, _crumbs);
        _completion.AddPopup();

        _list.Changed += OnListChanged;
        _list.FileActivated += entry => Choose(entry.FullPath);
        _list.UpFromTop += OnUpFromTop;
        _list.Notice += ShowMessage;
        _list.HeaderContextRequested += (menu, anchor) =>
        {
            // The formats of the columns are the file browser's to keep, so only the sort has a menu here.
            if (menu == FileListColumnMenu.Sort) CommandPalette.ShowContext(_app, anchor, FileListMenus.Sort(_list));
        };
        _crumbs.EditRequested += FocusPath;
        _crumbs.Navigate += path =>
        {
            _list.SetFocus();
            if (path != Folder) _list.Open(path);
        };
        _path.KeyDown += OnPathKey;
        _path.ValueChanged += (_, _) =>
        {
            if (_path.HasFocus && _message is not null) ShowHints();
        };
        _path.HasFocusChanged += (_, e) =>
        {
            // The path shows the folder again once the user leaves it, whatever was typed.
            if (!e.NewValue) PutPath(Folder);
            _crumbs.Visible = !e.NewValue;
            ShowHints();
        };
        _findRow.Field.HasFocusChanged += (_, _) => ShowHints();
        _findRow.Field.ValueChanged += (_, _) => ShowHints();
        _list.HasFocusChanged += (_, _) => ShowHints();
        ViewportChanged += (_, _) =>
        {
            UpdateStatus();
            UpdateTypeText();
        };

        // The list has the focus from the start, however the dialog is shown.
        Initialized += (_, _) => _list.SetFocus();
        TabRing.Attach(this);
        PutPath(folder);
        UpdateTypeText();
        ShowHints();
        _list.Open(folder);
    }

    /// <summary>The file list.</summary>
    internal FileListView List => _list;

    /// <summary>The field of the path row.</summary>
    internal TextField PathBox => _path;

    /// <summary>The row of the name find.</summary>
    internal ListFindRow FindRow => _findRow;

    /// <summary>The entry or match count at the right of the path row.</summary>
    internal Label StatusLabel => _status;

    /// <summary>The key hints and messages on the last row.</summary>
    internal HintsLine Hints => _hints;

    /// <summary>The suggestions of the path.</summary>
    internal CompletionPopup PathPopup => _completion.Popup;

    /// <summary>The file type button.</summary>
    internal Button TypeButton => _type;

    /// <summary>The Open button.</summary>
    internal Button OpenButton => _open;

    /// <summary>The Cancel button.</summary>
    internal Button CancelButton => _cancel;

    // The folder shown, or the one asked for while it is still read.
    private string Folder => _list.Folder.Length > 0 ? _list.Folder : _startFolder;

    /// <inheritdoc/>
    public override void RequestStop()
    {
        if (!DialogScope.Stop(this))
        {
            base.RequestStop();
        }
    }

    /// <inheritdoc/>
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.Esc)
        {
            EscapeStep();
            return true;
        }

        // Every control acts on Enter itself, so an Enter that reaches the dialog does nothing.
        if (key == Key.Enter) return true;

        if (key == Key.L.WithCtrl || key == Key.D.WithAlt)
        {
            FocusPath();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            ShowFind();
            return true;
        }

        if (key == Key.D0.WithAlt && _list.IsSearching && !_path.HasFocus)
        {
            _list.ToggleCollapseAll();
            return true;
        }

        Button[] buttons = [_type, _open, _cancel];
        int button = Array.FindIndex(buttons, candidate => candidate.HasFocus);
        if (button >= 0 && (key == Key.CursorLeft || key == Key.CursorRight))
        {
            buttons[(button + (key == Key.CursorRight ? 1 : buttons.Length - 1)) % buttons.Length].SetFocus();
            return true;
        }

        if (_list.HasFocus && ListKey(key)) return true;
        return base.OnKeyDown(key);
    }

    // The most of the room that the dialog takes: up to a limit, with a margin around it where the room is large enough for one.
    private static int Extent(int room, int limit, int roomForMargin, int margin) =>
        Math.Max(1, Math.Min(limit, room >= roomForMargin ? room - margin : room));

    private static Func<FolderEntry, bool>? FilterOf(IAllowedType type) =>
        type is AllowedTypeAny ? null : entry => entry.IsFolder || type.IsAllowed(entry.FullPath);

    private static string NameOf(IAllowedType type) => type switch
    {
        AllowedType named => named.Description,
        AllowedTypeAny => "All files",
        _ => type.ToString() ?? "Files",
    };

    // A button of the content, with no hot key: the letters are typed into the list and the fields.
    private static Button NewButton(string text, Action pressed)
    {
        var button = new Button { HotKeySpecifier = new Rune('\xffff'), Text = text, Y = Pos.AnchorEnd(2) };
        button.Accepting += (_, e) =>
        {
            e.Handled = true;
            pressed();
        };
        return button;
    }

    // The keys of the list that it leaves to its owner.
    private bool ListKey(Key key)
    {
        if (key == Key.F5)
        {
            _list.Refresh();
            return true;
        }

        // A search's rows are not sorted, so during a search the key does nothing.
        if (key == Key.S.WithAlt && !_list.IsSearching)
        {
            System.Drawing.Rectangle anchor = _list.HeaderBounds(FileListColumnMenu.Sort) ?? _status.FrameToScreen();
            CommandPalette.ShowContext(_app, anchor, FileListMenus.Sort(_list));
            return true;
        }

        // In a find the list leaves the letters and Backspace to the owner, which types them into the field.
        if (!_findRow.Visible || !_findRow.EditFromList(key)) return false;
        if (_findRow.Field.Text.Length == 0) ListFindRow.ResumeEditing(_findRow.Field);
        return true;
    }

    // Down and Enter go to the results, and Enter acts on the current one. The other keys are the field's, or go on to the dialog.
    private bool FindFieldKey(Key key)
    {
        if (key == Key.CursorUp) return true;
        if (key == Key.Esc)
        {
            EscapeStep();
            return true;
        }

        if (key != Key.CursorDown && key != Key.Enter) return false;
        _list.SetFocus();
        if (key == Key.Enter) _list.NewKeyDownEvent(key);
        return true;
    }

    // The keys of the path field that the completion popup did not take.
    private void OnPathKey(object? sender, Key key)
    {
        // The completion subscribes to the same event first, and takes the Down that brings its list back.
        if (key.Handled) return;
        if (key == Key.Enter)
        {
            OpenTypedPath();
        }
        else if (key == Key.Esc)
        {
            EscapeStep();
        }
        else if (key == Key.CursorDown)
        {
            if (PathMatchesFolder()) _list.SetFocus();
        }
        else if ((key == Key.Tab || key == Key.Tab.WithShift)
            && (!PathMatchesFolder() || (key == Key.Tab.WithShift && _completion.Popup.Visible)))
        {
            OpenTypedPath();
        }
        else
        {
            return;
        }

        key.Handled = true;
    }

    private bool PathMatchesFolder() =>
        Path.TrimEndingDirectorySeparator(_path.Text) == Path.TrimEndingDirectorySeparator(Folder);

    // Enter in the path: an existing folder is shown in the list, an existing file is chosen, and anything else is reported and left as typed.
    private void OpenTypedPath()
    {
        string typed = _path.Text.Trim();
        string? resolved = TypedPath.Resolve(typed, Folder);
        if (resolved is not null && Directory.Exists(resolved))
        {
            _list.Open(resolved);
            _list.SetFocus();
        }
        else if (resolved is not null && File.Exists(resolved))
        {
            Choose(resolved);
        }
        else
        {
            ShowMessage($"{typed} does not exist.");
        }
    }

    // Esc undoes one thing at a time: the typed path, the find's text, the find, the list's typed prefix, a read or a running search, and then the dialog is
    // cancelled.
    private void EscapeStep()
    {
        if (_path.HasFocus)
        {
            PutPath(Folder);
            _list.SetFocus();
            return;
        }

        if (_findRow.Visible)
        {
            _findRow.Escape(CloseFind);
            return;
        }

        if (!_list.Cancel()) RequestStop();
    }

    private void FocusPath()
    {
        if (_findRow.Visible) CloseFind();
        _path.SetFocus();
        _path.SelectAll();
        _completion.ClearSuggestions();
    }

    private void ShowFind()
    {
        if (!_findRow.Visible)
        {
            _findFolder = _list.Folder;
            _findRow.Visible = true;
            _list.Y = 3;
        }

        _findRow.Field.SetFocus();
        ShowHints();
    }

    // The row is hidden first, so that clearing its text does not search again.
    private void CloseFind()
    {
        bool hadFocus = _findRow.Field.HasFocus;
        _findRow.Visible = false;
        _list.Y = 2;
        _findRow.Field.Text = string.Empty;
        _list.EndFind();
        if (hadFocus) _list.SetFocus();
        ShowHints();
    }

    // Up on the first row goes back to the find's field, with its text and caret as they were.
    private void OnUpFromTop()
    {
        if (_findRow.Visible) ListFindRow.ResumeEditing(_findRow.Field);
    }

    // A find ends when another folder is shown, or when the list ends a search that has words by itself. An emptied field keeps the find open.
    private void OnListChanged()
    {
        if (_findRow.Visible && _list.Folder.Length > 0)
        {
            if (_findFolder.Length == 0)
            {
                // The find was opened while the first folder was read, so what was typed is searched now.
                _findFolder = Folder;
                if (_findRow.Field.Text.Length > 0) _list.Search(_findRow.Field.Text);
            }
            else if (!_list.IsSearching && !_list.IsLoading
                && (!PathComparison.Comparer.Equals(Folder, _findFolder) || (_wasSearching && !string.IsNullOrWhiteSpace(_findRow.Field.Text))))
            {
                CloseFind();
            }
        }

        _wasSearching = _list.IsSearching;
        if (!_path.HasFocus) PutPath(Folder);
        UpdateStatus();
        if (_message is not { } shown || shown != ListShown()) ShowHints();
    }

    // A path too long for the field shows its end, which tells folders apart.
    private void PutPath(string text)
    {
        _crumbs.ShowPath(text, active: true);
        _path.Text = text;
        _path.MoveEnd();
    }

    private void OpenCurrent()
    {
        if (_list.Current is null || _list.IsLoading)
        {
            ShowMessage("Nothing to open.");
            return;
        }

        _list.SetFocus();
        _list.ActivateCurrent();
    }

    private void Choose(string path)
    {
        // A result of a find, or a row read a while ago, may be gone.
        if (!File.Exists(path))
        {
            _list.Refresh();
            ShowMessage($"{path} does not exist.");
            return;
        }

        Result = Path.GetFullPath(path);
        RequestStop();
    }

    // A menu of the types, with a dot at the current one, beside the button that names it.
    private void ChooseType()
    {
        PaletteCommand[] choices =
        [
            .. _types.Select((type, index) => FileListMenus.Choice(NameOf(type), string.Empty, index == _current, () =>
            {
                _current = index;
                _list.Filter = FilterOf(type);
                UpdateTypeText();
                _list.SetFocus();
            })),
        ];
        CommandPalette.ShowContext(_app, _type.FrameToScreen(), choices);
    }

    // The button shares its row with Open and Cancel, so a long name is cut, and the word before it is left out, when the row is narrow.
    private void UpdateTypeText()
    {
        // Open and Cancel take 21 columns with the gap between them, and this button's own brackets and the gap after it take 5.
        int room = Viewport.Width > 0 ? Viewport.Width - 26 : int.MaxValue;
        string name = NameOf(_types[_current]);
        string text = $"Type: {name} ▾";
        if (TextWidth.Columns(text) > room) text = TextWidth.Truncate(name, Math.Max(1, room - 2)) + " ▾";
        if (_type.Text != text) _type.Text = text;
    }

    // The count at the right of the path row: of the entries, or of the matches of a search. The path gets the width that is left.
    private void UpdateStatus()
    {
        string text = StatusText();
        int width = TextWidth.Columns(text);
        if (Viewport.Width > 0 && Viewport.Width - width < MinPathWidth) (text, width) = (string.Empty, 0);
        _status.Width = width;
        _status.X = Pos.AnchorEnd(width);
        _path.Width = _crumbs.Width = Dim.Fill(width == 0 ? 1 : width + 1);
        if (_status.Text != text) _status.Text = text;
    }

    private string StatusText()
    {
        if (_list.IsLoading) return "Reading…";
        if (!_list.IsSearching) return _list.Entries.Count == 1 ? "1 item" : $"{Number(_list.Entries.Count)} items";

        var parts = new List<string> { $"{Number(_list.MatchCount)} found" };
        if (_list.SearchScope != Folder) parts.Add($"in {Path.GetRelativePath(Folder, _list.SearchScope)}");
        if (_list.IsSearchRunning) parts.Add("searching…");
        if (_list.SearchSourceNote is { } source) parts.Add(source);
        if (_list.IsSearchTruncated) parts.Add($"first {Number(FolderSearch.DefaultMaxResults)}");
        return string.Join(", ", parts);
    }

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private (string Folder, string? Entry, string Terms) ListShown() => (Folder, _list.Current?.FullPath, _list.SearchTerms);

    private void ShowMessage(string text)
    {
        _message = ListShown();
        _hints.Show(text, message: true);
    }

    // The keys of the part that has the focus. What Esc does stays at the right edge when the row is too narrow for all of them.
    private void ShowHints()
    {
        _message = null;
        Hint find = KeyHints.Bound(Key.F.WithCtrl, "^F Find");
        Hint path = KeyHints.Bound(Key.L.WithCtrl, "^L Path");
        string escape = "Esc Cancel";
        Hint[] keys;
        if (_path.HasFocus)
        {
            keys = [KeyHints.Bound(Key.Enter, "Enter Go"), KeyHints.Bound(Key.Tab, "Tab Complete")];
            escape = "Esc Back";
        }
        else if (_findRow.Field.HasFocus)
        {
            keys = [KeyHints.Bound(Key.CursorDown, "↓ Results"), KeyHints.Bound(Key.Enter, "Enter Open"), path];
            escape = _findRow.Field.Text.Length > 0 ? "Esc Clear" : "Esc Close find";
        }
        else
        {
            if (_findRow.Visible) escape = _findRow.Field.Text.Length > 0 ? "Esc Clear" : "Esc Close find";
            if (!_list.HasFocus)
            {
                keys = [find, path];
            }
            else if (_list.IsSearching)
            {
                keys =
                [
                    KeyHints.Bound(Key.D.WithCtrl, "^D Hide"), KeyHints.Bound(Key.CursorLeft.WithAlt, "Alt+← → Scope"),
                    KeyHints.Bound(Key.D0.WithAlt, "Alt+0 Fold"), path,
                ];
            }
            else
            {
                keys =
                [
                    find, path, KeyHints.Bound(Key.CursorLeft, "← Up"), KeyHints.Bound(Key.CursorLeft.WithAlt, "Alt+← → Back/Fwd"),
                    KeyHints.Bound(Key.S.WithAlt, "Alt+S Sort"), KeyHints.Bound(Key.F5, "F5 Refresh"),
                ];
            }
        }

        _hints.Show(KeyHints.Join(keys), KeyHints.Bound(Key.Esc, escape));
    }
}
