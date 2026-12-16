using Shared.Core;
using System.Diagnostics;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.FileServices;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Termex.Tests;

/// <summary>
/// The Recent files dialog through its keys: the tree has the focus when it opens, a printable key moves the focus to the filter and is typed there,
/// Enter opens a file or shows a folder in the browser and closes the dialog, a missing file or folder shows its error and stays, Space pins a file or
/// folder and Del removes a file and saves the list, the path line follows the cursor, the filter rebuilds the tree, and the parts of a file are drawn
/// in their colours. The steps run on the loop while the dialog runs; a dialog the steps leave open is closed after a while, so a failing test does
/// not hang.
/// </summary>
public sealed class RecentFilesDialogTests
{
    // Synthetic absolute paths: "/" on Linux, "C:\" on Windows. The context is proj, under home; the files are in its src folder.
    private static readonly string Root = OperatingSystem.IsWindows() ? "C:\\" : "/";
    private static readonly string Home = Path.Combine(Root, "home", "u");
    private static readonly string Proj = Path.Combine(Home, "proj");
    private static readonly string Src = Path.Combine(Proj, "src");

    // Most recent first: a1 is the first file, and the grid holds all five on one row at the dialog's width.
    private static readonly string[] Files = new[] { "a1.cs", "a2.cs", "a3.cs", "a4.cs", "a5.cs" }.Select(name => Path.Combine(Src, name)).ToArray();

    private const int Width = 120;
    private const int Height = 35;

    [Fact]
    public void Enter_opens_the_first_file_and_closes_the_dialog_with_it_as_the_result()
    {
        var opened = new List<string>();

        RecentFilesDialog dialog = Run(null, _ => true, path => { opened.Add(path); return true; }, (app, _) =>
            app.Keyboard.RaiseKeyDownEvent(Key.Enter));

        Assert.Equal([Files[0]], opened);
        Assert.Equal(Files[0], dialog.Result);
    }

    [Fact]
    public void A_missing_file_shows_the_error_and_the_dialog_stays_open()
    {
        var opened = new List<string>();
        var errors = new List<string>();
        bool stillOpen = false;

        RecentFilesDialog dialog = Run(null, path => path != Files[0], path => { opened.Add(path); return true; }, (app, dialog) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            stillOpen = app.TopRunnableView == dialog;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, errors);

        Assert.True(stillOpen);
        Assert.Empty(opened);
        Assert.Equal([$"File no longer exists: {Files[0]}"], errors);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Esc_closes_the_dialog_without_a_result()
    {
        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, _) => app.Keyboard.RaiseKeyDownEvent(Key.Esc));

        Assert.Null(dialog.Result);
    }

    [Fact]
    public void The_tree_has_the_focus_on_the_most_recent_file_when_the_dialog_opens()
    {
        bool treeFocused = false;
        string? file = null;

        Run(null, _ => true, _ => true, (app, dialog) =>
        {
            treeFocused = dialog.TreeHasFocus;
            file = dialog.TreeLayout.FileAt(dialog.TreeCursor!.Value)?.FullPath;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.True(treeFocused);
        Assert.Equal(Files[0], file);
    }

    [Fact]
    public void A_printable_key_in_the_tree_moves_the_focus_to_the_filter_and_types_it_there()
    {
        bool filterFocused = false;
        string? text = null;
        List<string> matches = [];

        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, shown) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.A);
            app.Keyboard.RaiseKeyDownEvent(Key.D4);
            filterFocused = shown.FilterHasFocus;
            text = shown.FilterText;
            matches.AddRange(shown.TreeLayout.Targets.Select(target => shown.TreeLayout.IdOf(target)).Where(id => id.EndsWith(".cs", StringComparison.Ordinal)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.True(filterFocused);
        Assert.Equal("a4", text);
        Assert.Equal([Files[3]], matches);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Down_from_the_filter_moves_the_focus_to_the_tree()
    {
        bool treeFocused = false;

        Run(null, _ => true, _ => true, (app, shown) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.A);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            treeFocused = shown.TreeHasFocus;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.True(treeFocused);
    }

    [Fact]
    public void Tab_moves_the_focus_between_the_filter_and_the_tree()
    {
        var focus = new List<bool>();

        Run(null, _ => true, _ => true, (app, shown) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            focus.Add(shown.FilterHasFocus);
            app.Keyboard.RaiseKeyDownEvent(Key.Tab);
            focus.Add(shown.TreeHasFocus);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.Equal([true, true], focus);
    }

    [Fact]
    public void Esc_in_the_filter_clears_it_and_moves_the_focus_to_the_tree_without_closing()
    {
        bool stillOpen = false;
        bool treeFocused = false;
        string? text = null;

        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, shown) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.A);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            stillOpen = app.TopRunnableView == shown;
            treeFocused = shown.TreeHasFocus;
            text = shown.FilterText;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.True(stillOpen);
        Assert.True(treeFocused);
        Assert.Equal(string.Empty, text);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Enter_in_the_filter_opens_the_first_match()
    {
        var opened = new List<string>();

        RecentFilesDialog dialog = Run(null, _ => true, path => { opened.Add(path); return true; }, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.A);
            app.Keyboard.RaiseKeyDownEvent(Key.D4);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        });

        Assert.Equal([Files[3]], opened);
        Assert.Equal(Files[3], dialog.Result);
    }

    [Fact]
    public void Del_removes_the_file_from_the_list_saves_it_and_moves_the_cursor_to_the_next_item()
    {
        WithStore(store =>
        {
            RecentFiles recent = RecentFiles.Load(store);
            foreach (string file in Files.Reverse())
            {
                recent.Add(file);
            }

            recent.TrySave();
            RecentFilesDialog dialog = Run(recent, _ => true, _ => true, (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Delete);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

            Assert.DoesNotContain(Files[0], recent.Files);
            Assert.DoesNotContain(Files[0], RecentFiles.Load(store).Files);
            Assert.Equal(Files[1], dialog.TreeLayout.FileAt(dialog.TreeCursor!.Value)?.FullPath);
        });
    }

    [Fact]
    public void Space_pins_the_file_saves_it_moves_it_first_in_its_node_and_keeps_the_cursor_on_it()
    {
        WithStore(store =>
        {
            RecentFiles recent = StoredFiles(store);
            bool pinnedOnDisk = false;
            Attribute marker = default;
            Attribute unpinnedName = default;
            string? first = null;
            string? cursor = null;

            RecentFilesDialog dialog = Run(recent, _ => true, _ => true, (app, shown) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
                app.Keyboard.RaiseKeyDownEvent(Key.Space);
                pinnedOnDisk = RecentFiles.Load(store).IsPinned(Files[2]);
                first = shown.TreeLayout.Rows.First(row => row.Kind == RecentRowKind.Files).Cells[0].File.FullPath;
                cursor = shown.TreeLayout.FileAt(shown.TreeCursor!.Value)?.FullPath;

                app.LayoutAndDraw();
                string[] screen = Screen(app);
                int row = Array.FindIndex(screen, line => line.Contains('•'));
                marker = AttributeAt(app, row, screen[row].IndexOf('•'));
                int name = screen[row].IndexOf("a3.cs", StringComparison.Ordinal);
                unpinnedName = AttributeAt(app, row, name);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

            Assert.True(recent.IsPinned(Files[2]));
            Assert.True(pinnedOnDisk);
            Assert.Equal(Files[2], first);
            Assert.Equal(Files[2], cursor);
            Assert.Equal(PickerColors.Repo, marker.Foreground);
            Assert.NotEqual(PickerColors.Repo, unpinnedName.Foreground);
            Assert.Null(dialog.Result);
        });
    }

    [Fact]
    public void Space_again_unpins_the_file_and_saves_the_list()
    {
        WithStore(store =>
        {
            RecentFiles recent = StoredFiles(store);
            bool pinnedAfterFirst = false;

            Run(recent, _ => true, _ => true, (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.Space);
                pinnedAfterFirst = RecentFiles.Load(store).IsPinned(Files[0]);
                app.Keyboard.RaiseKeyDownEvent(Key.Space);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

            Assert.True(pinnedAfterFirst);
            Assert.False(recent.IsPinned(Files[0]));
            Assert.Empty(RecentFiles.Load(store).Pinned);
        });
    }

    [Fact]
    public void Space_on_a_folder_node_pins_the_folder_and_draws_its_marker()
    {
        WithStore(store =>
        {
            RecentFiles recent = StoredFiles(store);
            string? line = null;

            Run(recent, _ => true, _ => true, (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                app.Keyboard.RaiseKeyDownEvent(Key.Space);
                app.LayoutAndDraw();
                line = Screen(app).FirstOrDefault(text => text.Contains("• src/", StringComparison.Ordinal));
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

            Assert.True(recent.IsPinned(Src));
            Assert.True(RecentFiles.Load(store).IsPinned(Src));
            Assert.NotNull(line);
        });
    }

    [Fact]
    public void Space_on_a_group_header_does_nothing()
    {
        WithStore(store =>
        {
            RecentFiles recent = StoredFiles(store);

            Run(recent, _ => true, _ => true, (app, _) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                app.Keyboard.RaiseKeyDownEvent(Key.Space);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

            Assert.Empty(recent.Pinned);
            Assert.Empty(RecentFiles.Load(store).Pinned);
        });
    }

    [Fact]
    public void A_pinned_folder_stays_when_its_last_file_is_removed()
    {
        WithStore(store =>
        {
            RecentFiles recent = StoredFiles(store);
            bool hasNode = false;

            RecentFilesDialog dialog = Run(recent, _ => true, _ => true, (app, shown) =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
                app.Keyboard.RaiseKeyDownEvent(Key.Space);
                app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
                for (int removed = 0; removed < Files.Length; removed++)
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Delete);
                }

                hasNode = shown.TreeLayout.Rows.Any(row => row.Kind == RecentRowKind.Node && row.Node.Key == Src);
                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            });

            Assert.True(hasNode);
            Assert.Empty(recent.Files);
            Assert.True(RecentFiles.Load(store).IsPinned(Src));
            Assert.Null(dialog.Result);
        });
    }

    [Fact]
    public void Enter_on_a_folder_node_shows_the_folder_in_the_browser_and_closes_the_dialog()
    {
        var shown = new List<string>();

        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, shownFolders: shown);

        Assert.Equal([Src], shown);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Enter_on_the_folder_header_shows_the_context_in_the_browser()
    {
        var shown = new List<string>();

        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, shownFolders: shown);

        Assert.Equal([Proj], shown);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Enter_on_the_repository_header_shows_the_repository_root_in_the_browser()
    {
        var shown = new List<string>();

        Run(null, _ => true, _ => true, (app, dialog) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Home);
            PressDownUntil(app, dialog, row => row.Kind == RecentRowKind.Header && row.Node.Key == RecentGroupKind.Repository.ToString());
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
        }, shownFolders: shown, repoRootOf: _ => Home, extraFiles: [Path.Combine(Home, "README.md")]);

        Assert.Equal([Home], shown);
    }

    [Fact]
    public void Enter_on_the_elsewhere_header_does_nothing()
    {
        var shown = new List<string>();
        bool stillOpen = false;

        Run(null, _ => true, _ => true, (app, dialog) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.Home);
            PressDownUntil(app, dialog, row => row.Kind == RecentRowKind.Header && row.Node.Key == RecentGroupKind.Elsewhere.ToString());
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            stillOpen = app.TopRunnableView == dialog;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, shownFolders: shown, extraFiles: [Path.Combine(Root, "tmp", "loose.txt")]);

        Assert.True(stillOpen);
        Assert.Empty(shown);
    }

    [Fact]
    public void Enter_on_a_missing_folder_shows_the_error_and_the_dialog_stays_open()
    {
        var shown = new List<string>();
        var errors = new List<string>();
        bool stillOpen = false;

        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, dialog) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorUp);
            app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            stillOpen = app.TopRunnableView == dialog;
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, errors, shownFolders: shown, folderExists: path => path != Src);

        Assert.True(stillOpen);
        Assert.Empty(shown);
        Assert.Equal([$"Folder no longer exists: {Src}"], errors);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void A_pinned_folder_that_does_not_exist_is_drawn_faint()
    {
        string gone = Path.Combine(Proj, "gone");
        WithStore(store =>
        {
            RecentFiles recent = StoredFiles(store);
            recent.Pin(gone);
            bool faint = false;
            string? line = null;

            Run(recent, _ => true, _ => true, (app, _) =>
            {
                app.LayoutAndDraw();
                string[] screen = Screen(app);
                int row = Array.FindIndex(screen, text => text.Contains("gone/", StringComparison.Ordinal));
                line = row < 0 ? null : screen[row];
                if (row >= 0)
                {
                    faint = AttributeAt(app, row, screen[row].IndexOf("gone/", StringComparison.Ordinal)).Style.HasFlag(TextStyle.Faint);
                }

                app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            }, folderExists: path => path != gone);

            Assert.NotNull(line);
            Assert.True(faint);
            Assert.Contains("• gone/", line, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_path_line_follows_the_cursor_and_marks_a_missing_file()
    {
        var lines = new List<string>();

        Run(null, path => path != Files[2], _ => true, (app, dialog) =>
        {
            lines.Add(dialog.PathLine.Text);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            lines.Add(dialog.PathLine.Text);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            lines.Add(dialog.PathLine.Text);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.Equal(["~/proj/src/a1.cs", "~/proj/src/a2.cs", "~/proj/src/a3.cs  (not found)"], lines);
    }

    [Fact]
    public void Typing_a_filter_rebuilds_the_tree_and_selects_the_first_match()
    {
        List<string> matches = [];
        RecentFilesDialog dialog = Run(null, _ => true, _ => true, (app, shown) =>
        {
            shown.FilterText = "a4";
            matches.AddRange(shown.TreeLayout.Targets.Select(target => shown.TreeLayout.IdOf(target)).Where(id => id.EndsWith(".cs", StringComparison.Ordinal)));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        Assert.Equal([Files[3]], matches);
        Assert.Null(dialog.Result);
    }

    [Fact]
    public void Left_collapses_the_node_and_Right_expands_it_again()
    {
        var counts = new List<int>();

        Run(null, _ => true, _ => true, (app, dialog) =>
        {
            counts.Add(dialog.TreeLayout.Rows.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            counts.Add(dialog.TreeLayout.Rows.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorRight);
            counts.Add(dialog.TreeLayout.Rows.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });

        // Header, node and the grid row of five files; collapsed, only the header and the node; expanded again.
        Assert.Equal([3, 2, 3], counts);
    }

    [Fact]
    public void A_collapsed_node_stays_collapsed_when_the_dialog_is_opened_again()
    {
        var collapsed = new HashSet<string>();
        var counts = new List<int>();

        Run(null, _ => true, _ => true, (app, _) =>
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorLeft);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, collapsed: collapsed);

        Run(null, _ => true, _ => true, (app, dialog) =>
        {
            counts.Add(dialog.TreeLayout.Rows.Count);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, collapsed: collapsed);

        // The node is still collapsed: the header and the node only, not the grid row of five files.
        Assert.Single(collapsed);
        Assert.Equal([2], counts);
    }

    [Fact]
    public void The_parts_of_a_file_are_drawn_in_the_picker_and_browser_colours()
    {
        // The note is the least recent file, in a folder of its own: it is the group's own file, so it is the first row and the cursor's file.
        string note = Path.Combine(Proj, "notes", "n.md");
        Color extension = new FileSystemColorProvider().ExtensionToColor[".cs"];
        Color name = default;
        Color folder = default;
        Attribute noteFolder = default;
        Attribute noteSelectedName = default;
        Attribute a2Name = default;
        Attribute a2Extension = default;
        Attribute a3Name = default;

        Run(null, path => path != Files[2], _ => true, (app, dialog) =>
        {
            app.LayoutAndDraw();
            Attribute normal = dialog.Tree.GetAttributeForRole(VisualRole.Normal);
            name = PickerColors.Name(normal.Background, app.Driver!.DefaultAttribute);
            folder = PickerColors.FolderName(normal.Background, app.Driver.DefaultAttribute);
            string[] screen = Screen(app);

            int noteRow = Array.FindIndex(screen, line => line.Contains("notes/n.md", StringComparison.Ordinal));
            int noteColumn = screen[noteRow].IndexOf("notes/n.md", StringComparison.Ordinal);
            noteFolder = AttributeAt(app, noteRow, noteColumn);
            noteSelectedName = AttributeAt(app, noteRow, noteColumn + "notes/".Length);

            int fileRow = Array.FindIndex(screen, line => line.Contains("a2.cs", StringComparison.Ordinal));
            int a2Column = screen[fileRow].IndexOf("a2.cs", StringComparison.Ordinal);
            a2Name = AttributeAt(app, fileRow, a2Column);
            a2Extension = AttributeAt(app, fileRow, a2Column + "a2".Length);

            int missingColumn = screen[fileRow].IndexOf("a3.cs", StringComparison.Ordinal);
            a3Name = AttributeAt(app, fileRow, missingColumn);
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        }, extraFiles: [note]);

        // The directory is the folder colour even on the cursor's row; the cursor's name is a block of the name colour, and an unselected file's name is
        // the name colour with its extension in the browser's colour for the type.
        Assert.Equal(folder, noteFolder.Foreground);
        Assert.Equal(SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: false), noteSelectedName);
        Assert.Equal(name, a2Name.Foreground);
        Assert.Equal(extension, a2Extension.Foreground);
        Assert.True(a3Name.Style.HasFlag(TextStyle.Faint));
        Assert.False(a2Name.Style.HasFlag(TextStyle.Faint));
    }

    // Runs a test body with a store path that is deleted afterwards.
    private static void WithStore(Action<string> body)
    {
        string store = Path.Combine(Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
        {
            body(store);
        }
        finally
        {
            File.Delete(store);
        }
    }

    // The recent list in a store, with the files of the dialog: the first file is the most recent.
    private static RecentFiles StoredFiles(string store)
    {
        RecentFiles recent = RecentFiles.Load(store);
        foreach (string file in Files.Reverse())
        {
            recent.Add(file);
        }

        recent.TrySave();
        return recent;
    }

    // Presses Down until the row under the cursor is the wanted one. The test fails when it is not reached within a few presses.
    private static void PressDownUntil(IApplication app, RecentFilesDialog dialog, Func<RecentRow, bool> wanted)
    {
        for (int press = 0; press < 20 && !wanted(dialog.TreeLayout.Rows[dialog.TreeCursor!.Value.Row]); press++)
        {
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
        }

        Assert.True(wanted(dialog.TreeLayout.Rows[dialog.TreeCursor!.Value.Row]), "the wanted row was not reached");
    }

    // The dialog over the files, run while the steps run on the loop. Returns the dialog after it closed. The store is the recent list; when none is
    // given, the list is empty and nothing is saved. The extra files are added to the list as the least recent ones, in the order given.
    private static RecentFilesDialog Run(
        RecentFiles? recent,
        Func<string, bool> exists,
        Func<string, bool> open,
        Action<IApplication, RecentFilesDialog> whileOpen,
        List<string>? errors = null,
        IReadOnlyList<string>? extraFiles = null,
        HashSet<string>? collapsed = null,
        Func<string, bool>? folderExists = null,
        List<string>? shownFolders = null,
        Func<string, string?>? repoRootOf = null)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);

        // Add puts a file at the front, so the least recent file is added first.
        RecentFiles list = recent ?? RecentFiles.Load(Path.Combine(Path.GetTempPath(), $"termex-empty-{Guid.NewGuid():N}.json"));
        if (recent is null)
        {
            foreach (string file in (extraFiles ?? []).Reverse())
            {
                list.Add(file);
            }

            foreach (string file in Files.Reverse())
            {
                list.Add(file);
            }
        }

        var folders = shownFolders ?? new List<string>();
        var dialog = new RecentFilesDialog(app, list, collapsed ?? [], Proj, Home, repoRootOf ?? (_ => null), exists, folderExists ?? (_ => true),
            open, path => { folders.Add(path); return true; }, message => errors?.Add(message));

        bool opened = false;
        bool stoppedByTimeout = false;
        Exception? failure = null;
        var waited = Stopwatch.StartNew();
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (opened)
            {
                // The steps never close the dialog: it is closed here after a while, so that the test fails rather than waits.
                if (!stoppedByTimeout && waited.Elapsed > TimeSpan.FromSeconds(5) && app.TopRunnableView == dialog)
                {
                    stoppedByTimeout = true;
                    app.RequestStop(dialog);
                }

                return !stoppedByTimeout;
            }

            if (app.TopRunnableView != dialog)
            {
                return true;
            }

            opened = true;
            waited.Restart();
            try
            {
                whileOpen(app, dialog);
            }
            catch (Exception ex)
            {
                failure = ex;
                app.RequestStop(dialog);
            }

            return true;
        });

        app.Run(dialog);
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        Assert.True(opened, "the dialog did not open");
        Assert.False(stoppedByTimeout, "the steps did not close the dialog");
        return dialog;
    }

    // The text of each row of the drawn screen.
    private static string[] Screen(IApplication app)
    {
        var driver = app.Driver!;
        var rows = new string[Height];
        for (int row = 0; row < Height; row++)
        {
            var text = new System.Text.StringBuilder();
            for (int column = 0; column < Width; column++)
            {
                text.Append(driver.Contents![row, column].Grapheme);
            }

            rows[row] = text.ToString();
        }

        return rows;
    }

    private static Attribute AttributeAt(IApplication app, int row, int column) => app.Driver!.Contents![row, column].Attribute ?? default;
}
