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
/// The Recent files dialog through its keys: Enter opens a file and closes the dialog, a missing file shows its error and stays, Del removes a file
/// and saves the list, the path line follows the cursor, the filter rebuilds the tree, and the parts of a file are drawn in their colours. The
/// steps run on the loop while the dialog runs; a dialog the steps leave open is closed after a while, so a failing test does not hang.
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
    public void Del_removes_the_file_from_the_list_saves_it_and_moves_the_cursor_to_the_next_item()
    {
        string store = Path.Combine(Path.GetTempPath(), $"termex-recent-{Guid.NewGuid():N}.json");
        try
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
        }
        finally
        {
            File.Delete(store);
        }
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
        }, extraFile: note);

        // The directory is the folder colour even on the cursor's row; the cursor's name is a block of the name colour, and an unselected file's name is
        // the name colour with its extension in the browser's colour for the type.
        Assert.Equal(folder, noteFolder.Foreground);
        Assert.Equal(SelectionColors.OnOwnColor(name, TextStyle.Bold, dimmed: false), noteSelectedName);
        Assert.Equal(name, a2Name.Foreground);
        Assert.Equal(extension, a2Extension.Foreground);
        Assert.True(a3Name.Style.HasFlag(TextStyle.Faint));
        Assert.False(a2Name.Style.HasFlag(TextStyle.Faint));
    }

    // The dialog over the files, run while the steps run on the loop. Returns the dialog after it closed. The store is the recent list; when none is
    // given, the list is empty and nothing is saved. A file in extraFile is added to the list as the least recent one.
    private static RecentFilesDialog Run(
        RecentFiles? recent,
        Func<string, bool> exists,
        Func<string, bool> open,
        Action<IApplication, RecentFilesDialog> whileOpen,
        List<string>? errors = null,
        string? extraFile = null,
        HashSet<string>? collapsed = null)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(Width, Height);

        // Add puts a file at the front, so the least recent file is added first.
        RecentFiles list = recent ?? RecentFiles.Load(Path.Combine(Path.GetTempPath(), $"termex-empty-{Guid.NewGuid():N}.json"));
        if (recent is null)
        {
            if (extraFile is not null)
            {
                list.Add(extraFile);
            }

            foreach (string file in Files.Reverse())
            {
                list.Add(file);
            }
        }

        var dialog = new RecentFilesDialog(app, list, collapsed ?? [], Proj, Home, _ => null, exists, open, message => errors?.Add(message));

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
