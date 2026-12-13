using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The commands of the active pane's list: opening, the file operations, the file types, the terminal actions, the split, and the menus that show
/// them.
/// </summary>
internal sealed partial class BrowserView
{
    // The file types the list can show, in the order of the menu. The first shows every entry.
    private static readonly FileTypeFilter[] FileTypes =
    [
        new("All files", null),
        OfExtensions("Markdown files", ".md", ".markdown", ".mdown", ".mkd"),
        OfExtensions("Delimited files", ".csv", ".tsv", ".tab"),
        OfExtensions("Text files", ".txt"),
    ];

    private static FileTypeFilter OfExtensions(string name, params string[] extensions) =>
        new(name, entry => entry.IsFolder || extensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase));

    /// <summary>The message that asks before entries are deleted. Pure.</summary>
    internal static string DeleteQuestion(IReadOnlyList<FolderEntry> entries)
    {
        if (entries.Count == 1)
        {
            FolderEntry entry = entries[0];
            if (entry.IsReparsePoint) return $"Delete the link {entry.Name}? Only the link is deleted, not what it points to.";
            if (entry.IsFolder) return $"Delete the folder {entry.Name}? Everything in it is deleted too.";
            return $"Delete {entry.Name}?";
        }

        string names = string.Join(", ", entries.Take(3).Select(entry => entry.Name));
        string more = entries.Count > 3 ? $" and {entries.Count - 3} more" : string.Empty;
        string folders = entries.Any(entry => entry.IsFolder) ? " Folders are deleted with everything in them." : string.Empty;
        return $"Delete {entries.Count} items: {names}{more}?{folders}";
    }

    // The menus: the groups of the context menu, which the palette lists as one. A group with no command is left out. They are for the active pane.
    private IReadOnlyList<PaletteCommand>[] CommandGroups()
    {
        FileListView list = _active.List;
        IReadOnlyList<FolderEntry> targets = list.Selected;
        bool any = targets.Count > 0;
        bool single = targets.Count == 1;
        var open = new List<PaletteCommand>();
        if (any) open.Add(new PaletteCommand("Open", OpenSelected, "Enter"));
        if (single && !targets[0].IsFolder) open.Add(new PaletteCommand("Open with…", OpenWithSelected));

        var change = new List<PaletteCommand> { new("New folder…", NewFolder, "^N"), new("New file…", NewFile) };
        if (single) change.Add(new PaletteCommand("Rename…", Rename, "^R"));
        if (any)
        {
            string copyText = Other is null ? "Copy…" : "Copy to other side";
            string moveText = Other is null ? "Move…" : "Move to other side";
            change.Add(new PaletteCommand(copyText, () => CopyOrMove(FileJobKind.Copy), "Alt+C"));
            change.Add(new PaletteCommand(moveText, () => CopyOrMove(FileJobKind.Move), "Alt+M"));
            change.Add(new PaletteCommand("Delete", Delete, "Del"));
        }

        IReadOnlyList<PaletteCommand> copy = single ? _host.CopyPathItems(targets[0].FullPath) : [];
        var view = new List<PaletteCommand>
        {
            new("Find", ShowFind, "^F"),
            new("File types…", ChooseFileType),
            new("Refresh", list.Refresh, "F5"),
            _panes.Count > 1 ? new PaletteCommand("Close split", ToggleSplit, "F6") : new PaletteCommand("Split", ToggleSplit, "F6"),
        };
        if (Other is { } other) view.Add(new PaletteCommand("Other side to this folder", () => other.List.Open(_active.Folder)));
        var terminal = new List<PaletteCommand>
        {
            new("Open shell here", () => _host.RunTerminalAction(TerminalAction.OpenShell, list.Folder)),
            new("Run command…", () => _host.RunTerminalAction(TerminalAction.RunCommand, list.Folder)),
        };
        IReadOnlyList<PaletteCommand>[] groups = [open, change, copy, view, terminal];
        return groups.Where(group => group.Count > 0).ToArray();
    }

    private void ShowContextMenu(System.Drawing.Point point) =>
        ShowMenu(new System.Drawing.Rectangle(point, new System.Drawing.Size(1, 1)), CommandGroups());

    private void ShowCommandPalette() => ShowPalette(CommandGroups().SelectMany(group => group).ToArray());

    // Shift+F1: the copy items of the cursor's entry, beside its row.
    private void ShowCopyItemsOfCursor()
    {
        FileListView list = _active.List;
        if (list.Current is not { } entry) return;
        System.Drawing.Rectangle anchor = list.CursorBounds
            ?? new System.Drawing.Rectangle(list.ViewportToScreen(new System.Drawing.Point(0, 1)), new System.Drawing.Size(1, 1));
        ShowMenu(anchor, [_host.CopyPathItems(entry.FullPath)]);
    }

    // Open: a folder is entered; a file is opened. With several marked entries each file opens in order and the folders are skipped.
    private void OpenSelected()
    {
        FileListView list = _active.List;
        IReadOnlyList<FolderEntry> targets = list.Selected;
        if (targets.Count == 1)
        {
            FolderEntry entry = targets[0];
            if (entry.IsFolder) list.Open(entry.FullPath);
            else _host.OpenFile(entry.FullPath);
            return;
        }

        foreach (FolderEntry entry in targets.Where(entry => !entry.IsFolder)) _host.OpenFile(entry.FullPath);
    }

    private void OpenWithSelected()
    {
        if (_active.List.Selected is { Count: 1 } targets && !targets[0].IsFolder) _host.OpenWith(targets[0].FullPath);
    }

    // A menu of the types, with a dot at the current one, under the status that names it.
    private void ChooseFileType()
    {
        FileTypeFilter? current = _active.FileType;
        PaletteCommand[] choices =
        [
            .. FileTypes.Select(type => new PaletteCommand(
                $"{((current ?? FileTypes[0]) == type ? "●" : " ")} {type.Name}", () => _active.SetFileType(type))),
        ];
        ShowMenu(_active.StatusLabel.FrameToScreen(), [choices]);
    }

    // Asks for a name until the attempt succeeds or the user cancels. The attempt returns the message for a refused name, which is shown before the
    // name is asked for again, with the text that was typed.
    private void AskUntilDone(string title, string initial, Func<string, string?> attempt)
    {
        string text = initial;
        while (AskName(title, text) is { } typed)
        {
            string? refusal = attempt(typed);
            if (refusal is null) return;
            _host.ShowError(refusal);
            text = typed;
        }
    }

    // The new folder is selected in the active pane, and the other pane is read again, since it may show the parent folder.
    private void NewFolder()
    {
        BrowserPane pane = _active;
        string parent = pane.List.Folder;
        string? created = null;
        AskUntilDone("New folder", string.Empty, name =>
        {
            string? problem = FileOperations.CheckName(name);
            if (problem is not null) return problem;
            try
            {
                created = FileOperations.CreateFolder(parent, name);
                return null;
            }
            catch (FileOperationException ex)
            {
                return ex.Message;
            }
        });
        if (created is null) return;
        if (pane.List.IsSearching) pane.List.Refresh();
        else pane.List.Reveal(created);
        RefreshOther();
    }

    // A new file is opened in its editor, which creates it when it is saved. A name that is taken is refused: the editor would open that file.
    private void NewFile()
    {
        string parent = _active.List.Folder;
        AskUntilDone("New file", string.Empty, name =>
        {
            string? problem = FileOperations.CheckName(name);
            if (problem is not null) return problem;
            string path = Path.Join(parent, name);
            if (File.Exists(path) || Directory.Exists(path)) return $"'{name}' already exists in '{parent}'.";
            _host.OpenFile(path);
            return null;
        });
    }

    private void Rename()
    {
        BrowserPane pane = _active;
        if (pane.List.Selected is not { Count: 1 } targets) return;
        FolderEntry entry = targets[0];
        string? refusal = _host.GuardFileOperation("rename", entry.FullPath);
        if (refusal is not null)
        {
            _host.ShowError(refusal);
            return;
        }

        string? renamed = null;
        AskUntilDone("Rename", entry.Name, name =>
        {
            if (name == entry.Name)
            {
                renamed = entry.FullPath;
                return null;
            }

            string? problem = FileOperations.CheckName(name);
            if (problem is not null) return problem;
            try
            {
                renamed = FileOperations.Rename(entry.FullPath, name);
                return null;
            }
            catch (FileOperationException ex)
            {
                return ex.Message;
            }
        });
        if (renamed is null) return;
        if (pane.List.IsSearching) pane.List.Refresh();
        else pane.List.Reveal(renamed);
        RefreshOther();
    }

    /// <summary>The entries without those inside another of the entries, which go with it. Search results can have both. Pure.</summary>
    internal static IReadOnlyList<FolderEntry> Outermost(IReadOnlyList<FolderEntry> entries)
    {
        var folders = new HashSet<string>(
            entries.Where(entry => entry.IsFolder && !entry.IsReparsePoint).Select(entry => entry.FullPath), PathComparison.Comparer);
        bool IsInside(FolderEntry entry)
        {
            for (string? parent = Path.GetDirectoryName(entry.FullPath); parent is not null; parent = Path.GetDirectoryName(parent))
            {
                if (folders.Contains(parent)) return true;
            }

            return false;
        }

        return entries.Where(entry => !IsInside(entry)).ToArray();
    }

    // Every entry is guarded first: one refusal refuses all. The confirmation's default is Delete, which the user started. The deletion runs as a job,
    // and the panes are read again when it ends.
    private void Delete()
    {
        IReadOnlyList<FolderEntry> targets = Outermost(_active.List.Selected);
        if (targets.Count == 0) return;
        if (!Guarded("delete", targets)) return;
        if (Choose("Delete", DeleteQuestion(targets), ["_Delete", "_Cancel"]) != 0) return;
        StartJob(FileJobKind.Delete, targets, null);
    }

    // Copies or moves the marked entries, or the cursor's, to the other pane's folder when split, else to a folder the user types. A move guards the
    // entries first, as a delete does. The job starts only once the destination is settled.
    private void CopyOrMove(FileJobKind kind)
    {
        IReadOnlyList<FolderEntry> targets = Outermost(_active.List.Selected);
        if (targets.Count == 0) return;
        if (kind == FileJobKind.Move && !Guarded("move", targets)) return;
        string verb = FileJobRunner.Verb(kind);
        string? destination;
        if (Other is { } other)
        {
            destination = other.Folder;
            string subject = targets.Count == 1 ? targets[0].Name : $"{targets.Count} items";

            // The button has no hot key: it would be Alt+C or Alt+M, so holding the key that asks the question would also answer it.
            if (Choose(verb, $"{verb} {subject} to {destination}?", [verb, "_Cancel"]) != 0) return;
        }
        else
        {
            destination = AskDestination($"{verb} to", _active.List.Folder);
            if (destination is null) return;
        }

        StartJob(kind, targets, destination);
    }

    // The folder the user types, resolved as the path field resolves it. A name that is not an existing folder is refused and asked again.
    private string? AskDestination(string title, string folder)
    {
        string? destination = null;
        AskUntilDone(title, folder, typed =>
        {
            string? resolved = ResolvePath(typed, folder);
            if (resolved is null || !Directory.Exists(resolved)) return $"'{typed}' is not an existing folder.";
            destination = resolved;
            return null;
        });
        return destination;
    }

    // The first refusal is shown, and no entry is changed. True when every entry may go ahead.
    private bool Guarded(string operation, IReadOnlyList<FolderEntry> targets)
    {
        foreach (FolderEntry entry in targets)
        {
            string? refusal = _host.GuardFileOperation(operation, entry.FullPath);
            if (refusal is not null)
            {
                _host.ShowError(refusal);
                return false;
            }
        }

        return true;
    }

    // The job takes the entries; the marks of the list are cleared when it starts, since the job now works on them.
    private void StartJob(FileJobKind kind, IReadOnlyList<FolderEntry> targets, string? destination)
    {
        var paths = targets.Select(entry => entry.FullPath).ToArray();
        if (_host.StartFileJob(new FileJobRequest(kind, paths, destination))) _active.List.ClearMarks();
    }
}
