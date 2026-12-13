using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>The commands of the list: opening, the file operations, the file types, the terminal actions, and the menus that show them.</summary>
internal sealed partial class BrowserView
{
    // The file types the list can show. Folders are always shown. Null shows every entry.
    private sealed record FileTypeFilter(string Name, Func<FolderEntry, bool>? Shows);

    private static FileTypeFilter OfExtensions(string name, params string[] extensions) =>
        new(name, entry => entry.IsFolder || extensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase));

    private static readonly FileTypeFilter[] FileTypes =
    [
        new("All files", null),
        OfExtensions("Markdown files", ".md", ".markdown", ".mdown", ".mkd"),
        OfExtensions("Delimited files", ".csv", ".tsv", ".tab"),
        OfExtensions("Text files", ".txt"),
    ];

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

    // The menus: the groups of the context menu, which the palette lists as one. A group with no command is left out.
    private IReadOnlyList<PaletteCommand>[] CommandGroups()
    {
        IReadOnlyList<FolderEntry> targets = _list.Selected;
        bool any = targets.Count > 0;
        bool single = targets.Count == 1;
        var open = new List<PaletteCommand>();
        if (any) open.Add(new PaletteCommand("Open", OpenSelected, "Enter"));
        if (single && !targets[0].IsFolder) open.Add(new PaletteCommand("Open with…", OpenWithSelected));

        var change = new List<PaletteCommand> { new("New folder…", NewFolder, "^N"), new("New file…", NewFile) };
        if (single) change.Add(new PaletteCommand("Rename…", Rename, "^R"));
        if (any) change.Add(new PaletteCommand("Delete", Delete, "Del"));

        IReadOnlyList<PaletteCommand> copy = single ? _host.CopyPathItems(targets[0].FullPath) : [];
        var view = new List<PaletteCommand>
        {
            new("Find", ShowFind, "^F"),
            new("File types…", ChooseFileType),
            new("Refresh", _list.Refresh, "F5"),
        };
        var terminal = new List<PaletteCommand>
        {
            new("Open shell here", () => _host.RunTerminalAction(TerminalAction.OpenShell, _list.Folder)),
            new("Run command…", () => _host.RunTerminalAction(TerminalAction.RunCommand, _list.Folder)),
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
        if (_list.Current is not { } entry) return;
        System.Drawing.Rectangle anchor = _list.CursorBounds
            ?? new System.Drawing.Rectangle(_list.ViewportToScreen(new System.Drawing.Point(0, 1)), new System.Drawing.Size(1, 1));
        ShowMenu(anchor, [_host.CopyPathItems(entry.FullPath)]);
    }

    // Open: a folder is entered; a file is opened. With several marked entries each file opens in order and the folders are skipped.
    private void OpenSelected()
    {
        IReadOnlyList<FolderEntry> targets = _list.Selected;
        if (targets.Count == 1)
        {
            FolderEntry entry = targets[0];
            if (entry.IsFolder) _list.Open(entry.FullPath);
            else _host.OpenFile(entry.FullPath);
            return;
        }

        foreach (FolderEntry entry in targets.Where(entry => !entry.IsFolder)) _host.OpenFile(entry.FullPath);
    }

    private void OpenWithSelected()
    {
        if (_list.Selected is { Count: 1 } targets && !targets[0].IsFolder) _host.OpenWith(targets[0].FullPath);
    }

    // A menu of the types, with a dot at the current one, under the status that names it.
    private void ChooseFileType()
    {
        PaletteCommand[] choices =
        [
            .. FileTypes.Select(type => new PaletteCommand(
                $"{((_fileType ?? FileTypes[0]) == type ? "●" : " ")} {type.Name}", () => ShowFileType(type))),
        ];
        ShowMenu(_status.FrameToScreen(), [choices]);
    }

    private void ShowFileType(FileTypeFilter type)
    {
        _fileType = type.Shows is null ? null : type;
        _list.Filter = type.Shows;
        UpdateStatus();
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

    private void NewFolder()
    {
        string parent = _list.Folder;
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
        if (_list.IsSearching) _list.Refresh();
        else _list.Reveal(created);
    }

    // A new file is opened in its editor, which creates it when it is saved. A name that is taken is refused: the editor would open that file.
    private void NewFile()
    {
        string parent = _list.Folder;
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
        if (_list.Selected is not { Count: 1 } targets) return;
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
        if (_list.IsSearching) _list.Refresh();
        else _list.Reveal(renamed);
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

    // Every entry is guarded first: one refusal refuses all. The confirmation's default is Delete, which the user started. The entries are deleted in
    // order, and the first failure stops them. The list is read again in any case.
    private void Delete()
    {
        IReadOnlyList<FolderEntry> targets = Outermost(_list.Selected);
        if (targets.Count == 0) return;
        foreach (FolderEntry entry in targets)
        {
            string? refusal = _host.GuardFileOperation("delete", entry.FullPath);
            if (refusal is not null)
            {
                _host.ShowError(refusal);
                return;
            }
        }

        if (Choose("Delete", DeleteQuestion(targets), ["_Delete", "_Cancel"]) != 0) return;
        try
        {
            foreach (FolderEntry entry in targets) FileOperations.Delete(entry.FullPath);
        }
        catch (FileOperationException ex)
        {
            _host.ShowError(ex.Message);
        }
        finally
        {
            _list.Refresh();
        }
    }
}
