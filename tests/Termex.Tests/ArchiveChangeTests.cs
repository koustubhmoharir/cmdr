using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using SharpCompress.Compressors.BZip2;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Termex;
using static Termex.Tests.ArchiveTabTests;
using CompressionMode = SharpCompress.Compressors.CompressionMode;

namespace Termex.Tests;

/// <summary>
/// Changing an archive in its tab, driven through the workspace and its keys: the State column, delete, undo and redo, adding from the split browser,
/// the save and its failures, a file that changed on disk, and closing and quitting. The workspace and the archive are those of
/// <see cref="ArchiveTabTests"/>.
/// </summary>
public sealed class ArchiveChangeTests
{
    private static string Src(Context c, string name) => Path.Combine(c.Destination, name);

    private static void Put(Context c, string name, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Src(c, name))!);
        File.WriteAllText(Src(c, name), text);
    }

    private static void Rewrite(Context c, params string[] entries)
    {
        File.Delete(c.Archive);
        using var zip = ZipFile.Open(c.Archive, ZipArchiveMode.Create);
        foreach (string entry in entries) Write(zip, entry, "rewritten " + entry);
    }

    // The files of a zip or a tar.gz, by the names the archive has.
    private static string[] FilesOf(string path)
    {
        if (path.EndsWith(".zip", StringComparison.Ordinal))
        {
            using ZipArchive zip = ZipFile.OpenRead(path);
            return zip.Entries.Select(entry => entry.FullName).Where(name => !name.EndsWith('/')).Order(StringComparer.Ordinal).ToArray();
        }

        using var gzip = new GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
        using var tar = new TarReader(gzip);
        var names = new List<string>();
        while (tar.GetNextEntry() is { } entry)
        {
            if (entry.EntryType != TarEntryType.Directory) names.Add(entry.Name);
        }

        return names.Order(StringComparer.Ordinal).ToArray();
    }

    private static string Listed(Context c, string path) => c.View.Document!.Listing.Find(path) is { } node ? node.Change.ToString() : "gone";

    private static IEnumerable<bool> Wait(Func<bool> condition, string what) => UiScenario.Until(condition, what);

    // Opens the split browser above the archive on the destination folder, which has the files to add, and focuses its list.
    private static IEnumerable<bool> OpenSplit(Context c)
    {
        Press(c, Key.O.WithCtrl);
        foreach (bool tick in Wait(() => c.Workspace.TemporaryBrowser is not null, "The split")) yield return tick;
        BrowserView browser = c.Workspace.TemporaryBrowser!;
        browser.List.Open(c.Destination);
        foreach (bool tick in Wait(() => browser.Folder == c.Destination && !browser.List.IsLoading, "The split folder")) yield return tick;
        browser.FocusList();
    }

    // Marks the entries of the split browser's list by name, as Space does.
    private static IEnumerable<bool> Mark(Context c, params string[] names)
    {
        FileListView list = c.Workspace.TemporaryBrowser!.List;
        foreach (string name in names)
        {
            Press(c, Key.Home);
            foreach (bool tick in MoveTo(list, name)) yield return tick;
            Press(c, Key.Space);
        }
    }

    // Adds the files of the destination folder with Alt+C in the split browser, and waits until they are in the archive.
    private static IEnumerable<bool> AddFromSplit(Context c, params string[] names)
    {
        foreach (bool tick in OpenSplit(c)) yield return tick;
        foreach (bool tick in Mark(c, names)) yield return tick;
        long revision = c.Session!.Revision;
        Press(c, Key.C.WithAlt);
        foreach (bool tick in Wait(() => c.Session!.Revision > revision, "The add")) yield return tick;
    }

    // Moves the cursor of the archive's list to the name, from wherever it is.
    private static IEnumerable<bool> Select(Context c, string name)
    {
        c.View.List!.NewKeyDownEvent(Key.Home);
        return MoveTo(c.View.List, name);
    }

    // Enters a folder of the folder shown, from wherever the cursor is.
    private static IEnumerable<bool> Enter(Context c, string name)
    {
        FocusArchive(c);
        Press(c, Key.Home);
        return EnterFolder(c, name);
    }

    private static void FocusArchive(Context c) => c.View.List!.SetFocus();

    private static IEnumerable<bool> Delete(Context c, string name)
    {
        FocusArchive(c);
        Press(c, Key.Home);
        foreach (bool tick in Select(c, name)) yield return tick;
        Press(c, Key.Delete);
    }

    private static IEnumerable<bool> UntilSaved(Context c)
    {
        foreach (bool tick in Wait(() => !c.Session!.IsBusy && !c.Session.IsDirty, "The save")) yield return tick;
    }

    // The foreground of the first cell of a word in the row that has the name.
    private static Color ColorOf(Context c, string name, string word)
    {
        for (int row = 0; row < c.App.Screen.Height; row++)
        {
            string line = UiScenario.Row(c.App, row);
            int at = line.IndexOf(word, StringComparison.Ordinal);
            if (at >= 0 && line.Contains(name, StringComparison.Ordinal)) return c.App.Driver!.Contents![row, at].Attribute!.Value.Foreground;
        }

        throw new InvalidOperationException($"{name} with {word} is not shown:\n" + string.Join("\n", Lines(c)));
    }

    private static Color[] Either(Func<Color, Color> pick) => [pick(new Color(0, 0, 0)), pick(new Color(255, 255, 255))];

    private static bool Row(Context c, string name, string state) => Lines(c).Any(line => line.Contains(name) && line.Contains(state));

    private static string HintsOf(Context c, View hints)
    {
        c.App.LayoutAndDraw();
        return UiScenario.Row(c.App, hints.FrameToScreen().Y);
    }

    private static bool Info(Context c, string text) => LastRow(c).Contains(text, StringComparison.Ordinal);

    // The palette is open while the steps wait, so a timer reads it and closes it, as the sort menu's test does.
    private static IEnumerable<bool> Palette(Context c, List<string> rows)
    {
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            rows.AddRange(Lines(c));
            c.App.Keyboard.RaiseKeyDownEvent(Key.Esc);
            return false;
        });
        Press(c, CommandPalette.OpenKey);
        for (int i = 0; i < 100 && rows.Count == 0; i++) yield return true;
        foreach (bool tick in Wait(() => c.App.TopRunnableView is not CommandPaletteDialog, "The palette closed")) yield return tick;
    }

    [Fact]
    public void The_State_column_shows_only_with_changes_and_colours_each_state_and_a_changed_folder()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Assert.DoesNotContain(Lines(c), line => line.Contains("State"));
            Put(c, "new.txt", "n");
            Put(c, "top.txt", "replaced");
            foreach (bool tick in AddFromSplit(c, "new.txt", "top.txt")) yield return tick;
            foreach (bool tick in Enter(c, "docs")) yield return tick;
            foreach (bool tick in Delete(c, "a.txt")) yield return tick;

            Assert.True(Row(c, "a.txt", "deleted"), string.Join("\n", Lines(c)));
            Assert.Equal(PickerColors.Missing, ColorOf(c, "a.txt", "deleted"));

            Press(c, Key.CursorLeft.WithAlt);
            foreach (bool tick in UntilShown(c, "changed")) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("Name") && line.IndexOf("State", StringComparison.Ordinal) < line.IndexOf("Size", StringComparison.Ordinal));
            Assert.Equal(PickerColors.Directory, ColorOf(c, "docs", "changed"));
            Assert.Contains(ColorOf(c, "new.txt", "added"), Either(back => PickerColors.FolderName(back)));
            Assert.Contains(ColorOf(c, "top.txt", "replaced"), Either(back => PickerColors.Name(back)));
        }
    }

    [Fact]
    public void Delete_undo_and_redo_keep_the_list_and_show_the_tab_star()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            FileListView list = c.View.List!;
            Press(c, Key.Z.WithCtrl);
            Assert.True(Info(c, "Nothing to undo."), LastRow(c));
            Press(c, Key.Y.WithCtrl);
            Assert.True(Info(c, "Nothing to redo."), LastRow(c));
            list.Sort(FolderSortColumn.Size, false);

            Press(c, Key.Home);
            Press(c, Key.Space);
            Press(c, Key.CursorDown);
            Press(c, Key.Space);
            Assert.Equal(2, list.MarkedCount);
            string? cursor = list.Current?.Name;
            Press(c, Key.Delete);
            Assert.True(Info(c, "2 items will be deleted when the archive is saved. ^Z undoes it."), LastRow(c));
            Assert.Same(list, c.View.List);
            Assert.Equal(0, list.MarkedCount);
            Assert.Equal(cursor, list.Current?.Name);
            Assert.Equal(FolderSortColumn.Size, list.SortColumn);
            Assert.False(list.SortAscending);
            Assert.True(list.HasFocus);
            Assert.True(c.Session!.IsDirty);
            Assert.Contains("src.zip*", Lines(c)[0]);
            // The next key takes the message away from the hints. On a deleted entry Del has nothing to do.
            Press(c, Key.CursorDown);
            foreach (string hint in new[] { "^Z Undo", "^S Save" }) Assert.Contains(hint, HintsOf(c, c.View.Hints));
            Assert.DoesNotContain(c.View.PaletteCommands(), command => command.Name == "Delete");
            Press(c, Key.CursorUp);

            Press(c, Key.Delete);
            Assert.True(Info(c, "is already deleted."), LastRow(c));

            long revision = c.Session.Revision;
            Press(c, Key.Z.WithCtrl);
            Assert.False(c.Session.IsDirty);
            Assert.True(c.Session.Revision > revision);
            Assert.DoesNotContain("*", Lines(c)[0]);
            Assert.Contains(c.View.PaletteCommands(), command => command.Name == "Delete");
            Assert.DoesNotContain("^S Save", HintsOf(c, c.View.Hints));
            Press(c, Key.Y.WithCtrl);
            Assert.True(c.Session.IsDirty);
            Assert.Equal("Deleted", Listed(c, "docs"));
        }
    }

    [Fact]
    public void Delete_in_a_find_leaves_the_find_open_and_Del_in_the_find_field_edits_the_text()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Press(c, Key.F.WithCtrl);
            foreach (char ch in "b.py") c.App.Keyboard.RaiseKeyDownEvent((Key)ch);
            foreach (bool tick in Wait(() => c.View.List!.MatchCount == 1, "The find")) yield return tick;
            Press(c, Key.Delete);
            Assert.False(c.Session!.IsDirty);

            c.View.List!.SetFocus();
            foreach (bool tick in Select(c, "b.py")) yield return tick;
            Press(c, Key.Delete);
            Assert.True(c.Session.IsDirty);
            foreach (bool tick in Wait(() => Row(c, "b.py", "deleted"), "The state in the find")) yield return tick;
            Assert.True(c.View.FindOpen);
            Assert.True(c.View.List.HasFocus);
        }
    }

    [Fact]
    public void Undo_shows_the_nearest_folder_above_one_that_is_gone()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "extra/x.txt", "x");
            foreach (bool tick in AddFromSplit(c, "extra")) yield return tick;
            FocusArchive(c);
            foreach (bool tick in Enter(c, "extra")) yield return tick;

            Press(c, Key.Z.WithCtrl);
            foreach (bool tick in Wait(() => c.View.List!.Folder == c.Archive, "The root")) yield return tick;
            Assert.Equal(["docs", "top.txt"], c.View.List!.Entries.Select(e => e?.Name));
        }
    }

    [Fact]
    public void A_read_only_archive_says_why_for_delete_and_add_and_shows_read_only()
    {
        Run(
            root =>
            {
                MakeSource(root);
                var tar = new MemoryStream();
                using (var writer = new TarWriter(tar, leaveOpen: true))
                {
                    writer.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "a.txt") { DataStream = new MemoryStream(Encoding.UTF8.GetBytes("a")) });
                }

                using var file = File.Create(Path.Combine(root, "old.tar.bz2"));
                using var bzip2 = BZip2Stream.Create(file, CompressionMode.Compress, decompressConcatenated: false, leaveOpen: true);
                bzip2.Write(tar.ToArray());
            },
            Steps);

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(Path.Combine(c.Root, "old.tar.bz2")));
            foreach (bool tick in Wait(() => c.Session?.ArchiveView.List is not null, "The archive")) yield return tick;
            FocusArchive(c);
            Assert.Contains("read-only", c.View.StatusText);
            Assert.DoesNotContain(c.View.PaletteCommands(), command => command.Name == "Delete");
            string reason = c.View.Document!.ReadOnlyReason!;
            string start = reason[..40];

            Press(c, Key.Delete);
            Assert.True(Info(c, start), LastRow(c));

            Put(c, "new.txt", "n");
            foreach (bool tick in OpenSplit(c)) yield return tick;
            foreach (bool tick in Mark(c, "new.txt")) yield return tick;
            Press(c, Key.C.WithAlt);
            Assert.True(Info(c, start), LastRow(c));
            Assert.Equal(1, c.Workspace.TemporaryBrowser!.List.MarkedCount);
            Assert.False(c.Session!.IsDirty);
        }
    }

    [Fact]
    public void Alt_C_in_the_split_adds_and_replaces_keeps_the_browser_and_lists_the_refused_items()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "n");
            Put(c, "top.txt", "replaced");
            Put(c, "docs", "a file over a folder");
            foreach (bool tick in OpenSplit(c)) yield return tick;
            foreach (bool tick in Mark(c, "docs", "new.txt", "top.txt")) yield return tick;
            BrowserView browser = c.Workspace.TemporaryBrowser!;
            Press(c, Key.C.WithAlt);

            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The problems")) yield return tick;
            Assert.Equal(0, browser.List.MarkedCount);
            Assert.True(Info(c, "Added 1 and replaced 1 items. Save with ^S."), LastRow(c));
            Assert.Contains(Lines(c), line => line.Contains("would replace the folder"));
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog != true && browser.HasFocus, "The browser again")) yield return tick;

            Assert.Same(browser, c.Workspace.TemporaryBrowser);
            Assert.Equal("new.txt", c.View.List!.Current?.Name);
            Assert.Equal(0, c.View.List.MarkedCount);
            Assert.Equal("Added", Listed(c, "new.txt"));
            Assert.Equal("Replaced", Listed(c, "top.txt"));
            Assert.Equal("None", Listed(c, "docs"));
        }
    }

    [Fact]
    public void A_folder_is_added_below_the_folder_shown_at_the_key_press()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "pack/inner/x.txt", "x");
            foreach (bool tick in Enter(c, "docs")) yield return tick;
            foreach (bool tick in AddFromSplit(c, "pack")) yield return tick;

            Assert.Equal("Added", Listed(c, "docs/pack/inner/x.txt"));
            Assert.Equal("pack", c.View.List!.Current?.Name);
            Assert.True(Info(c, "Added 3 items. Save with ^S."), LastRow(c));
        }
    }

    [Fact]
    public void Files_dropped_into_a_deleted_folder_make_it_a_folder_again()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "n");
            foreach (bool tick in Delete(c, "docs")) yield return tick;
            foreach (bool tick in Enter(c, "docs")) yield return tick;
            foreach (bool tick in AddFromSplit(c, "new.txt")) yield return tick;

            Assert.Equal("None", Listed(c, "docs"));
            Assert.Equal("Deleted", Listed(c, "docs/a.txt"));
            FocusArchive(c);
            Press(c, Key.CursorLeft.WithAlt);
            foreach (bool tick in Wait(() => Row(c, "docs", "changed"), "The changed folder")) yield return tick;
        }
    }

    [Fact]
    public void The_hint_and_menu_to_copy_into_the_archive_are_only_above_an_archive()
    {
        Run(
            root =>
            {
                MakeSource(root);
                File.WriteAllText(Path.Combine(root, "note.txt"), "note");
            },
            Steps,
            width: 80);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in OpenSplit(c)) yield return tick;
            BrowserView browser = c.Workspace.TemporaryBrowser!;
            Put(c, "new.txt", "n");
            browser.Refresh();
            foreach (bool tick in Wait(() => browser.List.Current is not null, "The entry")) yield return tick;
            IReadOnlyList<PaletteCommand> commands = [];
            browser.ShowPalette = list => commands = list;

            Assert.Contains("Alt+C Copy into archive", HintsOf(c, browser.Hints));
            Press(c, CommandPalette.OpenKey);
            Assert.Contains(commands, command => command.Name == "Copy into archive" && command.KeyText == "Alt+C");

            Press(c, Key.T.WithCtrl);
            foreach (bool tick in Wait(() => !browser.IsTemporary, "The browser tab")) yield return tick;
            Assert.DoesNotContain("Copy into", HintsOf(c, browser.Hints));
            Press(c, CommandPalette.OpenKey);
            Assert.DoesNotContain(commands, command => command.Name == "Copy into archive");

            Assert.True(c.Workspace.Open(Path.Combine(c.Root, "note.txt")));
            Press(c, Key.O.WithCtrl);
            foreach (bool tick in Wait(() => c.Workspace.TemporaryBrowser is { List.Current: not null }, "The split")) yield return tick;
            BrowserView other = c.Workspace.TemporaryBrowser!;
            Assert.DoesNotContain("Copy into", HintsOf(c, other.Hints));
            other.ShowPalette = list => commands = list;
            Press(c, CommandPalette.OpenKey);
            Assert.DoesNotContain(commands, command => command.Name == "Copy into archive");
        }
    }

    [Fact]
    public void The_archive_palette_lists_the_changes_with_their_keys()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            foreach (bool tick in Delete(c, "docs")) yield return tick;
            Press(c, Key.Z.WithCtrl);

            var rows = new List<string>();
            foreach (bool tick in Palette(c, rows)) yield return tick;
            foreach ((string name, string key) in new[] { ("Delete", "Del"), ("Undo", "^Z"), ("Redo", "^Y"), ("Save", "^S"), ("Refresh", "F5") })
            {
                Assert.True(rows.Any(line => line.Contains(name) && line.Contains(key)), name + "\n" + string.Join("\n", rows));
            }
        }
    }

    [Theory]
    [InlineData("src.zip")]
    [InlineData("src.tar.gz")]
    public void A_save_writes_the_changes_and_keeps_the_folder_cursor_and_sort(string name)
    {
        Run(
            root =>
            {
                MakeSource(root);
                using var gzip = new GZipStream(File.Create(Path.Combine(root, "src.tar.gz")), System.IO.Compression.CompressionMode.Compress);
                using var tar = new TarWriter(gzip);
                foreach ((string entry, string text) in new[] { ("docs/a.txt", "alpha\nbeta\n"), ("top.txt", "top\n") })
                {
                    tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, entry) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
                }
            },
            Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.ArchiveName = name;
            string archive = c.Archive;
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "new text\n");
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            foreach (bool tick in Enter(c, "docs")) yield return tick;
            foreach (bool tick in AddFromSplit(c, "new.txt")) yield return tick;
            FocusArchive(c);
            c.View.List!.Sort(FolderSortColumn.Size, false);
            foreach (bool tick in Select(c, "a.txt")) yield return tick;
            long revision = c.Session!.Revision;

            Press(c, Key.S.WithCtrl);
            foreach (bool tick in UntilSaved(c)) yield return tick;

            Assert.True(Info(c, "Saved " + name), LastRow(c));
            Assert.Equal(revision, c.Session.Revision);
            Assert.EndsWith(Path.DirectorySeparatorChar + "docs", c.View.List.Folder);
            Assert.Equal("a.txt", c.View.List.Current?.Name);
            Assert.Equal(FolderSortColumn.Size, c.View.List.SortColumn);
            Assert.DoesNotContain(Lines(c), line => line.Contains("State"));
            Assert.Contains("docs/new.txt", FilesOf(archive));
            Assert.DoesNotContain("top.txt", FilesOf(archive));

            // The saved entry is read from the new archive, by the preview and the read-only tab.
            foreach (bool tick in Select(c, "new.txt")) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in Wait(() => c.View.IsPreviewing, "The preview")) yield return tick;
            foreach (bool tick in UntilShown(c, "new text")) yield return tick;
            Press(c, Key.Esc);
            foreach (bool tick in Wait(() => !c.View.IsPreviewing, "The preview closed")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
            Assert.Equal("new text\n", ((TextEditorView)c.Workspace.Active!.View).Area.Text);
        }
    }

    [Fact]
    public void Enter_on_an_entry_that_was_replaced_shows_its_new_text_in_place_of_the_old_tab()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            var archive = c.Workspace.Active!;
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The old text")) yield return tick;
            Assert.Equal("top\n", ((TextEditorView)c.Workspace.Active!.View).Area.Text);

            Assert.True(c.Workspace.Open(c.Archive));
            Assert.Same(archive, c.Workspace.Active);
            Put(c, "top.txt", "replaced text\n");
            foreach (bool tick in AddFromSplit(c, "top.txt")) yield return tick;
            Press(c, Key.O.WithCtrl);
            foreach (bool tick in Wait(() => c.Workspace.TemporaryBrowser is null, "The split closed")) yield return tick;
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The new text")) yield return tick;

            Assert.Equal("replaced text\n", ((TextEditorView)c.Workspace.Active!.View).Area.Text);
            Assert.Single(c.Workspace.Sessions.OfType<ReadOnlyTextSession>());
        }
    }

    [Fact]
    public void A_pending_addition_can_be_previewed_opened_and_copied_out_and_deleted_entries_are_left_out()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "pending text\n");
            foreach (bool tick in AddFromSplit(c, "new.txt")) yield return tick;
            Press(c, Key.O.WithCtrl);
            foreach (bool tick in Wait(() => c.Workspace.TemporaryBrowser is null, "The split closed")) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;

            foreach (bool tick in Select(c, "new.txt")) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in UntilShown(c, "pending text")) yield return tick;
            Press(c, Key.Esc);
            foreach (bool tick in Wait(() => !c.View.IsPreviewing, "The preview closed")) yield return tick;

            var asked = 0;
            string target = Path.Combine(c.Parent, "out");
            Directory.CreateDirectory(target);
            c.View.AskPath = (_, _, _, _, done) => { asked++; done(new(target, 0)); };
            Press(c, Key.Home);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.C.WithAlt);
            Assert.True(Info(c, "top.txt is deleted, so there is nothing to copy."), LastRow(c));
            Assert.Equal(0, asked);

            Press(c, Key.Space);
            Press(c, Key.Home);
            foreach (bool tick in Select(c, "new.txt")) yield return tick;
            Press(c, Key.Space);
            Press(c, Key.C.WithAlt);
            foreach (bool tick in Wait(() => File.Exists(Path.Combine(target, "new.txt")) && !c.Workspace.Jobs.IsRunning, "The copy")) yield return tick;
            Assert.Equal("pending text\n", File.ReadAllText(Path.Combine(target, "new.txt")));
            Assert.False(File.Exists(Path.Combine(target, "top.txt")));

            Press(c, Key.X.WithAlt);
            Assert.True(Info(c, "Save the archive first."), LastRow(c));
            Assert.True(DialogScope.Of(c.View)?.HasOpenDialog != true);

            foreach (bool tick in Select(c, "new.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
            Assert.Equal("pending text\n", ((TextEditorView)c.Workspace.Active!.View).Area.Text);
        }
    }

    [Fact]
    public void Keys_during_a_save_say_it_is_being_saved_and_browsing_and_preview_work()
    {
        using var gate = new ManualResetEventSlim(false);
        using var walk = new ManualResetEventSlim(true);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            c.Session!.RunSave = (save, progress, token) =>
            {
                progress(new ArchiveSaveProgress(false, 45, 100));
                gate.Wait(token);
                return save.Run(null, token);
            };
            Put(c, "new.txt", "n");
            foreach (bool tick in OpenSplit(c)) yield return tick;
            c.Session.ReadAddition = (paths, token) =>
            {
                walk.Wait(token);
                return ArchiveAddition.Read(paths, token);
            };

            // A walk that ends during the save adds nothing.
            walk.Reset();
            foreach (bool tick in Mark(c, "new.txt")) yield return tick;
            Press(c, Key.C.WithAlt);
            FocusArchive(c);
            foreach (bool tick in UntilShown(c, "Reading files…")) yield return tick;
            Press(c, Key.S.WithCtrl);
            Assert.True(c.Session.IsBusy);
            foreach (bool tick in UntilShown(c, "Saving 45%")) yield return tick;
            walk.Set();
            foreach (bool tick in Wait(() => Info(c, "The archive is being saved. Nothing was added."), "The discarded add")) yield return tick;
            Assert.Equal("gone", Listed(c, "new.txt"));

            foreach (Key key in new[] { Key.Delete, Key.Z.WithCtrl, Key.Y.WithCtrl, Key.F5, Key.S.WithCtrl })
            {
                Press(c, Key.Home);
                Press(c, key);
                Assert.True(Info(c, "The archive is being saved."), key + ": " + LastRow(c));
            }

            Press(c, Key.CursorDown);
            foreach (string hint in new[] { "^Z Undo", "^S Save" }) Assert.DoesNotContain(hint, HintsOf(c, c.View.Hints));
            Assert.DoesNotContain(c.View.PaletteCommands(), command => command.Name == "Delete");
            Assert.Equal("None", Listed(c, "docs"));
            foreach (bool tick in Enter(c, "docs")) yield return tick;
            foreach (bool tick in Select(c, "a.txt")) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in UntilShown(c, "alpha")) yield return tick;
            Press(c, Key.Esc);
            foreach (bool tick in Wait(() => !c.View.IsPreviewing, "The preview closed")) yield return tick;
            Assert.True(c.Session.IsBusy);

            gate.Set();
            foreach (bool tick in UntilSaved(c)) yield return tick;
            Assert.EndsWith("docs", c.View.List!.Folder);
            Assert.DoesNotContain("top.txt", FilesOf(c.Archive));
        }
    }

    [Fact]
    public void Escape_cancels_a_save_and_nothing_is_changed()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            byte[] before = File.ReadAllBytes(c.Archive);
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            c.Session!.RunSave = (save, progress, token) =>
            {
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                return save.Run(progress, token);
            };
            Press(c, Key.S.WithCtrl);
            Press(c, Key.Esc);
            foreach (bool tick in Wait(() => !c.Session.IsBusy, "The cancel")) yield return tick;

            Assert.True(Info(c, "Save cancelled. Nothing was changed."), LastRow(c));
            Assert.True(c.Session.IsDirty);
            Assert.Equal(before, File.ReadAllBytes(c.Archive));
        }
    }

    [Fact]
    public void Escape_cancels_the_reading_of_files_to_add()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "n");
            foreach (bool tick in OpenSplit(c)) yield return tick;
            bool cancelled = false;
            c.Session!.ReadAddition = (paths, token) =>
            {
                cancelled = token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                return ArchiveAddition.Read(paths, token);
            };
            foreach (bool tick in Mark(c, "new.txt")) yield return tick;
            Press(c, Key.C.WithAlt);
            FocusArchive(c);
            foreach (bool tick in UntilShown(c, "Reading files…")) yield return tick;
            Press(c, Key.Esc);

            foreach (bool tick in Wait(() => cancelled, "The cancel")) yield return tick;
            Assert.DoesNotContain("Reading files", c.View.StatusText);
            Assert.False(c.Session.IsDirty);
        }
    }

    [Fact]
    public void A_walk_refuses_a_second_add_and_adds_nothing_to_a_folder_that_is_gone_and_reports_its_error()
    {
        using var walk = new ManualResetEventSlim(true);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "extra/x.txt", "x");
            foreach (bool tick in AddFromSplit(c, "extra")) yield return tick;
            foreach (bool tick in Enter(c, "extra")) yield return tick;
            c.Session!.ReadAddition = (paths, token) =>
            {
                walk.Wait(token);
                return ArchiveAddition.Read(paths, token);
            };

            walk.Reset();
            BrowserView browser = c.Workspace.TemporaryBrowser!;
            browser.FocusList();
            Press(c, Key.C.WithAlt);
            Press(c, Key.C.WithAlt);
            Assert.True(Info(c, "Files are still being read."), LastRow(c));
            FocusArchive(c);
            Press(c, Key.Z.WithCtrl);
            walk.Set();
            foreach (bool tick in Wait(() => Info(c, "extra is no longer a folder of the archive. Nothing was added."), "The message")) yield return tick;
            Assert.False(c.Session.IsDirty);

            c.Session.ReadAddition = (_, _) => throw new IOException("The disk is gone.");
            browser.FocusList();
            Press(c, Key.C.WithAlt);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The error")) yield return tick;
            Assert.Contains(Lines(c), line => line.Contains("The disk is gone."));
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog != true && browser.HasFocus, "The browser again")) yield return tick;
        }
    }

    [Fact]
    public void A_save_error_is_shown_over_the_tab_and_keeps_the_changes()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "n");
            foreach (bool tick in AddFromSplit(c, "new.txt")) yield return tick;
            File.Delete(Src(c, "new.txt"));
            FocusArchive(c);
            Press(c, Key.S.WithCtrl);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The error")) yield return tick;

            Assert.Contains(Lines(c), line => line.Contains("is gone"));
            Assert.False(c.Session!.IsBusy);
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog != true, "The error closed")) yield return tick;
            Assert.True(c.Session.IsDirty);
            Assert.Equal("Added", Listed(c, "new.txt"));
        }
    }

    [Fact]
    public void A_save_of_a_file_changed_on_disk_reads_it_again_and_keeps_the_changes()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            Rewrite(c, "top.txt", "docs/a.txt", "extra.txt");
            var results = new List<bool>();
            c.Session!.Save(results.Add);
            foreach (bool tick in Wait(() => Info(c, "src.zip changed on disk. Your changes were kept: check them and save again."), "The message")) yield return tick;

            Assert.Equal([false], results);
            Assert.True(c.Session.IsDirty);
            Assert.Equal("Deleted", Listed(c, "top.txt"));
            Assert.Equal("None", Listed(c, "extra.txt"));
            Assert.Contains("extra.txt", c.View.List!.Entries.Select(e => e?.Name));

            Press(c, Key.S.WithCtrl);
            foreach (bool tick in UntilSaved(c)) yield return tick;
            Assert.Equal(["docs/a.txt", "extra.txt"], FilesOf(c.Archive));
        }
    }

    [Fact]
    public void Activation_reads_a_changed_file_again_keeping_the_changes_and_F5_without_a_change_says_nothing()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            var document = c.View.Document!;
            var listing = document.Listing;
            Press(c, Key.F5);
            foreach (bool tick in Wait(() => !ReferenceEquals(document.Listing, listing), "The refresh")) yield return tick;
            Assert.False(Info(c, "changed on disk"), LastRow(c));
            Assert.Equal("Deleted", Listed(c, "top.txt"));

            c.Workspace.Browse();
            Rewrite(c, "top.txt", "extra.txt");
            Press(c, Key.PageDown.WithCtrl);
            foreach (bool tick in Wait(() => Info(c, "changed on disk. Your changes were kept"), "The message")) yield return tick;
            Assert.Same(document, c.View.Document);
            Assert.True(c.Session!.IsDirty);
            Assert.Equal("Deleted", Listed(c, "top.txt"));
            Assert.Equal("None", Listed(c, "extra.txt"));
        }
    }

    [Fact]
    public void An_addition_that_no_longer_fits_the_changed_archive_is_listed_as_dropped()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            Put(c, "new.txt", "n");
            foreach (bool tick in AddFromSplit(c, "new.txt")) yield return tick;
            Rewrite(c, "new.txt/inner", "top.txt");
            FocusArchive(c);
            Press(c, Key.F5);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog == true, "The dropped additions")) yield return tick;

            // The dialog is open before its first draw.
            foreach (bool tick in Wait(() => Lines(c).Any(line => line.Contains("is not added any more")), "The dialog's text")) yield return tick;
            Assert.True(Info(c, "changed on disk"), LastRow(c));
            Assert.False(c.Session!.IsDirty);
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => DialogScope.Of(c.View)?.HasOpenDialog != true, "The dialog closed")) yield return tick;
        }
    }

    [Fact]
    public void A_failed_refresh_keeps_the_tab_and_its_changes()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            FileListView list = c.View.List!;
            File.WriteAllText(c.Archive, "not an archive");
            Press(c, Key.F5);
            foreach (bool tick in UntilShown(c, "Press F5")) yield return tick;

            Assert.Same(list, c.View.List);
            Assert.True(c.Session!.IsDirty);
            Assert.Equal("Deleted", Listed(c, "top.txt"));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Closing_a_changed_archive_asks_to_save_discard_or_cancel(int choice)
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            ArchiveSession session = c.Session!;
            int asked = 0;
            c.Workspace.ClosePrompt = _ => { asked++; return choice; };
            c.Workspace.Close(session);
            if (choice == 2)
            {
                Assert.Same(session, c.Workspace.Active);
                Assert.True(session.IsDirty);
            }
            else foreach (bool tick in Wait(() => !c.Workspace.Sessions.Contains(session), "The close")) yield return tick;

            Assert.Equal(1, asked);
            Assert.Equal(choice != 0, FilesOf(c.Archive).Contains("top.txt"));
        }
    }

    [Fact]
    public void Quit_waits_for_a_running_save()
    {
        using var gate = new ManualResetEventSlim(false);
        string[]? saved = null;
        bool waited = false;
        Run(MakeSource, Steps);
        Assert.True(waited);
        Assert.NotNull(saved);
        Assert.DoesNotContain("top.txt", saved);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            ArchiveSession session = c.Session!;
            session.RunSave = (save, progress, token) =>
            {
                gate.Wait(token);
                return save.Run(progress, token);
            };
            Press(c, Key.S.WithCtrl);
            session.Changed += () => { if (!session.IsBusy) saved = FilesOf(c.Archive); };
            c.Workspace.Quit();
            foreach (bool tick in UntilShown(c, "Waiting for")) yield return tick;
            waited = true;
            gate.Set();
            foreach (bool tick in Wait(() => false, "The quit")) yield return tick;
        }
    }

    [Fact]
    public void A_tab_disposed_during_a_save_tells_the_caller_once_that_it_failed()
    {
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            byte[] before = File.ReadAllBytes(c.Archive);
            var session = new ArchiveSession(c.Workspace, c.Archive, new TextDisplayOptions());
            foreach (bool tick in Wait(() => session.Document is not null, "The read")) yield return tick;
            session.Document!.Delete(["top.txt"]);
            session.RunSave = (save, progress, token) =>
            {
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(10));
                return save.Run(progress, token);
            };
            var results = new List<bool>();
            session.Save(results.Add);
            Assert.True(session.IsBusy);
            session.Dispose();

            foreach (bool tick in Wait(() => results.Count > 0, "The answer")) yield return tick;
            for (int i = 0; i < 5; i++) yield return true;
            Assert.Equal([false], results);
            Assert.Equal(before, File.ReadAllBytes(c.Archive));
        }
    }

    // A save that waits at the first gate with 45% written, and at the second one while it is checked.
    private static void HoldSave(Context c, ManualResetEventSlim writing, ManualResetEventSlim checking) =>
        c.Session!.RunSave = (save, progress, token) =>
        {
            progress(new ArchiveSaveProgress(false, 45, 100));
            writing.Wait(token);
            progress(new ArchiveSaveProgress(true, 0, 0));
            checking.Wait(token);
            return save.Run(null, token);
        };

    // A read again that waits at the first gate before it has a number, and at the second one with 45% read. It is named at once.
    private static void HoldRefresh(Context c, ManualResetEventSlim unknown, ManualResetEventSlim known)
    {
        c.Session!.ShowDelay = TimeSpan.Zero;
        c.Session.RunRefresh = (refresh, token, progress) =>
        {
            unknown.Wait(token);
            progress(45, 100);
            known.Wait(token);
            return refresh.Run(token);
        };
    }

    // Reads of texts that wait at the gate. It notes the token of each one, and it is named at once.
    private static List<CancellationToken> HoldTexts(Context c, ManualResetEventSlim gate)
    {
        var tokens = new List<CancellationToken>();
        c.Session!.ShowDelay = TimeSpan.Zero;
        c.Session.ReadText = (listing, entry, size, token) =>
        {
            lock (tokens) tokens.Add(token);
            gate.Wait(token);
            return ReadOnlyTextSession.ReadEntry(listing, entry, size, token);
        };
        return tokens;
    }

    private static int Count(List<CancellationToken> tokens)
    {
        lock (tokens) return tokens.Count;
    }

    private static IEnumerable<bool> UntilGone(Context c, string status) =>
        Wait(() => !c.View.StatusText.Contains(status, StringComparison.Ordinal), status + " gone");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_save_shows_the_percentage_and_then_the_check_and_Esc_cancels_either(bool duringCheck)
    {
        using var writing = new ManualResetEventSlim(false);
        using var checking = new ManualResetEventSlim(false);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            byte[] before = File.ReadAllBytes(c.Archive);
            foreach (bool tick in Delete(c, "top.txt")) yield return tick;
            HoldSave(c, writing, checking);
            Press(c, Key.S.WithCtrl);
            foreach (bool tick in UntilShown(c, "Saving 45%")) yield return tick;
            if (duringCheck)
            {
                writing.Set();
                foreach (bool tick in UntilShown(c, "Checking…")) yield return tick;
                Assert.DoesNotContain("Saving", c.View.StatusText);
            }

            Press(c, Key.Esc);
            foreach (bool tick in Wait(() => !c.Session!.IsBusy, "The cancel")) yield return tick;

            Assert.True(Info(c, "Save cancelled. Nothing was changed."), LastRow(c));
            Assert.DoesNotContain("Checking", c.View.StatusText);
            Assert.DoesNotContain("Saving", c.View.StatusText);
            Assert.True(c.Session!.IsDirty);
            Assert.Equal(before, File.ReadAllBytes(c.Archive));
        }
    }

    [Fact]
    public void The_first_read_shows_the_name_and_then_the_percentage_in_the_place_of_the_list()
    {
        using var unknown = new ManualResetEventSlim(false);
        using var known = new ManualResetEventSlim(false);
        Run(
            MakeSource,
            Steps,
            configure: factory => factory.ReadDocument = (path, token, progress) =>
            {
                unknown.Wait(token);
                progress(45, 100);
                known.Wait(token);
                return ArchiveDocument.Open(path, token);
            });

        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(c.Archive));
            Assert.Contains(Lines(c), line => line.Contains("Reading src.zip…"));
            Assert.DoesNotContain(Lines(c), line => line.Contains('%'));
            unknown.Set();
            foreach (bool tick in UntilShown(c, "Reading src.zip… 45%")) yield return tick;
            known.Set();
            foreach (bool tick in Wait(() => c.View.List is not null, "The list")) yield return tick;
            Assert.DoesNotContain(Lines(c), line => line.Contains("Reading"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reading_again_is_shown_in_the_status_and_Esc_keeps_what_is_shown(bool withNumber)
    {
        using var unknown = new ManualResetEventSlim(false);
        using var known = new ManualResetEventSlim(false);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            HoldRefresh(c, unknown, known);
            var listing = c.View.Document!.Listing;
            Rewrite(c, "extra.txt");
            Press(c, Key.F5);
            foreach (bool tick in UntilShown(c, "Reading…")) yield return tick;
            if (withNumber)
            {
                unknown.Set();
                foreach (bool tick in UntilShown(c, "Reading 45%")) yield return tick;
            }

            // The list is still the one read before, and it works.
            Press(c, Key.CursorDown);
            Assert.Equal("top.txt", c.View.List!.Current?.Name);
            Press(c, Key.Esc);

            Assert.True(Info(c, "Reading cancelled."), LastRow(c));
            Assert.DoesNotContain("Reading", c.View.StatusText);
            Assert.Same(listing, c.View.Document.Listing);
            for (int i = 0; i < 10; i++) yield return true;
            Assert.Same(listing, c.View.Document.Listing);
            Assert.Empty(c.Errors);
        }
    }

    [Fact]
    public void A_read_again_and_an_opening_are_not_named_before_the_delay()
    {
        using var gate = new ManualResetEventSlim(false);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            HoldRefresh(c, gate, gate);
            HoldTexts(c, gate);
            c.Session!.ShowDelay = TimeSpan.FromHours(1);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            Press(c, Key.F5);
            for (int i = 0; i < 25; i++) yield return true;
            Assert.DoesNotContain("Reading", c.View.StatusText);
            Assert.DoesNotContain("Opening", c.View.StatusText);
            gate.Set();
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
        }
    }

    [Fact]
    public void Opening_names_the_latest_entry_reads_each_once_and_Esc_cancels_without_a_tab_or_an_error()
    {
        using var gate = new ManualResetEventSlim(false);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            var tokens = HoldTexts(c, gate);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in UntilShown(c, "Opening top.txt…")) yield return tick;
            foreach (bool tick in Enter(c, "docs")) yield return tick;
            foreach (bool tick in Select(c, "a.txt")) yield return tick;
            Press(c, Key.Enter);
            Press(c, Key.Enter);
            foreach (bool tick in UntilShown(c, "Opening a.txt…")) yield return tick;
            foreach (bool tick in Wait(() => Count(tokens) == 2, "Both reads")) yield return tick;

            Press(c, Key.Esc);
            foreach (bool tick in UntilShown(c, "Opening top.txt…")) yield return tick;
            Assert.Equal(1, tokens.Count(token => token.IsCancellationRequested));
            Press(c, Key.Esc);
            Assert.DoesNotContain("Opening", c.View.StatusText);
            Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
            string message = LastRow(c);
            gate.Set();
            for (int i = 0; i < 10; i++) yield return true;

            Assert.Empty(c.Workspace.Sessions.OfType<ReadOnlyTextSession>());
            Assert.Empty(c.Errors);
            Assert.Equal(message, LastRow(c));

            // A cancelled entry is read again when it is asked for.
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
            Assert.Equal(3, Count(tokens));
        }
    }

    [Fact]
    public void The_status_names_the_save_first_then_the_read_again_and_Esc_cancels_what_is_named()
    {
        using var gate = new ManualResetEventSlim(false);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            foreach (bool tick in Delete(c, "docs")) yield return tick;
            var tokens = HoldTexts(c, gate);
            HoldSave(c, gate, gate);
            HoldRefresh(c, gate, gate);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in UntilShown(c, "Opening top.txt…")) yield return tick;
            Press(c, Key.F5);
            foreach (bool tick in UntilShown(c, "Reading…")) yield return tick;
            Assert.DoesNotContain("Opening", c.View.StatusText);
            Press(c, Key.Esc);
            Assert.Contains("Opening top.txt…", c.View.StatusText);

            Press(c, Key.S.WithCtrl);
            Assert.Contains("Saving", c.View.StatusText);
            Assert.DoesNotContain("Opening", c.View.StatusText);
            Press(c, Key.Esc);
            foreach (bool tick in Wait(() => !c.Session!.IsBusy, "The cancel")) yield return tick;
            Assert.Contains("Opening top.txt…", c.View.StatusText);
            Assert.All(tokens, token => Assert.False(token.IsCancellationRequested));
            gate.Set();
            foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
        }
    }

    [Fact]
    public void Closing_the_tab_while_a_text_is_read_cancels_the_read_and_opens_nothing()
    {
        using var gate = new ManualResetEventSlim(false);
        Run(MakeSource, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            var tokens = HoldTexts(c, gate);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => Count(tokens) == 1, "The read")) yield return tick;
            c.Workspace.Close(c.Session!);
            Assert.True(tokens[0].IsCancellationRequested);
            for (int i = 0; i < 10; i++) yield return true;

            Assert.Empty(c.Workspace.Sessions);
            Assert.Empty(c.Errors);
        }
    }

    [Fact]
    public void Disposing_the_workspace_cancels_a_text_read()
    {
        using var gate = new ManualResetEventSlim(false);
        List<CancellationToken> tokens = [];
        Run(MakeSource, Steps);
        Assert.True(Assert.Single(tokens).IsCancellationRequested);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            tokens = HoldTexts(c, gate);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            foreach (bool tick in Wait(() => Count(tokens) == 1, "The read")) yield return tick;
        }
    }

    [Fact]
    public void A_text_that_is_read_while_another_tab_is_shown_opens_behind_it()
    {
        using var gate = new ManualResetEventSlim(false);
        Run(
            root =>
            {
                MakeSource(root);
                File.WriteAllText(Path.Combine(root, "note.txt"), "note");
            },
            Steps);

        IEnumerable<bool> Steps(Context c)
        {
            foreach (bool tick in OpenArchive(c)) yield return tick;
            HoldTexts(c, gate);
            foreach (bool tick in Select(c, "top.txt")) yield return tick;
            Press(c, Key.Enter);
            Assert.True(c.Workspace.Open(Path.Combine(c.Root, "note.txt")));
            var note = Assert.IsType<TextEditorSession>(c.Workspace.Active);

            gate.Set();
            foreach (bool tick in Wait(() => c.Workspace.Sessions.OfType<ReadOnlyTextSession>().Any(), "The text")) yield return tick;

            Assert.Same(note, c.Workspace.Active);
            Assert.True(((TextEditorView)note.View).Area.HasFocus);
            Assert.True(Info(c, "top.txt is open in a tab of its own."), LastRow(c));
        }
    }

    [Theory]
    [InlineData("save")]
    [InlineData("read")]
    [InlineData("open")]
    public void Another_tab_is_fully_usable_while_work_of_the_archive_is_held(string work)
    {
        using var gate = new ManualResetEventSlim(false);
        Run(
            root =>
            {
                MakeSource(root);
                File.WriteAllText(Path.Combine(root, "note.txt"), "note");
            },
            Steps);

        IEnumerable<bool> Steps(Context c)
        {
            string note = Path.Combine(c.Root, "note.txt");
            foreach (bool tick in OpenArchive(c)) yield return tick;
            var archive = c.Session!;
            string status;
            if (work == "save")
            {
                foreach (bool tick in Delete(c, "top.txt")) yield return tick;
                HoldSave(c, gate, gate);
                Press(c, Key.S.WithCtrl);
                status = "Saving 45%";
            }
            else if (work == "read")
            {
                HoldRefresh(c, gate, gate);
                Rewrite(c, "extra.txt");
                Press(c, Key.F5);
                status = "Reading…";
            }
            else
            {
                HoldTexts(c, gate);
                foreach (bool tick in Select(c, "top.txt")) yield return tick;
                Press(c, Key.Enter);
                status = "Opening top.txt…";
            }

            foreach (bool tick in UntilShown(c, status)) yield return tick;

            Assert.True(c.Workspace.Open(note));
            var text = Assert.IsType<TextEditorSession>(c.Workspace.Active);
            var view = (TextEditorView)text.View;
            foreach (bool tick in Wait(() => view.Area.Text == "note" && view.Area.HasFocus, "The note")) yield return tick;
            c.App.Keyboard.RaiseKeyDownEvent((Key)'x');
            Assert.True(text.IsDirty);
            Press(c, Key.S.WithCtrl);
            foreach (bool tick in Wait(() => !text.IsDirty && File.ReadAllText(note).Contains('x'), "The text saved")) yield return tick;
            c.Workspace.Browse();
            foreach (bool tick in Wait(() => c.Browser.Visible && c.Browser.HasFocus, "The browser")) yield return tick;

            Assert.True(c.Workspace.Open(c.Archive));
            Assert.Same(archive, c.Workspace.Active);
            foreach (bool tick in UntilShown(c, status)) yield return tick;
            gate.Set();

            if (work == "save")
            {
                foreach (bool tick in UntilSaved(c)) yield return tick;
                Assert.DoesNotContain("top.txt", FilesOf(c.Archive));
                Assert.Same(archive, c.Workspace.Active);
            }
            else if (work == "read")
            {
                foreach (bool tick in Wait(() => c.View.List!.Entries.Any(e => e?.Name == "extra.txt"), "The new entry")) yield return tick;
                Assert.Same(archive, c.Workspace.Active);
            }
            else
            {
                foreach (bool tick in Wait(() => c.Workspace.Active is ReadOnlyTextSession, "The text")) yield return tick;
                Assert.Equal("top\n", ((TextEditorView)c.Workspace.Active!.View).Area.Text);
                Assert.DoesNotContain("Opening", archive.ArchiveView.StatusText);
            }
        }
    }
}
