using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace Termex;

/// <summary>
/// The keys and the commands of the archive tab: find, sort, the formats, the preview's close, the copy out and the extract of the whole archive, the
/// changes and the save, and the menus that show them. The keys are the browser's where it has the command, and the list's own keys are the list's.
/// </summary>
internal sealed partial class ArchiveView
{
    protected override bool OnKeyDown(Key key)
    {
        if (key == Key.C.WithAlt)
        {
            CopyOut();
            return true;
        }

        if (key == Key.X.WithAlt)
        {
            ExtractWhole();
            return true;
        }

        if (key == Key.S.WithAlt)
        {
            ShowSortMenu();
            return true;
        }

        if (key == Key.F.WithCtrl)
        {
            ShowFind();
            return true;
        }

        if (key == Key.F5)
        {
            Reread();
            return true;
        }

        // The find row's field has these keys for its text.
        if (!_findRow.Field.HasFocus && !_preview.IsShown)
        {
            if (key == Key.Delete)
            {
                DeleteSelected();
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
        }

        if (key == Key.F10.WithShift)
        {
            ShowContextMenu(_list is { } list && list.CursorBounds is { } bounds ? new System.Drawing.Point(bounds.X, bounds.Y) : System.Drawing.Point.Empty);
            return true;
        }

        if (key == CommandPalette.OpenKey)
        {
            ShowCommandPalette();
            return true;
        }

        if (key == Key.Esc) return EscapeStep();
        return base.OnKeyDown(key);
    }

    /// <summary>
    /// One step of Esc: a read of a preview is cancelled, the preview's find closes, then the preview; the find row closes; a save or the reading of
    /// files to add is cancelled; a load or a running search ends; the marks are cleared. False when there is nothing to undo.
    /// </summary>
    internal bool EscapeStep()
    {
        if (_preview.IsPending)
        {
            _preview.CancelPending();
            return true;
        }

        if (_preview.IsShown)
        {
            if (_preview.FindOpen) _preview.CloseFind();
            else ClosePreview();
            return true;
        }

        if (_findRow.Visible)
        {
            _findRow.Escape(() => CloseFind(focusList: true));
            return true;
        }

        if (CancelActivity()) return true;
        if (_list is not { } list) return false;
        if (list.Cancel()) return true;
        if (list.IsSearching)
        {
            list.EndFind();
            return true;
        }

        if (list.MarkedCount > 0)
        {
            list.ClearMarks();
            return true;
        }

        return false;
    }

    /// <summary>Ctrl+F: shows the find row above the list, or takes the focus back to its field. While a preview shows, its own find opens.</summary>
    internal void ShowFind()
    {
        if (_preview.IsShown)
        {
            _preview.OpenFind();
            return;
        }

        if (_list is not { } list) return;
        if (_findRow.Visible)
        {
            _findRow.Field.SetFocus();
            return;
        }

        _findRow.Visible = true;
        UpdateHeaderRow();
        _findRow.Field.SetFocus();
        list.Search(_findRow.Field.Text);
    }

    /// <summary>Closes the find row: its text is cleared and the list ends its search, showing the folder again. The focus goes to the list when asked.</summary>
    /// <param name="focusList">Whether the focus goes to the list.</param>
    internal void CloseFind(bool focusList)
    {
        bool hadFocus = _findRow.Field.HasFocus;

        // The row is hidden first, so that clearing its text does not search again.
        _findRow.Visible = false;
        if (_findRow.Field.Text.Length > 0) _findRow.Field.Text = string.Empty;
        _list?.EndFind();
        UpdateHeaderRow();
        if (focusList || hadFocus) _list?.SetFocus();
    }

    /// <summary>
    /// Alt+C: copies the marked entries, or the cursor's, out of the archive. With a split browser above the archive, the entries go to its other side
    /// after the same confirmation as the browser's copy; without one, the destination is asked for. The selection is made once the destination is
    /// settled, so a question that is cancelled takes nothing. Deleted entries are left out.
    /// </summary>
    internal void CopyOut()
    {
        if (_document is null || _list is not { } list || _preview.IsShown) return;
        IReadOnlyList<FolderEntry> selected = BrowserView.Outermost(list.Selected);
        if (selected.Count == 0) return;
        FolderEntry[] targets = selected.Where(entry => !IsDeleted(entry)).ToArray();
        if (targets.Length == 0)
        {
            Notice?.Invoke($"{Subject(selected)} deleted, so there is nothing to copy.");
            return;
        }

        string baseFolder = EntryPathOf(list.Folder);
        string[] paths = targets.Select(entry => EntryPathOf(entry.FullPath)).ToArray();
        if (OtherFolder() is { } other)
        {
            string subject = targets.Length == 1 ? targets[0].Name : $"{targets.Length} items";
            Confirm.Choose(_app, this, "Copy", $"Copy {subject} to {other}?", ["Copy", "_Cancel"], choice =>
            {
                if (choice == 0) StartCopy(baseFolder, paths, other, createDestination: false);
            });
            return;
        }

        DestinationPrompt.Ask(AskPath, ShowRefusal, "Copy to", Path.GetDirectoryName(_archive) ?? string.Empty, (destination, create) =>
            StartCopy(baseFolder, paths, destination, create));
    }

    // The copy as a job of this tab: the selection is taken from the archive, and the job runs with it. The marks are cleared once the job starts.
    private void StartCopy(string baseFolder, string[] paths, string destination, bool createDestination)
    {
        if (_document is not { } document) return;
        ArchiveSelection selection;
        try
        {
            selection = document.Listing.Select(baseFolder, paths);
        }
        catch (ArgumentException ex)
        {
            ShowRefusal(ex.Message, () => { });
            return;
        }

        var request = new FileJobRequest(FileJobKind.Extract, [_archive], destination)
        {
            CreateDestination = createDestination,
            Extract = new ExtractOptions(ArchiveLayout.AsIs, null) { Selection = selection },
        };
        if (StartJob?.Invoke(request) == true) _list?.ClearMarks();
        else selection.Dispose();
    }

    /// <summary>Alt+X: asks the layout and the target of the whole archive, then extracts it as a job of this tab.</summary>
    internal void ExtractWhole()
    {
        if (_document is null || _preview.IsShown) return;

        // The extract reads the file, which does not have the pending changes.
        if (_document.IsDirty)
        {
            Notice?.Invoke("Save the archive first.");
            return;
        }

        string folder = OtherFolder() ?? Path.GetDirectoryName(_archive) ?? string.Empty;
        ExtractDialog.Ask(_app, this, _archive, folder, FinishExtract);
    }

    // The dialog closed: a read that failed is shown, and an answer starts the job, as the browser's extract does.
    private void FinishExtract(ExtractDialog dialog)
    {
        if (dialog.ReadError is { } error)
        {
            ShowRefusal(error, () => { });
            return;
        }

        if (dialog.Result is not { } answer) return;
        StartJob?.Invoke(new FileJobRequest(FileJobKind.Extract, [_archive], answer.Target) { CreateDestination = answer.CreateParents, Extract = answer.Options });
    }

    /// <summary>Del: deletes the marked entries, or the cursor's, which the save then removes. It asks nothing, since it can be undone.</summary>
    internal void DeleteSelected()
    {
        if (_list is not { } list || Changeable() is not { } document) return;
        IReadOnlyList<FolderEntry> targets = BrowserView.Outermost(list.Selected);
        if (targets.Count == 0) return;
        int count = document.Delete(targets.Select(entry => EntryPathOf(entry.FullPath)).ToArray());
        if (count == 0)
        {
            Notice?.Invoke($"{Subject(targets)} already deleted.");
            return;
        }

        list.ClearMarks();
        ShowListing();
        Edited?.Invoke();
        string items = count == 1 ? "1 item" : $"{count.ToString("N0", CultureInfo.InvariantCulture)} items";
        Notice?.Invoke($"{items} will be deleted when the archive is saved. ^Z undoes it.");
    }

    /// <summary>Ctrl+Z: takes back the last change.</summary>
    internal void Undo()
    {
        if (_document is not { } document || _preview.IsShown) return;
        if (IsSaving()) Notice?.Invoke(ArchiveSession.BeingSaved);
        else if (!document.CanUndo) Notice?.Invoke("Nothing to undo.");
        else
        {
            document.Undo();
            ShowListing();
            Edited?.Invoke();
        }
    }

    /// <summary>Ctrl+Y: puts back the last change taken back.</summary>
    internal void Redo()
    {
        if (_document is not { } document || _preview.IsShown) return;
        if (IsSaving()) Notice?.Invoke(ArchiveSession.BeingSaved);
        else if (!document.CanRedo) Notice?.Invoke("Nothing to redo.");
        else
        {
            document.Redo();
            ShowListing();
            Edited?.Invoke();
        }
    }

    // F5: the preview reads its entry again; the list asks for the archive to be read again.
    private void Reread()
    {
        if (IsSaving()) Notice?.Invoke(ArchiveSession.BeingSaved);
        else if (_preview.IsShown) _preview.Reload();
        else ReadAgain?.Invoke();
    }

    // The document when it takes a change now, else null, after telling the user why it does not.
    private ArchiveDocument? Changeable()
    {
        if (_document is not { } document || _preview.IsShown) return null;
        string? refusal = IsSaving() ? ArchiveSession.BeingSaved : document.ReadOnlyReason;
        if (refusal is null) return document;
        Notice?.Invoke(refusal);
        return null;
    }

    private bool IsDeleted(FolderEntry entry) => _document?.Listing.Find(EntryPathOf(entry.FullPath))?.Change == ArchiveChange.Deleted;

    // The start of a sentence about entries that are deleted: the name of one, or else these items.
    private static string Subject(IReadOnlyList<FolderEntry> entries) => entries.Count == 1 ? $"{entries[0].Name} is" : "These items are";

    // Whether Del has something to delete now, for the hints and the menus.
    private bool CanDelete => _document is { ReadOnlyReason: null } && !IsSaving() && _list is { } list && list.Selected.Any(entry => !IsDeleted(entry));

    private bool CanSave => _document is { IsDirty: true } && !IsSaving();

    private bool CanUndo => _document is { CanUndo: true } && !IsSaving();

    private bool CanRedo => _document is { CanRedo: true } && !IsSaving();

    /// <summary>Left-out entries…: lists the entries that the extraction leaves out, with the reason for each, in the problems dialog.</summary>
    internal void ShowLeftOut()
    {
        if (_document is not { } document || document.Listing.Refused.Count == 0) return;
        IReadOnlyList<FileJobError> errors = document.Listing.Refused.Select(refusal => new FileJobError(refusal.Name, refusal.Reason)).ToArray();
        ProblemsDialog.Show(_app, this, "Left out", errors, () => { });
    }

    // A message the user dismisses, as the browser's errors are.
    private void ShowRefusal(string message, Action closed) => Confirm.Choose(_app, this, "Archive", message, ["_OK"], _ => closed());

    /// <summary>Alt+S: the sort menu under the Name header. It is not shown while a search runs, whose rows are not sorted.</summary>
    internal void ShowSortMenu()
    {
        if (_list is not { } list || list.IsSearching) return;
        System.Drawing.Rectangle anchor = list.HeaderBounds(FileListColumnMenu.Sort) ?? _status.FrameToScreen();
        CommandPalette.ShowContext(_app, anchor, BrowserView.SortMenu(list));
    }

    // The menu of a column: the sort, or a format, beside the anchor, which is the column's header when it is right-clicked.
    private void ShowColumnMenu(FileListColumnMenu menu, System.Drawing.Rectangle anchor)
    {
        IReadOnlyList<PaletteCommand> items = menu switch
        {
            FileListColumnMenu.Sort when _list is { } list => BrowserView.SortMenu(list),
            FileListColumnMenu.Size => BrowserView.SizeMenu(_formats, ApplyFormats),
            FileListColumnMenu.Modified => BrowserView.DateMenu(_formats, ApplyFormats, AskDate),
            FileListColumnMenu.Mode => BrowserView.ModeMenu(_formats, ApplyFormats),
            _ => [],
        };
        CommandPalette.ShowContext(_app, anchor, items);
    }

    // The formats a menu chose: the view shows them, and the workspace keeps them for every browser and tab.
    private void ApplyFormats(FileListFormats formats)
    {
        FormatsChosen?.Invoke(formats);
        SetFormats(formats);
    }

    // Custom… of the date formats: asks until the format is usable. The text is trimmed, and a refused one is shown with the reason; Esc keeps the one in use.
    private void AskDate() => AskDateUntil(ModifiedText.Pattern(_formats.Modified, CultureInfo.CurrentCulture));

    private void AskDateUntil(string initial)
    {
        TextInputDialog.Ask(_app, this, "Date format", initial, typed =>
        {
            if (typed is null) return;
            string format = typed.Trim();
            string? problem = ModifiedText.Problem(format, CultureInfo.CurrentCulture);
            if (problem is null)
            {
                ApplyFormats(_formats with { Modified = format });
                return;
            }

            Confirm.Choose(_app, this, "Date format", problem, ["_OK"], _ => AskDateUntil(typed));
        });
    }

    // The menu of the entry under the cursor, at the point of the right click, or at the cursor.
    private void ShowContextMenu(System.Drawing.Point point) =>
        CommandPalette.ShowContext(_app, new System.Drawing.Rectangle(point, new System.Drawing.Size(1, 1)), CommandGroups());

    private void ShowCommandPalette()
    {
        IEnumerable<PaletteCommand> commands = CommandGroups().SelectMany(group => group);
        CommandPalette.Show(_app, commands.Append(new PaletteCommand("Context menu", Key.F10.WithShift, "⇧F10")).ToArray());
    }

    // The commands of the tab, in groups: those of the entry under the cursor, the changes, the view, and the left-out entries when there are any. The
    // palette and the context menu list them with their keys.
    private IReadOnlyList<PaletteCommand>[] CommandGroups()
    {
        if (_list is not { } list) return [];
        IReadOnlyList<FolderEntry> targets = list.Selected;
        var open = new List<PaletteCommand>();
        if (list.Current is { } current && !list.CurrentIsHeader && !list.IsSearching)
        {
            if (current.IsFolder) open.Add(new PaletteCommand("Open", () => list.Open(current.FullPath), "Enter"));
            else
            {
                open.Add(new PaletteCommand("Open read-only", () => OpenText(EntryPathOf(current.FullPath)), "Enter"));
                open.Add(new PaletteCommand("Preview", () => _preview.Begin(current.FullPath), "Right"));
            }
        }

        var change = new List<PaletteCommand>();
        if (targets.Count > 0)
        {
            change.Add(new PaletteCommand("Copy out…", CopyOut, "Alt+C"));
        }

        change.Add(new PaletteCommand("Extract…", ExtractWhole, "Alt+X"));
        if (CanDelete) change.Add(new PaletteCommand("Delete", DeleteSelected, "Del"));
        if (CanUndo) change.Add(new PaletteCommand("Undo", Undo, "^Z"));
        if (CanRedo) change.Add(new PaletteCommand("Redo", Redo, "^Y"));
        if (CanSave) change.Add(new PaletteCommand("Save", () => SaveRequested?.Invoke(), "^S"));
        List<PaletteCommand> view =
        [
            new("Find", ShowFind, "^F"),
            .. list.IsSearching ? Array.Empty<PaletteCommand>() : [new PaletteCommand("Sort by…", ShowSortMenu, "Alt+S")],
            new("Size format…", () => ShowColumnMenu(FileListColumnMenu.Size, _status.FrameToScreen())),
            new("Date format…", () => ShowColumnMenu(FileListColumnMenu.Modified, _status.FrameToScreen())),
            new("Mode format…", () => ShowColumnMenu(FileListColumnMenu.Mode, _status.FrameToScreen())),
            new("Refresh", Reread, "F5"),
        ];
        if (LeftOutCount > 0) view.Add(new PaletteCommand($"Left-out entries… ({LeftOutCount.ToString("N0", CultureInfo.InvariantCulture)})", ShowLeftOut));
        IReadOnlyList<PaletteCommand>[] groups = [open, change, view];
        return groups.Where(group => group.Count > 0).ToArray();
    }
}
