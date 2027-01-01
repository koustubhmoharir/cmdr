using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>The browser's split: two folder panes side by side, the focus and Tab between them, the commands of the active one, and the drawing.</summary>
public sealed class BrowserSplitTests
{
    private sealed class FakeHost : IBrowserHost
    {
        public List<string> Opened { get; } = [];
        public List<string> Info { get; } = [];
        public List<string> Errors { get; } = [];
        public bool OpenFile(string path) { Opened.Add(path); return true; }
        public bool OpenNewScratchpad(string path) { Scratchpads.Add(path); return true; }
        public List<string> Scratchpads { get; } = [];
        public bool OpenFileAt(string path, SearchQuery query, int line, int column) { OpenedAt.Add((path, query, line, column)); return true; }
        public List<(string Path, SearchQuery Query, int Line, int Column)> OpenedAt { get; } = [];
        public bool OpenWith(string path, System.Drawing.Rectangle? anchor, Action? goToTarget = null, Action? run = null) => true;
        public FileListFormats Formats { get; private set; } = FileListFormats.Default;
        public void SetFormats(FileListFormats formats) => Formats = formats;
        public string? GuardFileOperation(string operation, string path) => null;
        public void RunTerminalAction(TerminalAction action, string directory, string? file = null) { }
        public void ShowInfo(string text) => Info.Add(text);
        public void ShowError(BrowserView browser, string message, Action? closed = null) { Errors.Add(message); closed?.Invoke(); }
        public List<BrowserView> NewTabs { get; } = [];
        public void NewBrowserTab(BrowserView source) => NewTabs.Add(source);
        public void LeaveBrowser() { }
        public IReadOnlyList<PaletteCommand> CopyPathItems(string path) => [];
        public void BrowserChanged() { }

        public RecentSession RecentFiles(string folder) => new(null, folder, folder, _ => null, File.Exists, Directory.Exists, []);

        public void Renamed(string oldPath, string newPath) { }
        public List<FileJobRequest> Jobs { get; } = [];
        public Action? AfterJob { get; set; }

        // A job runs at once here, and its problems are the errors the browser shows.
        public bool StartFileJob(BrowserView browser, FileJobRequest request)
        {
            Jobs.Add(request);
            FileJobResult result = SynchronousJob.Run(request, (_, _) => null);
            Errors.AddRange(result.Errors.Select(error => error.Message));
            AfterJob?.Invoke();
            return true;
        }
    }

    private sealed record Harness(IApplication App, Window Window, BrowserView Browser, FakeHost Host, string Root)
    {
        public BrowserPane Active => Browser.Active;
        public BrowserPane Other => Browser.Other ?? throw new InvalidOperationException("The browser is not split.");
    }

    private static string NewFolder()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-split-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Touch(string path) => File.WriteAllText(path, "text\n");

    // Runs the body in a browser over a new folder, which setup fills, at a size. The browser is activated before the body starts.
    private static void Scenario(Action<string> setup, Func<Harness, IEnumerable<bool>> body, int width = 80, int height = 12)
    {
        using var homeTrash = new TestHomeTrash();
        string root = NewFolder();
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var host = new FakeHost();
            var window = new Window { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill(), BorderStyle = LineStyle.None };
            var browser = new BrowserView(app, host, root)
            {
                // A menu is modal and would stop the loop the scenario runs on, so the tests replace it.
                ShowMenu = (_, _) => { },
                ShowPalette = _ => { },
            };
            host.AfterJob = browser.Refresh;
            window.Add(browser);
            var harness = new Harness(app, window, browser, host, root);
            UiScenario.Run(app, window, () => Start(harness, body));
        }
        finally { Directory.Delete(root, true); }
    }

    private static IEnumerable<bool> Start(Harness h, Func<Harness, IEnumerable<bool>> body)
    {
        h.Browser.Activate();
        yield return true;
        foreach (bool tick in WaitForLoad(h.Browser.List, h.Root)) yield return tick;
        foreach (bool tick in body(h)) yield return tick;
    }

    private static IEnumerable<bool> WaitForLoad(FileListView list, string folder)
    {
        foreach (bool tick in UiScenario.Until(() => !list.IsLoading && list.Folder == folder, $"The folder {folder}")) yield return tick;
    }

    private static void Press(Harness h, Key key) => h.App.Keyboard.RaiseKeyDownEvent(key);

    private static string[] Names(FileListView list) => list.Entries.Select(entry => entry.Name).ToArray();

    // Moves the active list's cursor to the named entry, with the keys of the list.
    private static void CursorTo(Harness h, string name)
    {
        Assert.Contains(name, Names(h.Active.List));
        int guard = 0;
        while (h.Active.List.Current?.Name != name)
        {
            Press(h, Key.CursorDown);
            Assert.True(++guard < 100, $"The cursor reaches {name}");
        }
    }

    // The palette's commands, as the user sees them from Ctrl+P. The palette is replaced, so nothing opens.
    private static List<string> PaletteNames(Harness h)
    {
        IReadOnlyList<PaletteCommand>? shown = null;
        h.Browser.ShowPalette = commands => shown = commands;
        Press(h, CommandPalette.OpenKey);
        Assert.NotNull(shown);
        return shown!.Select(command => command.Name).ToList();
    }

    private static string Row(Harness h, int row) => UiScenario.Row(h.App, row);

    private static Cell CellAt(Harness h, int row, int column)
    {
        h.App.LayoutAndDraw();
        return h.App.Driver!.Contents![row, column];
    }

    // Opens the split with F6 and waits until the other pane has its folder.
    private static IEnumerable<bool> Split(Harness h)
    {
        Press(h, Key.F6);
        foreach (bool tick in UiScenario.Until(() => h.Browser.Other is not null, "The second pane")) yield return tick;
        foreach (bool tick in WaitForLoad(h.Other.List, h.Root)) yield return tick;
    }

    [Fact]
    public void F6_opens_a_second_pane_with_the_same_folder_cursor_sort_and_type_and_takes_the_focus()
    {
        Scenario(
            root =>
            {
                Touch(System.IO.Path.Combine(root, "a.txt"));
                Touch(System.IO.Path.Combine(root, "b.txt"));
                Touch(System.IO.Path.Combine(root, "c.md"));
                Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            },
            Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.List.Sort(FolderSortColumn.Name, ascending: false);
            CursorTo(h, "b.txt");
            h.Active.SetFileType(new FileTypeFilter("Text files", entry => entry.IsFolder || entry.Extension == ".txt"));
            foreach (bool tick in Split(h)) yield return tick;

            BrowserPane opened = h.Active;
            Assert.True(opened.List.HasFocus);
            Assert.Equal(h.Root, opened.Folder);
            Assert.Equal("b.txt", opened.List.Current?.Name);
            Assert.Equal(FolderSortColumn.Name, opened.List.SortColumn);
            Assert.False(opened.List.SortAscending);
            Assert.Equal("Text files", opened.FileType?.Name);
            Assert.DoesNotContain("c.md", Names(opened.List));
            Assert.Equal(h.Root, h.Other.Folder);
        }
    }

    [Fact]
    public void F6_again_closes_the_active_side_and_keeps_the_other_with_its_folder_and_the_focus()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;

            // The split's new pane is the active one, so the pane that was there before the split is the one kept.
            BrowserPane kept = h.Other;
            string folder = kept.Folder;
            Press(h, Key.F6);
            yield return true;

            Assert.Null(h.Browser.Other);
            Assert.Same(kept, h.Browser.Active);
            Assert.Equal(folder, h.Browser.Folder);
            Assert.True(h.Browser.List.HasFocus);
        }
    }

    [Fact]
    public void F6_twice_from_a_find_in_files_keeps_the_pane_its_results_and_its_text_and_the_focus_on_its_list()
    {
        Scenario(
            root => File.WriteAllText(System.IO.Path.Combine(root, "a.txt"), "text\n"),
            Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithAlt);
            foreach (char ch in "text") Press(h, (Key)ch);
            Press(h, Key.Enter);
            foreach (bool tick in UiScenario.Until(() => h.Browser.List.ContentQuery is not null && !h.Browser.List.IsSearchRunning && h.Browser.List.MatchCount == 1, "The content search")) yield return tick;

            // The first F6 splits, and the new pane is the active one. The second closes it and keeps the pane with the find.
            BrowserPane kept = h.Browser.Active;
            Press(h, Key.F6);
            foreach (bool tick in UiScenario.Until(() => h.Browser.Other is not null, "The second pane")) yield return tick;
            Press(h, Key.F6);
            yield return true;

            Assert.Null(h.Browser.Other);
            Assert.Same(kept, h.Browser.Active);
            Assert.Equal("text", h.Browser.List.SearchTerms);
            Assert.Equal(1, h.Browser.List.MatchCount);
            Assert.True(h.Browser.List.HasFocus);
        }
    }

    [Fact]
    public void F6_from_the_left_side_after_Tab_closes_the_left_and_the_right_fills_the_width_from_column_0()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body, width: 80, height: 12);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            BrowserPane right = h.Active;
            Press(h, Key.Tab);
            yield return true;
            BrowserPane left = h.Active;
            Assert.Equal(0, left.FrameToScreen().X);

            Press(h, Key.F6);
            yield return true;
            h.App.LayoutAndDraw();

            Assert.Null(h.Browser.Other);
            Assert.Same(right, h.Browser.Active);
            Assert.True(right.List.HasFocus);
            Assert.Equal(80, right.FrameToScreen().Width);
            Assert.Equal(0, right.FrameToScreen().X);
            Assert.All(Enumerable.Range(0, 11), row => Assert.NotEqual("│", CellAt(h, row, 40).Grapheme));
        }
    }

    [Fact]
    public void Tab_moves_the_focus_from_one_list_to_the_other_and_back()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            BrowserPane right = h.Active;
            BrowserPane left = h.Other;

            Press(h, Key.Tab);
            yield return true;
            Assert.True(left.List.HasFocus);
            Assert.Same(left, h.Active);

            Press(h, Key.Tab);
            yield return true;
            Assert.True(right.List.HasFocus);
            Assert.Same(right, h.Active);
        }
    }

    [Fact]
    public void Ctrl_F_and_Ctrl_L_act_on_the_active_pane_only()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            BrowserPane left = h.Other;
            BrowserPane right = h.Active;

            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.True(right.FindRow.Visible);
            Assert.False(left.FindRow.Visible);
            Press(h, Key.Esc);
            yield return true;

            Press(h, Key.L.WithCtrl);
            yield return true;
            Assert.True(right.PathBox.HasFocus);
            Assert.False(left.PathBox.HasFocus);
        }
    }

    [Fact]
    public void A_click_on_the_status_the_path_or_the_header_of_the_other_pane_makes_it_active()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        static IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            yield return true;
            for (int part = 0; part < 3; part++)
            {
                BrowserPane other = h.Browser.Other!;
                View target = part switch { 0 => other.StatusLabel, 1 => other.PathBox, _ => other.List };
                System.Drawing.Point point = target.ViewportToScreen(new System.Drawing.Point(0, 0));
                h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
                yield return true;
                Assert.True(h.Browser.Active == other, $"part {part}");
                Assert.True(part == 1 ? other.PathBox.HasFocus : other.List.HasFocus, $"part {part}");
            }
        }
    }

    [Fact]
    public void A_click_on_a_dialog_over_the_other_pane_leaves_the_active_pane()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        static IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F6);
            yield return true;
            BrowserPane active = h.Browser.Active;
            System.Drawing.Point point = h.Browser.Other!.List.ViewportToScreen(new System.Drawing.Point(3, 2));
            using var dialog = new Dialog { X = 0, Y = 0, Width = Dim.Fill(), Height = Dim.Fill() };
            h.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
            {
                h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
                h.App.RequestStop(dialog);
                return false;
            });
            h.App.Run(dialog);
            Assert.Same(active, h.Browser.Active);
        }
    }

    [Fact]
    public void A_click_in_the_other_pane_makes_it_active_and_focuses_its_list()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            BrowserPane left = h.Other;
            BrowserPane right = h.Active;
            h.App.LayoutAndDraw();
            System.Drawing.Rectangle frame = left.FrameToScreen();
            var point = new System.Drawing.Point(frame.X + 1, frame.Y + frame.Height / 2);

            h.App.Mouse.RaiseMouseEvent(new Terminal.Gui.Input.Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            yield return true;

            Assert.Same(left, h.Active);
            Assert.True(left.List.HasFocus);
            Assert.NotSame(right, h.Active);
        }
    }

    [Fact]
    public void Each_pane_navigates_its_own_folder()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            BrowserPane right = h.Active;
            BrowserPane left = h.Other;

            CursorTo(h, "sub");
            Press(h, Key.Enter);
            foreach (bool tick in WaitForLoad(right.List, System.IO.Path.Combine(h.Root, "sub"))) yield return tick;

            Assert.Equal(h.Root, left.Folder);
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), right.Folder);
        }
    }

    [Fact]
    public void Split_copy_confirms_with_the_other_pane_folder_and_copies_the_entry_there()
    {
        Scenario(
            root =>
            {
                Touch(System.IO.Path.Combine(root, "a.txt"));
                Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            },
            Body);

        IEnumerable<bool> Body(Harness h)
        {
            string sub = System.IO.Path.Combine(h.Root, "sub");
            foreach (bool tick in Split(h)) yield return tick;
            foreach (bool tick in OpenIn(h.Other, sub)) yield return tick;
            CursorTo(h, "a.txt");

            var asked = new List<(string Title, string Message, string[] Choices)>();
            h.Browser.Choose = (title, message, choices, chosen) => { asked.Add((title, message.Single().Value, choices)); chosen(0); };
            Press(h, Key.C.WithAlt);
            yield return true;
            Assert.Equal(new[] { ("Copy", $"Copy a.txt to {sub}?", new[] { "Copy", "_Cancel" }) }, asked);
            Assert.Equal(sub, h.Host.Jobs[0].Destination);
            Assert.True(File.Exists(System.IO.Path.Combine(sub, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
        }
    }

    [Fact]
    public void Split_move_confirms_with_the_other_pane_folder_and_moves_the_entry_there()
    {
        Scenario(
            root =>
            {
                Touch(System.IO.Path.Combine(root, "a.txt"));
                Touch(System.IO.Path.Combine(root, "b.txt"));
                Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            },
            Body);

        IEnumerable<bool> Body(Harness h)
        {
            string sub = System.IO.Path.Combine(h.Root, "sub");
            foreach (bool tick in Split(h)) yield return tick;
            foreach (bool tick in OpenIn(h.Other, sub)) yield return tick;
            CursorTo(h, "a.txt");
            Press(h, Key.Space);
            CursorTo(h, "b.txt");
            Press(h, Key.Space);

            var asked = new List<(string Title, string Message, string[] Choices)>();
            h.Browser.Choose = (title, message, choices, chosen) => { asked.Add((title, message.Single().Value, choices)); chosen(0); };
            Press(h, Key.M.WithAlt);
            yield return true;
            Assert.Equal(new[] { ("Move", $"Move 2 items to {sub}?", new[] { "Move", "_Cancel" }) }, asked);
            Assert.Equal(FileJobKind.Move, h.Host.Jobs[0].Kind);
            Assert.True(File.Exists(System.IO.Path.Combine(sub, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(sub, "b.txt")));
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.Equal(0, h.Active.List.MarkedCount);
            foreach (bool tick in UiScenario.Until(() => h.Other.List.Entries.Any(entry => entry.Name == "a.txt"), "The other pane")) yield return tick;
        }
    }

    [Fact]
    public void The_split_palette_offers_copy_and_move_to_the_other_side_and_the_hints_show_their_keys()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 80, height: 12);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            Assert.Contains("^F Find", Row(h, 11));
            Assert.Contains("Copy…", PaletteNames(h));

            foreach (bool tick in Split(h)) yield return tick;
            string hints = Row(h, 11);
            Assert.Contains("Alt+C Copy  Alt+M Move", hints);
            Assert.Equal(1, hints.Split("^F Find").Length - 1);
            Assert.Matches("^Alt\\+C Copy  Alt\\+M Move  \\^R Rename  \\^F Find +F10 Item  ⇧F10 Folder  \\^P Commands$", hints);
            Assert.Equal(80, hints.Length);

            List<string> names = PaletteNames(h);
            Assert.Contains("Copy to other side", names);
            Assert.Contains("Move to other side", names);
            Assert.DoesNotContain("Copy…", names);

            Press(h, Key.F6);
            yield return true;
            Assert.Contains("^F Find", Row(h, 11));
        }
    }

    [Fact]
    public void Resizing_keeps_whole_split_hints_and_moves_their_click_targets()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        static IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            Assert.Contains("F10 Item", Row(h, 11));

            // At 80 columns ^F fits, and a click on it opens the find.
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(36, 11) });
            yield return true;
            Assert.True(h.Active.FindRow.Visible);
            Press(h, Key.Esc);

            // The left side is dropped from its end only: first ^F, then ^R. The right side moves with the width, and its click targets with it.
            h.Browser.Width = 77;
            yield return true;
            Assert.Matches("^Alt\\+C Copy  Alt\\+M Move  \\^R Rename +F10 Item  ⇧F10 Folder  \\^P Commands$", Row(h, 11).TrimEnd());
            h.Browser.Width = 60;
            yield return true;
            Assert.Matches("^Alt\\+C Copy  Alt\\+M Move +F10 Item  ⇧F10 Folder  \\^P Commands$", Row(h, 11).TrimEnd());
            bool palette = false;
            h.Browser.ShowPalette = _ => palette = true;
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(52, 11) });
            yield return true;
            Assert.True(palette);
            h.Browser.Width = 43;
            yield return true;
            Assert.Equal("F10 Item  ⇧F10 Folder  ^P Commands", Row(h, 11).Trim());

            h.Browser.Width = Dim.Fill();
            yield return true;
            Assert.Contains("Alt+C Copy  Alt+M Move", Row(h, 11));
            Assert.Contains("F10 Item", Row(h, 11));
        }
    }

    // Opens a folder in a pane, and waits until the pane lists it.
    private static IEnumerable<bool> OpenIn(BrowserPane pane, string folder)
    {
        pane.List.Open(folder);
        foreach (bool tick in WaitForLoad(pane.List, folder)) yield return tick;
    }

    [Fact]
    public void Delete_in_the_active_pane_removes_the_file_and_refreshes_the_other_pane()
    {
        Scenario(
            root =>
            {
                Touch(System.IO.Path.Combine(root, "a.txt"));
                Touch(System.IO.Path.Combine(root, "b.txt"));
            },
            Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            foreach (bool tick in Split(h)) yield return tick;
            Press(h, Key.Tab);
            yield return true;
            CursorTo(h, "a.txt");
            Press(h, Key.Delete);
            foreach (bool tick in UiScenario.Until(() => !Names(h.Other.List).Contains("a.txt"), "The other pane's list")) yield return tick;

            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.Contains("b.txt", Names(h.Other.List));
            Assert.Empty(h.Host.Errors);
        }
    }

    [Fact]
    public void The_other_pane_moves_to_the_nearest_folder_when_its_folder_is_deleted()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            string sub = System.IO.Path.Combine(h.Root, "sub");
            foreach (bool tick in Split(h)) yield return tick;
            h.Other.List.Open(sub);
            foreach (bool tick in WaitForLoad(h.Other.List, sub)) yield return tick;

            // Tab goes to the other pane and back, so the active pane is the one that shows the parent folder.
            Press(h, Key.Tab);
            yield return true;
            Press(h, Key.Tab);
            yield return true;
            CursorTo(h, "sub");
            Press(h, Key.Delete);
            foreach (bool tick in WaitForLoad(h.Other.List, h.Root)) yield return tick;

            Assert.False(Directory.Exists(sub));
            Assert.Equal(h.Root, h.Other.Folder);
            Assert.Empty(h.Host.Errors);
        }
    }

    [Fact]
    public void Each_pane_keeps_its_folder_when_the_browser_is_left_and_shown_again()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            BrowserPane left = h.Other;
            BrowserPane right = h.Active;
            h.Browser.Deactivate();
            h.Browser.Activate();
            yield return true;

            Assert.Same(right, h.Browser.Active);
            Assert.Same(left, h.Browser.Other);
            Assert.Equal(h.Root, left.Folder);
            Assert.Equal(h.Root, right.Folder);
        }
    }

    [Fact]
    public void The_palette_offers_close_split_and_other_side_only_while_split()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Assert.Contains("Split", PaletteNames(h));
            Assert.DoesNotContain("Other side to this folder", PaletteNames(h));
            foreach (bool tick in Split(h)) yield return tick;

            List<string> names = PaletteNames(h);
            Assert.Contains("Close this side", names);
            Assert.Contains("Other side to this folder", names);
            Assert.DoesNotContain("Split", names);
        }
    }

    [Fact]
    public void A_split_at_80_columns_draws_the_divider_and_dims_the_inactive_path()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 80, height: 12);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            h.App.LayoutAndDraw();
            int divider = h.Active.FrameToScreen().X - 1;
            Assert.Equal(40, divider);
            for (int row = 0; row < 11; row++)
            {
                Assert.Equal(row == 1 ? "┼" : "│", CellAt(h, row, divider).Grapheme);
            }

            // The divider stops above the hints, which are drawn across it.
            Assert.NotEqual("│", CellAt(h, 11, divider).Grapheme);
            Assert.Contains("Alt+C Copy", Row(h, 11));
            Assert.NotEqual(CellAt(h, 0, 2).Attribute, CellAt(h, 0, divider + 2).Attribute);
        }
    }

    [Fact]
    public void A_split_at_100_columns_shows_both_folders_in_the_path_row()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 100, height: 12);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            string top = Row(h, 0);

            Assert.Equal(100, top.Length);
            Assert.Equal("│", top[50].ToString());
            // Both panes show the same one-item folder, so each status is at the right edge of its half.
            Assert.Equal(2, top.Split("1 item").Length - 1);
        }
    }

    // The header row of an unsplit browser with a few entries, at a width. The detail columns that do not fit are left out.
    private static string HeaderAt(int width)
    {
        string header = string.Empty;
        Scenario(
            root =>
            {
                File.WriteAllText(System.IO.Path.Combine(root, "notes.txt"), "x");
                File.WriteAllText(System.IO.Path.Combine(root, "download.zip"), new string('z', 2048));
            },
            Body,
            width: width,
            height: 12);

        IEnumerable<bool> Body(Harness h)
        {
            header = Row(h, 2);
            yield return true;
        }

        return header;
    }

    [Fact]
    public void The_detail_columns_show_mode_and_owner_at_120_columns()
    {
        string header = HeaderAt(120);

        Assert.Contains("Modified", header);
        Assert.Contains("Mode", header);
        Assert.Contains("Owner", header);
    }

    [Fact]
    public void The_detail_columns_leave_out_owner_at_80_columns()
    {
        string header = HeaderAt(80);

        Assert.Contains("Modified", header);
        Assert.DoesNotContain("Owner", header);
    }

    // Chooses a unit of the size menu, which the palette opens, and returns nothing: the menu is answered at once.
    private static void ChooseSize(Harness h, string name)
    {
        List<PaletteCommand>? menu = null;
        h.Browser.ShowPalette = commands => commands.Single(command => command.Name == "Size format…").Execute!();
        h.Browser.ShowMenu = (_, groups) => menu = groups.Single().ToList();
        Press(h, CommandPalette.OpenKey);
        menu!.Single(command => command.Name == name).Execute!();
    }

    [Fact]
    public void A_format_choice_changes_both_panes_and_a_pane_opened_later_shows_the_format_in_use()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 120);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            ChooseSize(h, "  KB");
            yield return true;
            Assert.Equal(1, Row(h, 2).Split("Size KB").Length - 1);

            foreach (bool tick in Split(h)) yield return tick;
            yield return true;
            Assert.Equal(2, Row(h, 2).Split("Size KB").Length - 1);

            ChooseSize(h, "  MB");
            yield return true;
            Assert.Equal(SizeFormat.Megabytes, h.Host.Formats.Size);
            Assert.Equal(2, Row(h, 2).Split("Size MB").Length - 1);
            Assert.DoesNotContain("Size KB", Row(h, 2));
        }
    }

    [Fact]
    public void The_detail_columns_leave_out_everything_but_size_at_40_columns()
    {
        string header = HeaderAt(40);

        Assert.Contains("Size", header);
        Assert.DoesNotContain("Modified", header);
        Assert.DoesNotContain("Mode", header);
    }

    [Fact]
    public void A_split_at_20_columns_draws_without_throwing()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 20, height: 12);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (bool tick in Split(h)) yield return tick;
            h.App.LayoutAndDraw();

            Assert.Equal(20, Row(h, 0).Length);
            Assert.Equal(10, Enumerable.Range(0, 11).Count(row => Row(h, row).Contains('│')));
            Assert.Contains('┼', Row(h, 1));
        }
    }
}
