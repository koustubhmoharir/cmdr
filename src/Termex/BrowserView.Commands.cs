using System.Globalization;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Termex;

/// <summary>
/// The commands of the active pane's list: opening, the file operations, the file types, the terminal actions, the split, and the menus that show
/// them.
/// </summary>
internal sealed partial class BrowserView
{
    /// <summary>Keep the selected names and the consequences of deletion visually separate.</summary>
    /// <param name="entries">The entries to delete.</param>
    /// <param name="permanent">Whether the user asked for the permanent delete, whose question does not speak of the Trash.</param>
    internal static List<DialogField> DeleteQuestion(IReadOnlyList<FolderEntry> entries, bool permanent = false)
    {
        var fields = new List<DialogField>();
        if (entries.Count > 1) fields.Add(new("Selected", $"{entries.Count:N0} items"));
        foreach (var entry in entries.Take(3))
        {
            string label = entry.IsReparsePoint ? "Link" : entry.IsFolder ? "Folder" : "File";
            fields.Add(new(label, entry.Name, entry.IsFolder ? FieldKind.Folder : FieldKind.File));
        }
        if (entries.Count > 3) fields.Add(new("", $"and {entries.Count - 3:N0} more"));
        bool folder = entries.Any(entry => entry.IsFolder && !entry.IsReparsePoint);
        if (folder && !permanent) fields.Add(new("", "Deleting a folder also deletes its contents.", FieldKind.Warning));
        if (entries.Any(entry => entry.IsReparsePoint))
            fields.Add(new("", "Deleting a link leaves its target intact."));
        string consequence = !permanent ? $"Permanent deletion bypasses the {TrashBin.Name}."
            : !folder ? "This can't be undone."
            : entries.Count == 1 ? "The folder and everything in it will be deleted. This can't be undone."
            : "Folders are deleted with everything in them. This can't be undone.";
        fields.Add(new("", consequence, FieldKind.Warning));
        return fields;
    }

    private const string GoToTargetName = "Go to link target";

    // Each command has one main menu, by what it acts on: the item menu has the commands of the cursor's entry or the marked ones, and the folder menu
    // those of the folder and of the view. The palette lists all of them, under headings. A group with no command is left out. They are for the
    // active pane.
    private static IReadOnlyList<PaletteCommand>[] Groups(params IEnumerable<PaletteCommand>[] groups) =>
        groups.Select(group => (IReadOnlyList<PaletteCommand>)group.ToArray()).Where(group => group.Count > 0).ToArray();

    private static IEnumerable<PaletteCommand> Under(string section, IEnumerable<PaletteCommand> commands) =>
        commands.Select(command => command with { Section = section });

    // The item menu. It is empty when there is no item: an empty folder, or a header that has nothing to do.
    private IReadOnlyList<PaletteCommand>[] ItemGroups()
    {
        FileListView list = _active.List;
        IReadOnlyList<FolderEntry> targets = list.Selected;
        bool any = targets.Count > 0;
        bool single = targets.Count == 1;
        var open = new List<PaletteCommand>();
        if (any) open.Add(new PaletteCommand("Open", OpenSelected, "Enter"));
        if (single && !targets[0].IsFolder) open.Add(new PaletteCommand("Open with…", OpenWithSelected, "^Enter"));
        if (single && list.CanPreviewCurrent && PathComparison.Comparer.Equals(list.Current!.FullPath, targets[0].FullPath))
        {
            open.Add(new PaletteCommand("Preview", list.PreviewCurrent, "→"));
        }

        if (single && targets[0].Link != EntryLink.None)
        {
            BrowserPane pane = _active;
            string link = targets[0].FullPath;
            open.Add(new PaletteCommand(GoToTargetName, () => GoToLinkTarget(pane, link)));
        }

        var change = new List<PaletteCommand>();
        if (!IsTemporary && any)
        {
            string copyText = Other is null ? "Copy…" : "Copy to other side";
            string moveText = Other is null ? "Move…" : "Move to other side";
            change.Add(new PaletteCommand(copyText, () => CopyOrMove(FileJobKind.Copy), "Alt+C"));
            change.Add(new PaletteCommand(moveText, () => CopyOrMove(FileJobKind.Move), "Alt+M"));
            if (single) change.Add(new PaletteCommand("Rename…", Rename, "^R / F2"));
            if (IsArchive(list.Current)) change.Add(new PaletteCommand("Extract…", Extract, "Alt+X"));
            if (targets.Any(IsBlocked)) change.Add(new PaletteCommand("Unblock", UnblockSelected));
            change.Add(new PaletteCommand("Delete", () => Delete(false), "Del"));
        }

        if (CopyTarget is { } into && any) change.Add(new PaletteCommand($"Copy into {into.Name}", CopyToTarget, "Alt+C"));

        IReadOnlyList<PaletteCommand> copy = single ? _host.CopyPathItems(targets[0].FullPath) : [];
        var find = new List<PaletteCommand>(PinCommands());
        if (_active.IsNameFind) find.AddRange(NameFindCommands());
        if (list.IsSearching && list.Current is { IsFolder: true } && !list.CurrentIsHeader)
        {
            find.Add(new PaletteCommand("Hide folder from the search", list.HideCurrent, "^D"));
        }

        return Groups(open, change, copy, find);
    }

    private List<PaletteCommand> NewCommands()
    {
        var commands = new List<PaletteCommand> { new("New file…", () => NewItem(FileButton), "^N") };
        if (!IsTemporary) commands.Add(new("New folder…", () => NewItem(FolderButton), "^Shift+N"));
        commands.Add(new("New scratchpad…", NewScratchpad));
        return commands;
    }

    private PaletteCommand GoToFolderCommand() => new("Go to folder…", _active.FocusPath, "Alt+D / ^L");

    private PaletteCommand[] FindByCommands() =>
    [
        new("Find by name", ShowFind, "^F"),
        new("Find in files", ShowContentFind, "Alt+F"),
    ];

    // The sort menu is left out during a search, whose rows are not sorted.
    private IEnumerable<PaletteCommand> SortCommands() => _active.List.IsSearching
        ? []
        : [new PaletteCommand("Sort by…", () => ChooseColumnMenu(FileListColumnMenu.Sort), "Alt+S")];

    private PaletteCommand FileTypesCommand() => new("File types…", ChooseFileType, "Alt+E");

    private IEnumerable<PaletteCommand> SplitCommands()
    {
        if (IsTemporary)
        {
            yield return new PaletteCommand("Move to tab", () => _host.NewBrowserTab(this), "^T");
            yield break;
        }

        yield return _panes.Count > 1 ? new PaletteCommand("Close this side", ToggleSplit, "F6") : new PaletteCommand("Split", ToggleSplit, "F6");
        yield return new PaletteCommand("New browser tab", () => _host.NewBrowserTab(this), "⇧F6");
    }

    private IEnumerable<PaletteCommand> OtherSideCommands()
    {
        if (Other is not { } other) return [];
        return [new PaletteCommand("Other side to this folder", () => other.List.Open(_active.Folder))];
    }

    private PaletteCommand[] TerminalCommands()
    {
        string folder = _active.List.Folder;
        string? file = FileToRun();
        return
        [
            new("Open shell here", () => _host.RunTerminalAction(TerminalAction.OpenShell, folder)),
            new("Run command…", () => _host.RunTerminalAction(TerminalAction.RunCommand, folder, file)),
        ];
    }

    // What Run command starts with: the previewed file, or else the one entry that Open with would take, when it is a file.
    private string? FileToRun()
    {
        if (_active.IsPreviewing) return File.Exists(_active.PreviewPath) ? _active.PreviewPath : null;
        return _active.List.Selected is { Count: 1 } targets && IsRunnable(targets[0]) ? targets[0].FullPath : null;
    }

    // A file, or a link to one.
    private static bool IsRunnable(FolderEntry entry) => !entry.IsFolder && entry.Link != EntryLink.Broken;

    // Expanding and collapsing all the rows of a find. Alt+0 does the one of the two that it would do now, so only that one has its key.
    private static IEnumerable<PaletteCommand> FoldCommands(FileListView list)
    {
        if (!list.IsSearching || !list.CanCollapseAll) yield break;
        yield return new PaletteCommand("Expand all", list.ExpandAll, list.IsAnyCollapsed ? "Alt+0" : string.Empty);
        yield return new PaletteCommand("Collapse all", list.CollapseAll, list.IsAnyCollapsed ? string.Empty : "Alt+0");
    }

    // Going to the folders that the find has searched.
    private static IEnumerable<PaletteCommand> ScopeCommands(FileListView list)
    {
        if (list.CanScopeBack) yield return new PaletteCommand("Search the previous folder", list.ScopeBack, "Alt+←");
        if (list.CanScopeForward) yield return new PaletteCommand("Search the next folder", list.ScopeForward, "Alt+→");
    }

    private IReadOnlyList<PaletteCommand>[] FolderGroups()
    {
        FileListView list = _active.List;
        PaletteCommand[] find = [GoToFolderCommand(), .. PinFolderCommands(), .. FindByCommands(), .. FoldCommands(list), .. ScopeCommands(list)];
        PaletteCommand[] view = [.. SortCommands(), FileTypesCommand(), new("Column formats…", ChooseFormats), new("Refresh", RefreshActive, "F5")];
        PaletteCommand[] split = [.. SplitCommands(), .. OtherSideCommands()];

        // A find has more commands, so its last three groups are joined, and the menu still fits 80 by 24.
        return list.IsSearching
            ? Groups(NewCommands(), find, [.. view, .. split, .. TerminalCommands()])
            : Groups(NewCommands(), find, view, split, TerminalCommands());
    }

    private void ShowItemMenu(System.Drawing.Point point)
    {
        if (_active.IsPreviewing)
        {
            ShowPreviewMenu(_active);
            return;
        }

        IReadOnlyList<PaletteCommand>[] groups = ItemGroups();
        if (groups.Length == 0) _host.ShowInfo("No item here. ⇧F10 shows the folder's commands.");
        else ShowMenu(PointAnchor(point), groups);
    }

    private void ShowFolderMenu(System.Drawing.Point point) => ShowMenu(PointAnchor(point), FolderGroups());

    private static System.Drawing.Rectangle PointAnchor(System.Drawing.Point point) => new(point, new System.Drawing.Size(1, 1));

    // Where the folder menu opens for its key: at the top of the list's rows.
    private static System.Drawing.Point FolderMenuPoint(FileListView list) => list.ViewportToScreen(new System.Drawing.Point(2, 1));

    // At the pointer of a right-click, or else, for the key, at the top of the preview.
    private void ShowPreviewMenu(BrowserPane pane, System.Drawing.Point? at = null)
    {
        pane.Preview.FocusedPart.SetFocus();
        MakeActive(pane);
        ShowMenu(PointAnchor(at ?? pane.Preview.ViewportToScreen(new System.Drawing.Point(2, 0))), PreviewGroups());
    }

    private void ShowCommandPalette() => ShowPalette(_active.IsPreviewing ? PreviewPalette() : ListPalette());

    // Every command of the list: those of the menus, and the keys that no menu has.
    private IReadOnlyList<PaletteCommand> ListPalette()
    {
        FileListView list = _active.List;
        var item = ItemGroups().SelectMany(group => group).ToList();
        int delete = item.FindIndex(command => command.Name == "Delete");
        if (delete >= 0) item.Insert(delete + 1, new PaletteCommand("Delete permanently", () => Delete(true), "Shift+Del"));
        if (list.Current is not null && !list.CurrentIsHeader) item.Add(new PaletteCommand("Mark", () => list.NewKeyDownEvent(Key.Space), "Space"));
        item.Add(new PaletteCommand("Item menu", Key.F10, "F10"));

        var folder = new List<PaletteCommand>(NewCommands()) { GoToFolderCommand() };
        folder.AddRange(PinFolderCommands());
        if (!list.IsSearching)
        {
            folder.Add(new PaletteCommand("Parent folder", list.Up, "← / Alt+↑"));
            folder.Add(new PaletteCommand("Back", list.Back, "Alt+←"));
            if (list.CanGoForward) folder.Add(new PaletteCommand("Forward", list.Forward, "Alt+→"));
        }

        if (list.Entries.Count > 0) folder.Add(new PaletteCommand("Mark all", () => list.NewKeyDownEvent(Key.A.WithCtrl), "^A"));
        folder.AddRange(OtherSideCommands());
        folder.AddRange(TerminalCommands());
        folder.AddRange(ScopeCommands(list));
        folder.Add(new PaletteCommand("Folder menu", Key.F10.WithShift, "⇧F10"));

        PaletteCommand[] view =
        [
            .. FindByCommands(),
            .. SortCommands(),
            FileTypesCommand(),
            .. FormatCommands(),
            new("Refresh", RefreshActive, "F5"),
            .. SplitCommands(),
            .. FoldCommands(list),
        ];
        return [.. Under("Item", item), .. Under("Folder", folder), .. Under("View", view)];
    }

    // The commands of a shown preview, in the groups of its menu. The keys are the preview's, and each command raises its key. The archive tab shows
    // the same menu for its preview.
    internal static IReadOnlyList<PaletteCommand>[] PreviewMenuGroups(
        FilePreview preview, IReadOnlyList<PaletteCommand> copy, Action? goToTarget = null)
    {
        bool cursor = preview.ShowsCursor;
        var open = new List<PaletteCommand> { new("Open", Key.Enter, "Enter") };
        if (goToTarget is not null) open.Add(new PaletteCommand(GoToTargetName, goToTarget));
        if (cursor) open.Add(new PaletteCommand("Copy", FilePreview.CopyKey, "^C"));
        // A message about a link has no lines to go to, and always wraps.
        PaletteCommand[] goToLine = preview.ShowsMessage ? [] : [new("Go to line…", () => preview.GoToLine(), "^G")];
        PaletteCommand[] format = preview.FormatCommandName is { } name ? [new(name, FilePreview.FormatKey, "Alt+⇧F")] : [];
        PaletteCommand[] wrap = preview.ShowsMessage
            ? []
            : [new("Word wrap", Key.W.WithAlt, "Alt+W"), .. format, new(SyntaxChoices.CommandName, preview.ChooseLanguage)];
        PaletteCommand[] view =
        [
            new("Find…", FilePreview.FindKey, "^F"),
            .. goToLine,
            new("Find next", Key.F3, "F3"),
            new("Find previous", Key.F3.WithShift, "⇧F3"),
            .. wrap,
            new(cursor ? "Hide cursor" : "Show cursor", FilePreview.CursorKey, "Space"),
        ];
        PaletteCommand[] close = [new("Close", Key.Esc, "Esc"), new("Refresh", Key.F5, "F5")];
        return Groups(open, view, copy, close);
    }

    private IReadOnlyList<PaletteCommand>[] PreviewGroups()
    {
        BrowserPane pane = _active;
        string path = pane.PreviewPath!;
        return PreviewMenuGroups(pane.Preview, _host.CopyPathItems(path), pane.Preview.LinkTarget is null ? null : () => GoToLinkTarget(pane, path));
    }

    // Every command of a preview: its menu, and the browser's keys that work while it shows.
    private IReadOnlyList<PaletteCommand> PreviewPalette()
    {
        string file = _active.PreviewPath!;
        IReadOnlyList<PaletteCommand>[] menu = PreviewGroups();
        IReadOnlyList<PaletteCommand> copy = _host.CopyPathItems(file);
        var names = copy.Select(command => command.Name).ToHashSet();
        var commands = menu.SelectMany(group => group).ToList();
        PaletteCommand[] item = [.. commands.Where(command => command.Name is "Open" or "Copy" or GoToTargetName || names.Contains(command.Name))];
        PaletteCommand[] folder = [new("Go to folder…", Key.L.WithCtrl, "Alt+D / ^L"), .. TerminalCommands()];
        PaletteCommand[] view =
        [
            .. commands.Where(command => command.Name is not ("Open" or "Copy" or GoToTargetName) && !names.Contains(command.Name)),
            .. SplitCommands(),
            new("Preview menu", Key.F10, "F10"),
        ];
        return [.. Under("Item", item), .. Under("Folder", folder), .. Under("View", view)];
    }

    // The screen area where a menu for the cursor's entry opens: the cursor's row, or else a cell at the list's top when the row is not shown.
    private static System.Drawing.Rectangle CursorAnchor(FileListView list) =>
        list.CursorBounds ?? new System.Drawing.Rectangle(list.ViewportToScreen(new System.Drawing.Point(0, 1)), new System.Drawing.Size(1, 1));

    // Open: on the cursor's entry it does what Enter does on the row. One marked entry elsewhere is opened as Enter opens an entry of its kind. With
    // several marked entries each file opens in order and the folders are skipped.
    private void OpenSelected()
    {
        FileListView list = _active.List;
        IReadOnlyList<FolderEntry> targets = list.Selected;
        if (targets.Count == 1)
        {
            if (!list.CurrentIsHeader && list.Current is { } current && PathComparison.Comparer.Equals(current.FullPath, targets[0].FullPath))
            {
                list.ActivateCurrent();
                return;
            }

            FolderEntry entry = targets[0];
            if (!entry.IsFolder) OpenFromPane(_active, entry.FullPath);
            else if (_active.IsNameFind && list.SearchTerms.Length == 0) ShowRecentFolder(_active, entry.FullPath);
            else if (list.IsSearching) list.Narrow(entry.FullPath);
            else list.Open(entry.FullPath);
            return;
        }

        // The files are checked together, since an empty find closes at the first one that opens, and the others are then opened without it.
        FolderEntry[] files = targets.Where(entry => !entry.IsFolder).ToArray();
        if (_active.IsNameFind && !AllExist(files)) return;
        foreach (FolderEntry entry in files) OpenFromPane(_active, entry.FullPath);
    }

    // Open with, for the one entry that is a file or a link: from the menu beside the cursor's row, which Ctrl+Enter and the menu share. A link's menu also
    // goes to its target, which is all it has for a link to a folder. In the name find the file must still exist, and the find closes once it is opened
    // when it was empty, as Enter closes it.
    private void OpenWithSelected()
    {
        FileListView list = _active.List;
        if (list.Selected is not { Count: 1 } targets) return;
        FolderEntry entry = targets[0];
        if (entry.IsFolder && entry.Link == EntryLink.None) return;
        BrowserPane pane = _active;
        string path = entry.FullPath;
        Action? goToTarget = entry.Link == EntryLink.None ? null : () => GoToLinkTarget(pane, path);
        string folder = list.Folder;
        Action? Run(string file) => IsRunnable(entry) ? () => _host.RunTerminalAction(TerminalAction.RunCommand, folder, file) : null;
        if (pane.IsNameFind && !entry.IsFolder) OpenFindFile(pane, path, file => _host.OpenWith(file, CursorAnchor(list), goToTarget, Run(file)));
        else _host.OpenWith(path, CursorAnchor(list), goToTarget, Run(path));
    }

    // Shows the folder of a link's target in the link's pane, with the cursor on the target. The target is resolved now, since the link may have changed
    // since the menu was made. A target that does not exist leaves the nearest folder that does, and links that loop lead nowhere.
    private void GoToLinkTarget(BrowserPane pane, string link)
    {
        if (SymbolicLinks.TargetOf(link) is not { } target)
        {
            _host.ShowInfo($"{Path.GetFileName(link)} is no longer a link.");
            return;
        }

        bool broken = SymbolicLinks.KindOf(link) == EntryLink.Broken;
        if (broken && SymbolicLinks.IsLoop(link))
        {
            _host.ShowInfo(PreviewText.LoopMessage(link));
            return;
        }

        pane.ClosePreview();
        LeaveFind(pane);
        if (broken)
        {
            string parent = Path.GetDirectoryName(target) ?? target;
            if (FolderListing.NearestReadable(parent, pane.List.Folder) is { } nearest) pane.List.Open(nearest);
            _host.ShowInfo($"{target} does not exist.");
        }
        else
        {
            // A file type that hides the target would leave the cursor elsewhere.
            var entry = new FolderEntry(Path.GetFileName(target), target, Directory.Exists(target), false, null, null);
            if (pane.FileType?.Shows is { } shows && !shows(entry)) pane.SetFileType(null);
            pane.List.Reveal(target);
        }

        pane.List.SetFocus();
    }

    // Ends a find, so that the list can show another folder.
    private static void LeaveFind(BrowserPane pane)
    {
        if (!pane.List.IsSearching) return;
        if (pane.List.SearchMode == FindMode.Content) pane.CloseContentFind(focusList: true);
        else pane.CloseFindRow(focusList: true);
    }

    // The entries of an operation that no longer exist, such as a recent file that was removed since the list was made, are reported, and then nothing
    // is changed. True when every entry exists, so the operation may go ahead.
    private bool AllExist(IReadOnlyList<FolderEntry> targets)
    {
        foreach (FolderEntry entry in targets)
        {
            // A link whose target is gone is still an entry, which can be deleted or renamed, so the check does not follow it.
            if (Path.Exists(entry.FullPath)) continue;
            _host.ShowError(this, $"File no longer exists: {entry.FullPath}");
            return false;
        }

        return true;
    }

    // A menu of the types, with a dot at the current one, under the status that names it: all files and the groups, the extensions of the files in the
    // folder, and a list that is typed. The key text of a choice is the number of files of the folder it would show, whatever the current filter and find.
    private void ChooseFileType()
    {
        BrowserPane pane = _active;
        System.Drawing.Rectangle anchor = pane.StatusBounds;
        FileTypeFilter? current = pane.FileType;
        IReadOnlyList<(string Extension, int Count)> counted = FileTypeChoices.CountExtensions(pane.List.FolderEntries);
        Dictionary<string, int> ofExtension = counted.ToDictionary(item => item.Extension, item => item.Count, StringComparer.Ordinal);

        PaletteCommand Choice(FileTypeFilter type, int count) => FileListMenus.Choice(
            type.Name, count > 0 ? count.ToString("N0", CultureInfo.InvariantCulture) : string.Empty, current?.Name == type.Name, () => pane.SetFileType(type));

        PaletteCommand[] groups =
        [
            FileListMenus.Choice("All files", string.Empty, current is null, () => pane.SetFileType(null)),
            .. FileTypeChoices.Groups.Select(category => Choice(
                FileTypeChoices.Group(category), counted.Where(item => FileCategories.Of(item.Extension) == category).Sum(item => item.Count))),
        ];
        int room = FileTypeChoices.ExtensionRoom(_app.Screen.Height - anchor.Bottom);
        PaletteCommand[] extensions =
        [
            .. FileTypeChoices.ExtensionRows(counted, FileTypeChoices.ExtensionsOf(current), room)
                .Select(row => Choice(FileTypeChoices.Of(row), row.Sum(extension => ofExtension.GetValueOrDefault(extension)))),
        ];
        ShowMenu(anchor, [groups, extensions, [FileListMenus.Choice("Other…", string.Empty, false, () => AskExtensions(pane))]]);
    }

    // Other… of the file types: the extensions are typed, starting from those of the current filter. A blank text changes nothing.
    private void AskExtensions(BrowserPane pane)
    {
        string initial = FileTypeChoices.ExtensionsOf(pane.FileType).Count > 0 ? pane.FileType!.Name : string.Empty;
        AskName("Extensions", initial, text =>
        {
            if (text is null) return;
            if (FileTypeChoices.Parse(text) is not { } extensions) _host.ShowError(this, $"Not a list of extensions: {text.Trim()}");
            else if (extensions.Count > 0) pane.SetFileType(FileTypeChoices.Of(extensions));
        });
    }

    // The palette's entries of the format menus: Size and Date, and Mode where the Mode column is shown. They open the menu of the column.
    private IReadOnlyList<PaletteCommand> FormatCommands(string suffix = " format…")
    {
        var commands = new List<PaletteCommand>
        {
            new($"Size{suffix}", () => ChooseColumnMenu(FileListColumnMenu.Size)),
            new($"Date{suffix}", () => ChooseColumnMenu(FileListColumnMenu.Modified)),
        };
        if (_columns.Any(column => column.Menu == FileListColumnMenu.Mode))
        {
            commands.Add(new PaletteCommand($"Mode{suffix}", () => ChooseColumnMenu(FileListColumnMenu.Mode)));
        }

        return commands;
    }

    // Column formats… of the folder menu: a small menu of the columns that have a format, under the status.
    private void ChooseFormats() => ShowMenu(_active.StatusLabel.FrameToScreen(), [FormatCommands("…")]);

    // A column's menu from a menu, the palette or the key: under the column's header when it is shown, else under the status, as the file types are. The sort
    // menu is under the Name header.
    private void ChooseColumnMenu(FileListColumnMenu menu) =>
        ShowColumnMenu(menu, _active.List.HeaderBounds(menu) ?? _active.StatusLabel.FrameToScreen());

    // The menu of a column, beside the anchor (the column's header, when it is right-clicked).
    private void ShowColumnMenu(FileListColumnMenu menu, System.Drawing.Rectangle anchor)
    {
        IReadOnlyList<PaletteCommand> items = menu switch
        {
            FileListColumnMenu.Sort => SortItems(),
            FileListColumnMenu.Size => SizeItems(),
            FileListColumnMenu.Modified => DateItems(),
            FileListColumnMenu.Mode => ModeItems(),
            _ => throw new ArgumentOutOfRangeException(nameof(menu)),
        };
        ShowMenu(anchor, [items]);
    }

    private IReadOnlyList<PaletteCommand> SortItems() => FileListMenus.Sort(_active.List);

    private static readonly (SizeFormat Format, string Name)[] SizeChoices =
    [
        (SizeFormat.Automatic, "Automatic"),
        (SizeFormat.Bytes, "B"),
        (SizeFormat.Kilobytes, "KB"),
        (SizeFormat.Megabytes, "MB"),
        (SizeFormat.Gigabytes, "GB"),
    ];

    /// <summary>The size formats, with a dot at the current one. Shared with the archive tab, which applies them through <paramref name="apply"/>.</summary>
    internal static IReadOnlyList<PaletteCommand> SizeMenu(FileListFormats formats, Action<FileListFormats> apply)
    {
        SizeFormat current = formats.Size;
        return SizeChoices
            .Select(choice => FileListMenus.Choice(choice.Name, string.Empty, choice.Format == current, () => apply(formats with { Size = choice.Format })))
            .ToArray();
    }

    private IReadOnlyList<PaletteCommand> SizeItems() => SizeMenu(_host.Formats, ApplyFormats);

    // The two modes. Each shows its key text as an example of the column's text.
    internal static IReadOnlyList<PaletteCommand> ModeMenu(FileListFormats formats, Action<FileListFormats> apply)
    {
        ModeFormat current = formats.Mode;
        return
        [
            FileListMenus.Choice("Text", "- rw- r-- r--", current == ModeFormat.Text, () => apply(formats with { Mode = ModeFormat.Text })),
            FileListMenus.Choice("Numeric", "644", current == ModeFormat.Numeric, () => apply(formats with { Mode = ModeFormat.Numeric })),
        ];
    }

    private IReadOnlyList<PaletteCommand> ModeItems() => ModeMenu(_host.Formats, ApplyFormats);

    // The date formats. Each is named by its format and shows, as its key text, how 31 December of this year is written in it. Automatic comes first,
    // then the presets, then the current format when it is a custom one, then Custom… , which runs <paramref name="custom"/>.
    internal static IReadOnlyList<PaletteCommand> DateMenu(FileListFormats formats, Action<FileListFormats> apply, Action custom)
    {
        string? current = formats.Modified;
        CultureInfo culture = CultureInfo.CurrentCulture;
        int year = DateTime.Now.Year;
        string Sample(string? format) => ModifiedText.Sample(format, year, culture);
        void Apply(string? format) => apply(formats with { Modified = format });
        var items = new List<PaletteCommand>
        {
            FileListMenus.Choice($"Automatic ({ModifiedText.Pattern(null, culture)})", Sample(null), current is null, () => Apply(null)),
        };
        // The formats are compared as patterns, so that a preset saved before the hours were doubled is still the one marked.
        bool Current(string preset) => current is not null && ModifiedText.SamePattern(preset, current, culture);
        items.AddRange(ModifiedText.Presets.Select(preset => FileListMenus.Choice(preset, Sample(preset), Current(preset), () => Apply(preset))));
        if (current is not null && !ModifiedText.Presets.Any(Current))
        {
            items.Add(FileListMenus.Choice(current, Sample(current), current: true, () => Apply(current)));
        }

        items.Add(new PaletteCommand(FileListMenus.Marked("Custom…", false), custom));
        return items;
    }

    private IReadOnlyList<PaletteCommand> DateItems() => DateMenu(_host.Formats, ApplyFormats, AskDate);

    // Custom…: asks for a date format, from the one in use, until one is usable. The text is trimmed, and a refused one is shown with the reason.
    // Esc keeps the format in use.
    private void AskDate()
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        AskUntilDone("Date format", ModifiedText.Pattern(_host.Formats.Modified, culture), typed =>
        {
            string format = typed.Trim();
            string? problem = ModifiedText.Problem(format, culture);
            if (problem is not null) return problem;
            ApplyDate(format);
            return null;
        });
    }

    private void ApplyDate(string? format) => ApplyFormats(_host.Formats with { Modified = format });

    // A choice of the formats: the host keeps it, and every pane shows its columns in it. A pane opened later gets the same columns.
    private void ApplyFormats(FileListFormats formats)
    {
        _host.SetFormats(formats);
        ShowFormats();
    }

    /// <summary>Shows the columns of the formats the host keeps, in every pane. The workspace calls it for each browser when the formats change.</summary>
    internal void ShowFormats()
    {
        _columns = FileListColumns.ForThisSystem(formats: _host.Formats);
        foreach (BrowserPane pane in _panes) pane.List.SetColumns(_columns);
    }

    // Repeat a refused name after the error has been dismissed.
    private void AskUntilDone(string title, string initial, Func<string, string?> attempt, Action? done = null)
    {
        AskName(title, initial, text =>
        {
            if (text is null) return;
            string? refusal = attempt(text);
            if (refusal is null) done?.Invoke();
            else _host.ShowError(this, refusal, () => AskUntilDone(title, text, attempt, done));
        });
    }

    private void AskPathUntil(string title, string folder, string[] buttons, BrowserPathDialog.Answer initial,
        Func<BrowserPathDialog.Answer, string?> attempt) =>
        DestinationPrompt.AskUntil(PathQuestionOf(), ErrorOf(), title, folder, buttons, initial, attempt);

    // The buttons of the New prompt: File is the first, Folder the second. The prompt reports the index of the button pressed.
    private static readonly string[] NewItemButtons = ["_File", "F_older"];
    private const int FileButton = 0;
    private const int FolderButton = 1;

    // The name of a new scratchpad, checked as a new file's is; one without an extension gets .adoc. The scratchpad editor creates it.
    private void NewScratchpad()
    {
        string parent = _active.List.Folder;
        AskUntilDone("New scratchpad", string.Empty, name =>
        {
            string? problem = FileOperations.CheckName(name);
            if (problem is not null) return problem;
            if (!Path.HasExtension(name)) name += ".adoc";
            string path = Path.Join(parent, name);
            if (File.Exists(path) || Directory.Exists(path)) return $"'{name}' already exists in '{parent}'.";
            _host.OpenNewScratchpad(path);
            return null;
        });
    }

    // Create the item on disk, then reveal it in the pane where the command began.
    private void NewItem(int defaultButton)
    {
        BrowserPane pane = _active;
        string folder = pane.List.Folder;
        string title = IsTemporary ? "New file" : "New file or folder";
        string[] buttons = IsTemporary ? ["_File"] : NewItemButtons;
        AskPathUntil(title, folder, buttons, new BrowserPathDialog.Answer(string.Empty, IsTemporary ? FileButton : defaultButton), given =>
        {
            bool isFolder = !IsTemporary && given.Button == FolderButton;
            string typed = given.Text;
            if (string.IsNullOrWhiteSpace(typed)) return "The name is empty.";
            if (!isFolder && TypedPath.IsSeparator(typed[^1])) return "A file name cannot end with a folder separator.";
            string trimmed = isFolder ? typed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : typed;
            string? problem = FileOperations.CheckName(Path.GetFileName(trimmed));
            if (problem is not null) return problem;
            string? path = TypedPath.Resolve(typed, folder, trimText: false);
            if (path is null) return "The path is not valid.";
            string created;
            try { created = FileOperations.CreateItem(path, isFolder, given.CreateParents); }
            catch (FileOperationException ex) { return ex.Message; }
            LeaveFind(pane);
            pane.List.Reveal(created);
            RefreshOther();
            return null;
        });
    }

    private BrowserPane? _renameJobPane;

    internal void FinishRenameJob(FileJobResult result)
    {
        BrowserPane? pane = _renameJobPane;
        _renameJobPane = null;
        if (pane is null || !_panes.Contains(pane) || result.Created.FirstOrDefault() is not { } path) return;
        if (pane.List.IsSearching) pane.List.Refresh();
        else pane.List.Reveal(path);
        RefreshOther();
    }

    private void Rename()
    {
        BrowserPane pane = _active;
        if (pane.List.Selected is not { Count: 1 } targets || !AllExist(targets)) return;
        FolderEntry entry = targets[0];
        string? refusal = _host.GuardFileOperation("rename", entry.FullPath);
        if (refusal is not null)
        {
            _host.ShowError(this, refusal);
            return;
        }

        string? renamed = null;
        string? collisionName = null;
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
                if (ex.IsRenameCollision) { collisionName = name; return null; }
                return ex.Message;
            }
        }, () =>
        {
            if (collisionName is not null)
            {
                _renameJobPane = pane;
                if (!_host.StartFileJob(this, new FileJobRequest(FileJobKind.Move, [entry.FullPath], Path.GetDirectoryName(entry.FullPath)) { RenameTo = collisionName })) _renameJobPane = null;
                return;
            }
            if (renamed is null) return;
            if (renamed != entry.FullPath) _host.Renamed(entry.FullPath, renamed);
            if (pane.List.IsSearching) pane.List.Refresh();
            else pane.List.Reveal(renamed);
            RefreshOther();
        });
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

    /// <summary>
    /// The warning about the entries that cannot go to the Trash, as the question's last paragraph. <paramref name="unavailable"/> are the entries
    /// that cannot, with the reason of each, out of <paramref name="total"/> entries. Pure.
    /// </summary>
    internal static string TrashWarning(IReadOnlyList<(FolderEntry Entry, string Reason)> unavailable, int total, string trashName)
    {
        if (total == 1) return $"It cannot go to the {trashName}: {unavailable[0].Reason}.";
        if (unavailable.Count == 1) return $"{unavailable[0].Entry.Name} cannot go to the {trashName}: {unavailable[0].Reason}.";

        bool sameReason = unavailable.All(item => item.Reason == unavailable[0].Reason);
        if (unavailable.Count == total)
        {
            if (!sameReason) return $"None of them can go to the {trashName}.";
            return $"None of them can go to the {trashName}: {unavailable[0].Reason}.";
        }

        string names = string.Join(", ", unavailable.Take(3).Select(item => item.Entry.Name));
        string more = unavailable.Count > 3 ? $" and {unavailable.Count - 3} more" : string.Empty;
        string lead = $"{unavailable.Count} of them cannot go to the {trashName}: {names}{more}.";
        return sameReason ? $"{lead} {Capital(unavailable[0].Reason)}." : lead;
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    // The entries that cannot go to the Trash, with the reason of each. An entry whose check throws is left out: the job reports its problem.
    private List<(FolderEntry Entry, string Reason)> CannotGoToTrash(IReadOnlyList<FolderEntry> targets)
    {
        var unavailable = new List<(FolderEntry Entry, string Reason)>();
        foreach (FolderEntry entry in targets)
        {
            try
            {
                if (TrashUnavailable(entry.FullPath) is { } reason) unavailable.Add((entry, reason));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // No warning for this entry.
            }
        }

        return unavailable;
    }

    // Every entry is guarded first: one refusal refuses all. Del offers the Trash first and Shift+Del the permanent delete, each as the default, since the
    // user started it with that key. Del offers the Trash even when no entry can go to it: the warning says which cannot. Shift+Del gives no such
    // warning, since the user did not ask for the Trash, and leaves the Trash out when no entry can go to it. The job runs as the choice says, and the
    // panes are read again when it ends.
    private void Delete(bool permanent)
    {
        IReadOnlyList<FolderEntry> targets = Outermost(_active.List.Selected);
        if (targets.Count == 0 || !AllExist(targets)) return;
        if (!Guarded("delete", targets)) return;

        string trash = $"Move to _{TrashBin.Name}";
        const string deleteForever = "Delete _permanently";
        var message = DeleteQuestion(targets, permanent);
        List<(FolderEntry Entry, string Reason)> unavailable = CannotGoToTrash(targets);
        string[] choices = !permanent ? [trash, deleteForever, "_Cancel"]
            : unavailable.Count == targets.Count ? [deleteForever, "_Cancel"]
            : [deleteForever, trash, "_Cancel"];
        if (unavailable.Count > 0 && !permanent) message.Add(new("", TrashWarning(unavailable, targets.Count, TrashBin.Name), FieldKind.Warning));

        Choose(permanent ? "Delete permanently" : "Delete", message, choices, choice =>
        {
            string pressed = choice is { } index ? choices[index] : "_Cancel";
            if (pressed == trash) StartJob(FileJobKind.Trash, targets, null);
            else if (pressed == deleteForever) StartJob(FileJobKind.Delete, targets, null);
        });
    }

    // Alt+C of a temporary browser above something that takes files: the marked entries, or the cursor's, go to it without a question. The marks are
    // cleared when it takes them.
    private void CopyToTarget()
    {
        if (CopyTarget is not { } target) return;
        IReadOnlyList<FolderEntry> targets = Outermost(_active.List.Selected);
        if (targets.Count == 0 || !AllExist(targets)) return;
        if (target.Copy(targets.Select(entry => entry.FullPath).ToArray())) _active.List.ClearMarks();
    }

    // Copies or moves the marked entries, or the cursor's, to the other pane's folder when split, else to a folder the user types. A move guards the
    // entries first, as a delete does. The job starts only once the destination is settled.
    private void CopyOrMove(FileJobKind kind)
    {
        IReadOnlyList<FolderEntry> targets = Outermost(_active.List.Selected);
        if (targets.Count == 0 || !AllExist(targets)) return;
        if (kind == FileJobKind.Move && !Guarded("move", targets)) return;
        string verb = FileJobRunner.Verb(kind);
        if (Other is { } other)
        {
            string destination = other.Folder;
            string subject = targets.Count == 1 ? targets[0].Name : $"{targets.Count} items";

            // The button has no hot key: it would be Alt+C or Alt+M, so holding the key that asks the question would also answer it.
            Choose(verb, [new("", $"{verb} {subject} to {destination}?")], [verb, "_Cancel"], choice =>
            {
                if (choice == 0) StartJob(kind, targets, destination);
            });
        }
        else
        {
            AskDestination($"{verb} to", _active.List.Folder, (destination, create) => StartJob(kind, targets, destination, create));
        }
    }

    // Resolve the destination before starting the job; preserve every option on retry. The question is the one the archive tab asks too.
    private void AskDestination(string title, string folder, Action<string, bool> chosen) =>
        DestinationPrompt.Ask(PathQuestionOf(), ErrorOf(), title, folder, chosen);

    // The path question and the error of this browser, as the destination prompt takes them.
    private PathQuestion PathQuestionOf() => (title, folder, buttons, initial, done) => AskPath(title, folder, buttons, initial, done);

    private Action<string, Action> ErrorOf() => (message, closed) => _host.ShowError(this, message, closed);

    // Whether an entry is a file that the menus offer Extract for: one whose name has an archive's extension.
    private static bool IsArchive(FolderEntry? entry) =>
        entry is { IsFolder: false } && FileCategories.Of(FileCategories.ExtensionOf(entry.Name)) == FileCategory.Archive;

    // Extract…: the archive under the cursor, and never the marks, is unpacked into a folder that the dialog asks for. The target starts in the other
    // side's folder when split, else in the browser's folder. Alt+X offers it for any file, since the content decides, so a folder is refused here.
    private void Extract()
    {
        FileListView list = _active.List;
        if (list.CurrentIsHeader || list.Current is not { } entry) { _host.ShowInfo("Extract needs an archive file."); return; }
        if (entry.IsFolder || Directory.Exists(entry.FullPath)) { _host.ShowInfo("Extract needs an archive file."); return; }

        string folder = Other?.Folder ?? list.Folder;
        string path = entry.FullPath;
        ExtractDialog.Ask(_app, this, path, folder, dialog => FinishExtract(path, dialog), ReadArchive);
    }

    // The dialog closed: a read that failed is shown, and an answer starts the job. The marks are not cleared, since the job takes only the archive.
    private void FinishExtract(string path, ExtractDialog dialog)
    {
        if (dialog.ReadError is { } error)
        {
            _host.ShowError(this, error);
            return;
        }

        if (dialog.Result is not { } answer) { return; }

        _host.StartFileJob(this, new FileJobRequest(FileJobKind.Extract, [path], answer.Target) { CreateDestination = answer.CreateParents, Extract = answer.Options });
    }

    private static bool IsBlocked(FolderEntry entry) => entry.Details?.IsBlocked == true;

    // Unblock: the blocked files of the marked entries, or the cursor's, and the files whose details are not read yet, which may be blocked. It runs
    // off the UI thread, since a network drive can be slow. It changes no content, so it asks nothing and open files are not guarded.
    private void UnblockSelected()
    {
        FolderEntry[] targets = [.. _active.List.Selected.Where(entry => !entry.IsFolder && (entry.Details is null || IsBlocked(entry)))];
        if (targets.Length == 0) return;
        Func<string, string?> unblock = UnblockFile;
        _ = Task.Run(() =>
        {
            (string Name, string? Problem)[] results = [.. targets.Select(entry => (entry.Name, unblock(entry.FullPath)))];
            if (!_disposed) _app.Invoke(() => FinishUnblock(results));
        });
    }

    // The panes are read again, which reads the details again, so that the column follows. The marks stay.
    private void FinishUnblock((string Name, string? Problem)[] results)
    {
        if (_disposed) return;
        Refresh();
        string[] failed = [.. results.Where(result => result.Problem is not null).Select(result => $"{TextWidth.Clean(result.Name)}: {result.Problem}")];
        int done = results.Length - failed.Length;
        string count = done == 1 ? "1 file" : $"{done:N0} files";
        if (failed.Length == 0)
        {
            _host.ShowInfo(results.Length == 1 ? $"Unblocked {TextWidth.Clean(results[0].Name)}." : $"Unblocked {count}.");
            return;
        }

        const int listed = 5;
        IEnumerable<string> lines = [$"Unblocked {count}. Could not unblock:", .. failed.Take(listed)];
        if (failed.Length > listed) lines = lines.Append($"and {failed.Length - listed:N0} more");
        _host.ShowError(this, string.Join('\n', lines));
    }

    // The first refusal is shown, and no entry is changed. True when every entry may go ahead.
    private bool Guarded(string operation, IReadOnlyList<FolderEntry> targets)
    {
        foreach (FolderEntry entry in targets)
        {
            string? refusal = _host.GuardFileOperation(operation, entry.FullPath);
            if (refusal is not null)
            {
                _host.ShowError(this, refusal);
                return false;
            }
        }

        return true;
    }

    // The job takes the entries; the marks of the list are cleared when it starts, since the job now works on them.
    private void StartJob(FileJobKind kind, IReadOnlyList<FolderEntry> targets, string? destination, bool createDestination = false)
    {
        var paths = targets.Select(entry => entry.FullPath).ToArray();
        if (_host.StartFileJob(this, new FileJobRequest(kind, paths, destination) { CreateDestination = createDestination })) _active.List.ClearMarks();
    }
}
