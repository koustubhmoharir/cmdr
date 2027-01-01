using System.Globalization;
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

/// <summary>The browser tab alone, with a fake host: its layout, path, find, keys, commands and menus.</summary>
public sealed partial class BrowserViewTests
{
    private sealed class FakeHost : IBrowserHost
    {
        public List<string> Opened { get; } = [];
        public List<(string Path, System.Drawing.Rectangle? Anchor)> OpenedWith { get; } = [];
        public List<FileListFormats> Chosen { get; } = [];
        public FileListFormats Formats { get; set; } = FileListFormats.Default;
        public List<string> Info { get; } = [];
        public List<string> Errors { get; } = [];
        public List<(TerminalAction Action, string Directory)> Terminal { get; } = [];
        public int LeaveCount { get; set; }
        public int ChangedCount { get; set; }
        public Func<string, string, string?> Guard { get; set; } = (_, _) => null;
        public bool OpenFile(string path) { Opened.Add(path); return true; }
        public bool OpenNewScratchpad(string path) { Scratchpads.Add(path); return true; }
        public List<string> Scratchpads { get; } = [];
        public List<(string Path, SearchQuery Query, int Line, int Column)> OpenedAt { get; } = [];
        public bool OpenFileAt(string path, SearchQuery query, int line, int column) { OpenedAt.Add((path, query, line, column)); return true; }
        public Action? GoToTarget { get; private set; }
        public Action? Runner { get; private set; }
        public bool OpenWith(string path, System.Drawing.Rectangle? anchor, Action? goToTarget = null, Action? run = null)
        {
            Runner = run;
            OpenedWith.Add((path, anchor));
            GoToTarget = goToTarget;
            return true;
        }
        public void SetFormats(FileListFormats formats) { Chosen.Add(formats); Formats = formats; }
        public string? GuardFileOperation(string operation, string path) => Guard(operation, path);
        public List<string?> Run { get; } = [];
        public void RunTerminalAction(TerminalAction action, string directory, string? file = null)
        {
            Terminal.Add((action, directory));
            Run.Add(file);
        }
        public void ShowInfo(string text) => Info.Add(text);
        public void ShowError(BrowserView browser, string message, Action? closed = null) { Errors.Add(message); closed?.Invoke(); }
        public void NewBrowserTab(BrowserView source) => NewTabs.Add(source);
        public List<BrowserView> NewTabs { get; } = [];
        public void LeaveBrowser() => LeaveCount++;
        public IReadOnlyList<PaletteCommand> CopyPathItems(string path) => [new PaletteCommand($"Copy {System.IO.Path.GetFileName(path)}", () => { })];
        public void BrowserChanged() => ChangedCount++;

        // The recent files the find shows, relative to the folder it is in. A test sets Recent to the session it wants.
        public Func<string, RecentSession> Recent { get; set; } = folder => new(null, folder, folder, _ => null, File.Exists, Directory.Exists, []);
        public RecentSession RecentFiles(string folder) => Recent(folder);

        public List<(string Old, string New)> Renames { get; } = [];
        public void Renamed(string oldPath, string newPath) => Renames.Add((oldPath, newPath));
        public List<FileJobRequest> Jobs { get; } = [];
        public Action? AfterJob { get; set; }

        // A job runs at once here, and its problems are the errors the browser shows.
        public bool StartFileJob(BrowserView browser, FileJobRequest request)
        {
            Jobs.Add(request);
            FileJobResult result = SynchronousJob.Run(request, Guard);
            Errors.AddRange(result.Errors.Select(error => error.Message));
            AfterJob?.Invoke();
            return true;
        }
    }

    private sealed record Harness(IApplication App, Window Window, BrowserView Browser, FakeHost Host, string Root)
    {
        public TextField Path => Browser.PathBox;
        public TextField Find => Browser.FindField;
        public FileListView List => Browser.List;
    }

    private static string NewFolder()
    {
        string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-browser-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Touch(string path) => File.WriteAllText(path, "text\n");

    // Runs the body in a browser over a new folder, which setup fills. The browser is activated before the body starts; prepare runs first.
    private static void Scenario(Action<string> setup, Func<Harness, IEnumerable<bool>> body, int width = 80, int height = 20, Action<Harness>? prepare = null)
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
            var browser = new BrowserView(app, host, root);
            host.AfterJob = browser.Refresh;
            window.Add(browser);
            var harness = new Harness(app, window, browser, host, root);
            prepare?.Invoke(harness);
            UiScenario.Run(app, window, () => Start(harness, body));
        }
        finally { Directory.Delete(root, true); }
    }

    private static IEnumerable<bool> Start(Harness h, Func<Harness, IEnumerable<bool>> body)
    {
        h.Browser.Activate();
        yield return true;
        foreach (bool tick in UiScenario.Until(() => !h.List.IsLoading && h.List.Folder.Length > 0, "The folder")) yield return tick;
        foreach (bool tick in body(h)) yield return tick;
    }

    private static IEnumerable<bool> WaitFor(Func<bool> condition, string what)
    {
        foreach (bool tick in UiScenario.Until(condition, what)) yield return tick;
    }

    private static void Press(Harness h, Key key) => h.App.Keyboard.RaiseKeyDownEvent(key);

    private static void Type(Harness h, string text)
    {
        foreach (char c in text) h.App.Keyboard.RaiseKeyDownEvent((Key)c);
    }

    private static string Row(Harness h, int row) => UiScenario.Row(h.App, row);

    private static string[] Names(FileListView list) => list.Entries.Select(entry => entry.Name).ToArray();

    // Moves the cursor to the named entry, with the keys of the list.
    private static void CursorTo(Harness h, string name)
    {
        Assert.Contains(name, Names(h.List));
        int guard = 0;
        while (h.List.Current?.Name != name)
        {
            Press(h, Key.CursorDown);
            Assert.True(++guard < 100, $"The cursor reaches {name}");
        }
    }

    // Runs a command of the palette by its name, as the user does from Ctrl+P (the palette is replaced, so nothing opens).
    private static void RunCommand(Harness h, string name)
    {
        IReadOnlyList<PaletteCommand> commands = PaletteOf(h);
        commands.Single(command => command.Name == name).Execute!();
    }

    private static IReadOnlyList<PaletteCommand> PaletteOf(Harness h)
    {
        IReadOnlyList<PaletteCommand>? shown = null;
        h.Browser.ShowPalette = commands => shown = commands;
        Press(h, CommandPalette.OpenKey);
        return shown ?? throw new InvalidOperationException("The palette was not shown.");
    }

    // The names of the folder menu's commands (Shift+F10), in order.
    private static List<string> FolderMenuNames(Harness h)
    {
        var shown = new List<string>();
        h.Browser.ShowMenu = (_, groups) => shown.AddRange(groups.SelectMany(group => group).Select(command => command.Name));
        Press(h, Key.F10.WithShift);
        return shown;
    }

    // The names of the item menu's commands, in order, for the menus the browser showed.
    private static List<string> MenuNames(Harness h)
    {
        var shown = new List<string>();
        h.Browser.ShowMenu = (_, groups) => shown.AddRange(groups.SelectMany(group => group).Select(command => command.Name));
        Press(h, Key.F10);
        return shown;
    }

    [Fact]
    public void Layout_has_path_row_list_find_row_and_hints_rows()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Layout);

        IEnumerable<bool> Layout(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            Assert.Equal(0, h.Path.FrameToScreen().Y);
            Assert.Equal(2, h.List.FrameToScreen().Y);
            Assert.Equal(last, h.List.FrameToScreen().Bottom);
            Assert.False(h.Browser.FindRow.Visible);
            Assert.Contains("› " + System.IO.Path.GetFileName(h.Root), Row(h, 0));
            Assert.Contains("a.txt", Row(h, 3));
            Assert.DoesNotContain("Enter Open", Row(h, last));
            Assert.DoesNotContain("← Up", Row(h, last));
            Assert.Matches("^Alt\\+C Copy  Alt\\+M Move  \\^R Rename  \\^F Find +F10 Item  ⇧F10 Folder  \\^P Commands$", Row(h, last).TrimEnd());
            Assert.DoesNotContain("^Q Quit", Row(h, last));
            yield return true;
        }
    }

    [Fact]
    public void Hints_show_all_browser_actions_on_a_wide_row()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Wide, width: 120);

        IEnumerable<bool> Wide(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            Assert.StartsWith("Alt+C Copy  Alt+M Move  ^R Rename  ^F Find  ^N New  Space Mark   ", Row(h, last), StringComparison.Ordinal);
            Assert.EndsWith("F10 Item  ⇧F10 Folder  ^P Commands  Alt+T Tabs", Row(h, last).TrimEnd());
            Assert.DoesNotContain("Del Delete", Row(h, last));
            Assert.Contains(PaletteOf(h), command => command.Name == "Item menu" && command.Key == Key.F10);
            Assert.Contains(PaletteOf(h), command => command.Name == "Folder menu" && command.Key == Key.F10.WithShift);
            yield return true;
        }
    }

    [Fact]
    public void Temporary_browser_offers_promotion_and_omits_file_management()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 150,
            prepare: h => h.Browser.IsTemporary = true);

        IEnumerable<bool> Body(Harness h)
        {
            string hints = Row(h, h.App.Screen.Height - 1);
            Assert.Contains("F6 Editor", hints);
            Assert.StartsWith("F6 Editor  ^T Move to tab  ^F Find  ^N New  Space Mark   ", hints, StringComparison.Ordinal);
            Assert.DoesNotContain("Del Delete", hints);
            var commands = PaletteOf(h).Select(command => command.Name).ToArray();
            Assert.Contains("Move to tab", commands);
            Assert.Contains("New file…", commands);
            Assert.DoesNotContain("New folder…", commands);
            Assert.DoesNotContain("Rename…", commands);
            Assert.DoesNotContain("Delete", commands);
            Assert.DoesNotContain("Split", commands);
            Press(h, Key.R.WithCtrl);
            Press(h, Key.Delete);
            Press(h, Key.F6.WithShift);
            yield return true;
            Assert.Empty(h.Host.Jobs);
            Assert.Empty(h.Host.NewTabs);
            Press(h, Key.T.WithCtrl);
            yield return true;
            Assert.Same(h.Browser, Assert.Single(h.Host.NewTabs));
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(1, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void Path_row_shows_the_folder_and_status_counts_items_and_marks()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.md"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Assert.Equal(h.Root, h.Path.Text);
            Assert.Contains("3 items", Row(h, 0));
            Press(h, Key.Space);
            yield return true;
            Assert.Contains("3 items, 1 marked", Row(h, 0));
            Assert.Equal("3 items, 1 marked", h.Browser.StatusLabel.Text);
        }
    }

    [Fact]
    public void Location_row_uses_terminal_background_when_browsing_and_editing()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 110);

        static IEnumerable<bool> Body(Harness h)
        {
            void CheckBackgrounds()
            {
                string row = Row(h, 0);
                Assert.Contains(h.Path.HasFocus ? h.Root : "› " + System.IO.Path.GetFileName(h.Root), row);
                Assert.Contains("1 item", row);

                var cells = h.App.Driver!.Contents!;
                for (int x = 0; x < h.Browser.Viewport.Width; x++)
                {
                    Assert.Equal(Color.None, cells[0, x].Attribute!.Value.Background);
                }

                if (!h.Path.HasFocus) Assert.Equal(AppLook.HeaderBackground, cells[2, 0].Attribute!.Value.Background);
            }

            CheckBackgrounds();
            Press(h, Key.L.WithCtrl);
            // Collapse the selection away from the end, where completion can highlight a suggested separator.
            Press(h, Key.Home);
            yield return true;
            Assert.True(h.Path.HasFocus);
            Assert.True(string.IsNullOrEmpty(h.Path.SelectedText));
            CheckBackgrounds();
        }
    }

    [Fact]
    public void File_types_filter_the_list_and_the_status_names_the_type()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.md"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
            Touch(System.IO.Path.Combine(root, "c.adoc"));
            Touch(System.IO.Path.Combine(root, "d.ASCIIDOC"));
            Touch(System.IO.Path.Combine(root, "e.asc"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body, height: 24);

        IEnumerable<bool> Body(Harness h)
        {
            PickFileType(h, "  .md");
            yield return true;
            Assert.Equal(new[] { "sub", "a.md" }, Names(h.List));
            Assert.Equal("2 items, .md", h.Browser.StatusLabel.Text);

            PickFileType(h, "  Text");
            yield return true;
            Assert.Equal(new[] { "sub", "a.md", "b.txt", "c.adoc", "d.ASCIIDOC", "e.asc" }, Names(h.List));
            Assert.Equal("6 items, Text", h.Browser.StatusLabel.Text);

            // Every file type, and the folders are always shown.
            PickFileType(h, "  All files");
            yield return true;
            Assert.Equal(new[] { "sub", "a.md", "b.txt", "c.adoc", "d.ASCIIDOC", "e.asc" }, Names(h.List));
            Assert.Equal("6 items", h.Browser.StatusLabel.Text);
        }
    }

    // Runs File types… and picks the type from the menu it shows.
    private static void PickFileType(Harness h, string name)
    {
        IReadOnlyList<PaletteCommand>? types = null;
        h.Browser.ShowMenu = (_, groups) => types = [.. groups.SelectMany(group => group)];
        RunCommand(h, "File types…");
        Assert.Single(types!, command => command.Name.StartsWith('●'));
        types!.Single(command => command.Name == name).Execute!();
    }

    [Fact]
    public void Entries_inside_a_marked_folder_are_left_to_the_folder_but_those_below_a_marked_link_are_not()
    {
        string root = System.IO.Path.GetTempPath();
        FolderEntry Entry(string path, bool folder, bool link = false) =>
            new(System.IO.Path.GetFileName(path), System.IO.Path.Combine(root, path), folder, link, null, null);
        FolderEntry[] entries =
        [
            Entry("docs", true), Entry(System.IO.Path.Combine("docs", "a.md"), false), Entry("docs2", true),
            Entry("link", true, link: true), Entry(System.IO.Path.Combine("link", "b.md"), false),
        ];

        Assert.Equal(["docs", "docs2", "link", "b.md"], BrowserView.Outermost(entries).Select(entry => entry.Name));
    }

    [Fact]
    public void The_hints_fit_in_80_columns()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        static IEnumerable<bool> Body(Harness h)
        {
            Assert.Matches(@"^Alt\+C Copy  Alt\+M Move  \^R Rename  \^F Find +F10 Item  ⇧F10 Folder  \^P Commands$",
                Row(h, h.App.Screen.Height - 1).TrimEnd());
            yield return true;
        }
    }

    [Fact]
    public void Narrow_terminal_draws_without_throwing()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 40, height: 10);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            yield return true;
            Row(h, 0);
            Row(h, 8);
            Row(h, 9);
            Assert.Contains("Find: ", Row(h, 2));
        }
    }

    [Fact]
    public void Ctrl_L_focuses_the_path_with_all_its_text_selected()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.L.WithCtrl);
            yield return true;
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root, h.Path.SelectedText);
        }
    }

    [Fact]
    public void Alt_D_completion_can_be_chosen_with_tab_or_mouse_and_escape_restores_folder()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "alpine"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D.WithAlt);
            yield return true;
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root, h.Path.SelectedText);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible && h.Browser.Active.PathPopup.Rows.Length >= 2, "The path completions")) yield return tick;
            Assert.Equal(-1, h.Browser.Active.PathPopup.Selected);
            Assert.Contains("│alpha" + System.IO.Path.DirectorySeparatorChar, Row(h, 1));
            Assert.Contains("al ─", Row(h, 0));
            Assert.Contains("─┐", Row(h, 0));
            Assert.Contains("└", Row(h, 3));
            Press(h, Key.CursorDown);
            Assert.Equal(0, h.Browser.Active.PathPopup.Selected);
            Press(h, Key.CursorDown);
            Press(h, Key.Tab);
            yield return true;
            Assert.Equal("." + System.IO.Path.DirectorySeparatorChar + "alpine" + System.IO.Path.DirectorySeparatorChar, h.Path.Text);
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(h.Root, h.Path.Text);
            Assert.True(h.List.HasFocus);

            Press(h, Key.D.WithAlt);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
            foreach (bool tick in WaitFor(() => h.Browser.Active.PathPopup.Visible && h.Browser.Active.PathPopup.Rows.Length >= 2, "The path completions")) yield return tick;
            var popup = h.Browser.Active.PathPopup;
            var point = popup.ViewportToScreen(new System.Drawing.Point(2, 1));
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            yield return true;
            Assert.Equal("." + System.IO.Path.DirectorySeparatorChar + "alpine" + System.IO.Path.DirectorySeparatorChar, h.Path.Text);
            Assert.True(h.Path.HasFocus);
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(h.Root, h.Path.Text);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Enter_accepts_an_explicit_completion_then_opens_that_folder_even_with_children_listed()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "alpine", "child"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D.WithAlt);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
            var popup = h.Browser.Active.PathPopup;
            foreach (bool tick in WaitFor(() => popup.Rows.Length == 2, "Two matches")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.CursorDown);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.Folder == System.IO.Path.Combine(h.Root, "alpine"), "The completed folder")) yield return tick;
            Assert.False(popup.Visible);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Tab_lists_children_without_selecting_one_and_enter_opens_the_completed_folder()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "alpha", "child")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.D.WithAlt);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "al");
            var popup = h.Browser.Active.PathPopup;
            foreach (bool tick in WaitFor(() => popup.Visible, "The parent folder")) yield return tick;
            Assert.Equal(-1, popup.Selected);
            Press(h, Key.Tab);
            foreach (bool tick in WaitFor(() => popup.Visible && popup.Rows[0].Text.StartsWith("child", StringComparison.Ordinal), "The child folder")) yield return tick;
            Assert.Equal(-1, popup.Selected);
            Assert.Equal("." + System.IO.Path.DirectorySeparatorChar + "alpha" + System.IO.Path.DirectorySeparatorChar, h.Path.Text);
            Assert.True(h.Path.HasFocus);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.Folder == System.IO.Path.Combine(h.Root, "alpha"), "The completed folder")) yield return tick;
            Assert.False(popup.Visible);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Clicking_blank_path_margins_focuses_and_selects_the_path()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 120);

        IEnumerable<bool> Body(Harness h)
        {
            foreach (int x in new[] { 0, h.Browser.StatusLabel.Frame.Left - 1 })
            {
                h.List.SetFocus();
                yield return true;
                var point = h.Path.ViewportToScreen(new System.Drawing.Point(x, 0));
                h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
                yield return true;
                Assert.True(h.Path.HasFocus);
                Assert.Equal(h.Root, h.Path.SelectedText);
            }
        }
    }

    [Fact]
    public void Clicking_an_ancestor_in_the_path_navigates_there()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "a", "b")), Body, width: 120);

        IEnumerable<bool> Body(Harness h)
        {
            string ancestor = System.IO.Path.Combine(h.Root, "a");
            h.Path.SetFocus();
            h.Path.Text = System.IO.Path.Combine(ancestor, "b");
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.Folder == System.IO.Path.Combine(ancestor, "b") && !h.List.IsLoading, "The nested folder")) yield return tick;
            int column = Row(h, 0).IndexOf("a › b", StringComparison.Ordinal);
            Assert.True(column >= 0);
            var point = h.Path.ViewportToScreen(new System.Drawing.Point(column, 0));
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = point });
            foreach (bool tick in WaitFor(() => h.List.Folder == ancestor && !h.List.IsLoading, "The ancestor folder")) yield return tick;
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Typing_in_the_path_does_not_navigate()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            Type(h, System.IO.Path.DirectorySeparatorChar + "sub");
            yield return true;
            Assert.Equal(h.Root, h.List.Folder);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void Enter_on_a_typed_folder_shows_it_and_focuses_the_list()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = "sub";
            Press(h, Key.Enter);
            yield return true;
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), h.List.Folder);
            Assert.True(h.List.HasFocus);
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), h.Path.Text);
            Assert.Empty(h.Host.Opened);
        }
    }

    [Fact]
    public void Enter_on_a_typed_file_opens_it_in_the_host()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "note.md")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = System.IO.Path.Combine(h.Root, "note.md");
            Press(h, Key.Enter);
            yield return true;
            Assert.Equal(new[] { System.IO.Path.Combine(h.Root, "note.md") }, h.Host.Opened);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Enter_on_a_missing_path_reports_it_and_keeps_the_text()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = "nope";
            Press(h, Key.Enter);
            yield return true;
            Assert.Equal(new[] { "nope does not exist." }, h.Host.Info);
            Assert.Equal("nope", h.Path.Text);
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Enter_on_an_invalid_path_does_not_throw()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = "bad\0name";
            Press(h, Key.Enter);
            yield return true;
            Assert.Single(h.Host.Info);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Escape_in_the_path_restores_the_folder_and_focuses_the_list()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = "typed";
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(h.Root, h.Path.Text);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Escape_dismisses_child_suggestions_before_leaving_the_path()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "subfolder", "child")), Body);

        static IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.L.WithCtrl);
            Type(h, "." + System.IO.Path.DirectorySeparatorChar + "subf");
            var popup = h.Browser.Active.PathPopup;
            foreach (bool tick in WaitFor(() => popup.Visible, "The folder")) yield return tick;
            Press(h, Key.Tab);
            foreach (bool tick in WaitFor(() => popup.Visible && popup.Rows[0].Text.StartsWith("child", StringComparison.Ordinal), "The child folder")) yield return tick;
            Press(h, Key.CursorDown);
            Press(h, Key.Esc);
            yield return true;
            Assert.False(popup.Visible);
            Assert.True(h.Path.HasFocus);
            Assert.Equal("." + System.IO.Path.DirectorySeparatorChar + "subfolder" + System.IO.Path.DirectorySeparatorChar, h.Path.Text);
            Press(h, Key.Esc);
            Assert.True(h.List.HasFocus);
            Assert.Equal(h.Root, h.Path.Text);
        }
    }

    [Fact]
    public void Tab_in_an_edited_path_opens_the_typed_folder_and_focuses_the_list()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = "sub";
            Press(h, Key.Tab);
            yield return true;
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), h.List.Folder);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Tab_in_an_edited_path_to_a_missing_folder_reports_it_and_keeps_the_text()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = "nope";
            Press(h, Key.Tab);
            yield return true;
            Assert.Equal(new[] { "nope does not exist." }, h.Host.Info);
            Assert.Equal("nope", h.Path.Text);
            Assert.True(h.Path.HasFocus);
            Assert.Equal(h.Root, h.List.Folder);
        }
    }

    [Fact]
    public void Tab_accepts_a_completion_in_the_path()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Path.Text = string.Empty;
            Type(h, h.Root + System.IO.Path.DirectorySeparatorChar + "su");
            yield return true;
            Press(h, Key.Tab);
            yield return true;
            Assert.Equal(h.Root + System.IO.Path.DirectorySeparatorChar + "sub" + System.IO.Path.DirectorySeparatorChar, h.Path.Text);
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void Ctrl_F_shows_the_find_row_and_the_search_filters_the_list()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "alpha.txt"));
            Touch(System.IO.Path.Combine(root, "beta.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            yield return true;
            Assert.True(h.Browser.FindRow.Visible);
            Assert.True(h.Find.HasFocus);
            Assert.Contains("Find: ", Row(h, 2));
            Assert.Equal(3, h.List.FrameToScreen().Y);
            Type(h, "alp");
            foreach (bool tick in WaitFor(() => h.List.FoundEntries.Count == 1, "The search")) yield return tick;
            // The "Found in" header is the owner's row of the find, so the results are the files below it.
            Assert.Equal(["alpha.txt"], h.List.FoundEntries.Select(entry => entry.Name));
            Assert.Contains("1 found", Row(h, 0));
        }
    }

    [Theory]
    [InlineData(nameof(Key.Enter))]
    [InlineData(nameof(Key.CursorDown))]
    [InlineData(nameof(Key.Tab))]
    public void Enter_down_and_tab_in_the_find_field_move_the_focus_to_the_list(string keyName)
    {
        Key key = keyName switch { nameof(Key.CursorDown) => Key.CursorDown, nameof(Key.Tab) => Key.Tab, _ => Key.Enter };
        Scenario(root => Touch(System.IO.Path.Combine(root, "alpha.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "a");
            yield return true;
            Press(h, key);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.True(h.Browser.FindRow.Visible);
        }
    }

    [Fact]
    public void Find_field_up_stays_in_field_and_down_keeps_current_row()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "alpha.txt"));
            Touch(System.IO.Path.Combine(root, "beta.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "a");
            foreach (bool tick in WaitFor(() => h.List.FoundEntries.Count == 2, "The search")) yield return tick;
            var current = h.List.Current?.FullPath;
            Press(h, Key.CursorUp);
            yield return true;
            Assert.True(h.Browser.FindField.HasFocus);
            Press(h, Key.CursorDown);
            yield return true;
            Assert.True(h.List.HasFocus);
            Assert.Equal(current, h.List.Current?.FullPath);
        }
    }

    [Fact]
    public void Escape_in_the_find_field_clears_its_text_and_a_second_Escape_closes_the_row_and_focuses_the_list()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "alpha.txt"));
            Touch(System.IO.Path.Combine(root, "beta.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "alp");
            foreach (bool tick in WaitFor(() => h.List.FoundEntries.Count == 1, "The search")) yield return tick;
            Press(h, Key.Esc);
            yield return true;

            // The first Esc clears the text, and the find stays open with its field focused.
            Assert.True(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Find.Text);
            Assert.True(h.Find.HasFocus);

            Press(h, Key.Esc);
            yield return true;
            Assert.False(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Find.Text);
            Assert.False(h.List.IsSearching);
            Assert.Equal(2, h.List.Entries.Count);
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Escape_in_the_list_clears_the_text_of_a_find_that_is_kept_after_a_file_is_opened()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "alpha.txt"));
            Touch(System.IO.Path.Combine(root, "beta.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "alp");
            foreach (bool tick in WaitFor(() => h.List.FoundEntries.Count == 1, "The search")) yield return tick;
            Press(h, Key.Enter);
            yield return true;

            // Enter opened the file and the find stays, since it has text. Esc in the list clears the text, and a second Esc closes the find.
            Assert.True(h.List.HasFocus);
            Assert.True(h.Browser.FindRow.Visible);
            Press(h, Key.Esc);
            yield return true;
            Assert.True(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Find.Text);

            Press(h, Key.Esc);
            yield return true;
            Assert.False(h.Browser.FindRow.Visible);
            Assert.False(h.List.IsSearching);
            Assert.Equal(0, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void Enter_on_a_folder_result_narrows_the_find_to_it_and_keeps_its_text()
    {
        Scenario(root => { Directory.CreateDirectory(System.IO.Path.Combine(root, "inner")); Touch(System.IO.Path.Combine(root, "inner", "x.txt")); }
            , Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "inn");

            // The file below the folder does not match: only its own name is matched, and "x.txt" has no "inn". So the folder is the one result.
            foreach (bool tick in WaitFor(() => h.List.FoundEntries.Count == 1, "The search")) yield return tick;
            Assert.Equal("inner", h.List.FoundEntries[0].Name);
            Press(h, Key.Enter);
            yield return true;
            Assert.True(h.List.HasFocus);
            Press(h, Key.Enter);
            foreach (bool tick in WaitFor(() => h.List.SearchScope == System.IO.Path.Combine(h.Root, "inner") && !h.List.IsSearchRunning, "The narrowed search")) yield return tick;
            Assert.True(h.Browser.FindRow.Visible);
            Assert.Equal("inn", h.Find.Text);
            Assert.True(h.List.IsSearching);
            Assert.Equal(h.Root, h.List.Folder);
            Assert.Equal(h.Root, h.Path.Text);
        }
    }

    [Fact]
    public void Emptying_the_find_text_keeps_the_row_open()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "alpha.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.F.WithCtrl);
            Type(h, "a");
            foreach (bool tick in WaitFor(() => h.List.IsSearching, "The search")) yield return tick;
            Press(h, Key.Backspace);
            yield return true;

            // An empty find is still a find: its header and the owner's rows are shown, and only Esc ends it.
            Assert.True(h.List.IsSearching);
            Assert.Equal(string.Empty, h.List.SearchTerms);
            Assert.True(h.Browser.FindRow.Visible);
            Assert.Equal(string.Empty, h.Find.Text);
            Assert.True(h.Find.HasFocus);
        }
    }

    [Fact]
    public void Tab_and_shift_tab_cycle_the_path_and_the_list_and_the_find_field_when_shown()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            Press(h, Key.Tab);
            yield return true;
            Assert.True(h.List.HasFocus);
            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.True(h.Path.HasFocus);
            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.True(h.List.HasFocus);
            Press(h, Key.F.WithCtrl);
            Press(h, Key.Tab.WithShift);
            yield return true;
            Assert.True(h.List.HasFocus);
        }
    }

    [Fact]
    public void Typing_jumps_and_highlights_and_Escape_clears_the_prefix_before_the_marks_and_the_browser()
    {
        Scenario(
            root =>
            {
                foreach (string name in new[] { "alpha.txt", "apple.txt", "banana.txt" }) Touch(System.IO.Path.Combine(root, name));
            },
            Body,
            prepare: h => h.Browser.IsTemporary = true);

        // The colour of the character of a name on the screen.
        static Color Colour(Harness h, string name, int at)
        {
            int row = Enumerable.Range(0, h.App.Screen.Height).First(y => Row(h, y).Contains(name, StringComparison.Ordinal) && y > h.Path.FrameToScreen().Y);
            return h.App.Driver!.Contents![row, Row(h, row).IndexOf(name, StringComparison.Ordinal) + at].Attribute!.Value.Foreground;
        }

        // The first two characters of apple are highlighted, and the third is not.
        static bool Highlighted(Harness h, int typed) =>
            Enumerable.Range(0, typed).All(at => Colour(h, "apple.txt", at) == Colour(h, "apple.txt", 0))
            && Colour(h, "apple.txt", 0) != Colour(h, "apple.txt", typed);

        static IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.Space);
            yield return true;
            Press(h, Key.A);
            for (int i = 0; i < 40; i++) yield return true;
            Press(h, Key.P);
            foreach (bool tick in WaitFor(() => h.List.Current?.Name == "apple.txt" && Highlighted(h, 2), "The highlight")) yield return tick;

            Press(h, Key.Backspace);
            foreach (bool tick in WaitFor(() => h.List.Current?.Name == "alpha.txt" && Highlighted(h, 1), "The shorter prefix")) yield return tick;
            Assert.Equal(h.Root, h.List.Folder);

            Press(h, Key.Esc);
            foreach (bool tick in WaitFor(() => Colour(h, "apple.txt", 0) == Colour(h, "apple.txt", 2), "No highlight")) yield return tick;
            Assert.Equal(1, h.List.MarkedCount);
            Assert.Equal(0, h.Host.LeaveCount);

            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(0, h.List.MarkedCount);
            Assert.Equal(0, h.Host.LeaveCount);
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(1, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void Escape_clears_marks_and_then_stays_in_the_permanent_browser()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.Space);
            yield return true;
            Assert.Equal(1, h.List.MarkedCount);
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(0, h.List.MarkedCount);
            Assert.Equal(0, h.Host.LeaveCount);
            Press(h, Key.Esc);
            yield return true;
            Assert.Equal(0, h.Host.LeaveCount);
        }
    }

    [Fact]
    public void F5_reads_the_folder_again_and_keeps_the_cursor()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "b.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            Touch(System.IO.Path.Combine(h.Root, "a.txt"));
            Touch(System.IO.Path.Combine(h.Root, "c.txt"));
            Press(h, Key.F5);
            foreach (bool tick in WaitFor(() => h.List.Entries.Count == 3, "The new listing")) yield return tick;
            Assert.Equal(["a.txt", "b.txt", "c.txt"], Names(h.List));
            CursorTo(h, "b.txt");
            Touch(System.IO.Path.Combine(h.Root, "d.txt"));
            h.Browser.Activate();
            foreach (bool tick in WaitFor(() => h.List.Entries.Count == 4, "The activation")) yield return tick;
            Assert.Equal("b.txt", h.List.Current?.Name);
        }
    }

    [Fact]
    public void Deactivate_remembers_the_focus_and_activate_gives_it_back()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Path.SetFocus();
            h.Browser.Deactivate();
            h.Path.Text = "elsewhere";
            h.List.SetFocus();
            h.Browser.Activate();
            yield return true;
            Assert.True(h.Path.HasFocus);
        }
    }

    [Fact]
    public void Start_at_a_file_before_the_first_activation_lists_its_folder_with_the_file_selected()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body, prepare: h => h.Browser.StartAt(System.IO.Path.Combine(h.Root, "b.txt")));

        IEnumerable<bool> Body(Harness h)
        {
            Assert.Equal("b.txt", h.List.Current?.Name);
            Assert.Equal(h.Root, h.List.Folder);
            yield return true;
        }
    }

    [Fact]
    public void Reveal_selects_the_file_in_its_folder()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Reveal(System.IO.Path.Combine(h.Root, "b.txt"));
            yield return true;
            Assert.Equal("b.txt", h.List.Current?.Name);
        }
    }

    [Fact]
    public void Folder_changes_are_reported_to_the_host_and_the_path_follows_them()
    {
        Scenario(root => Directory.CreateDirectory(System.IO.Path.Combine(root, "sub")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            int before = h.Host.ChangedCount;
            Press(h, Key.Enter);
            yield return true;
            h.List.Open(System.IO.Path.Combine(h.Root, "sub"));
            yield return true;
            Assert.True(h.Host.ChangedCount > before);
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), h.Browser.Folder);
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), h.Path.Text);
        }
    }

    // The buttons of the New prompt: File is index 0 and Folder is index 1.
    private const int FileChoice = 0;
    private const int FolderChoice = 1;

    [Fact]
    public void Ctrl_N_asks_with_File_as_the_default_and_creates_and_selects_the_file()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<(string Text, int Default)>();
            h.Browser.AskPath = (_, _, _, initial, done) => { asked.Add((initial.Text, initial.Button)); done(new BrowserPathDialog.Answer("note.md", FileChoice)); };
            Press(h, Key.N.WithCtrl);
            yield return true;
            Assert.Equal(new[] { (string.Empty, FileChoice) }, asked);
            Assert.Equal("note.md", h.List.Current?.Name);
            Assert.Empty(h.Host.Opened);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "note.md")));
            Assert.Empty(h.Host.Errors);
            Press(h, Key.Enter);
            yield return true;
            Assert.Equal(new[] { System.IO.Path.Combine(h.Root, "note.md") }, h.Host.Opened);
        }
    }

    [Fact]
    public void Ctrl_Shift_N_asks_with_Folder_as_the_default_and_creates_the_folder_and_selects_it()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<int>();
            h.Browser.AskPath = (_, _, _, initial, done) => { asked.Add(initial.Button); done(new BrowserPathDialog.Answer("newdir", FolderChoice)); };
            Press(h, Key.N.WithCtrl.WithShift);
            yield return true;
            Assert.Equal(new[] { FolderChoice }, asked);
            Assert.True(Directory.Exists(System.IO.Path.Combine(h.Root, "newdir")));
            Assert.Equal("newdir", h.List.Current?.Name);
        }
    }

    [Fact]
    public void A_refused_folder_name_is_reported_and_asked_again_with_the_text_typed_and_the_kind_chosen()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var answers = new Queue<BrowserPathDialog.Answer?>([new BrowserPathDialog.Answer("a/b", FolderChoice), new BrowserPathDialog.Answer("ok", FolderChoice)]);
            var asked = new List<(string Text, int Default)>();
            h.Browser.AskPath = (_, _, _, initial, done) => { asked.Add((initial.Text, initial.Button)); done(answers.Dequeue()); };
            Press(h, Key.N.WithCtrl.WithShift);
            yield return true;
            Assert.Equal(new[] { (string.Empty, FolderChoice), ("a/b", FolderChoice) }, asked);
            Assert.Single(h.Host.Errors);
            Assert.True(Directory.Exists(System.IO.Path.Combine(h.Root, "ok")));
        }
    }

    [Fact]
    public void A_refused_file_name_is_reported_and_asked_again_with_the_text_typed_and_the_file_default()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var answers = new Queue<BrowserPathDialog.Answer?>([new BrowserPathDialog.Answer("a.txt", FileChoice), new BrowserPathDialog.Answer("note.md", FileChoice)]);
            var asked = new List<(string Text, int Default)>();
            h.Browser.AskPath = (_, _, _, initial, done) => { asked.Add((initial.Text, initial.Button)); done(answers.Dequeue()); };
            Press(h, Key.N.WithCtrl);
            yield return true;
            Assert.Equal(new[] { (string.Empty, FileChoice), ("a.txt", FileChoice) }, asked);
            Assert.Single(h.Host.Errors);
            Assert.Equal("note.md", h.List.Current?.Name);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "note.md")));
        }
    }

    [Fact]
    public void New_file_from_the_menu_creates_and_selects_the_file()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<int>();
            h.Browser.AskPath = (_, _, _, initial, done) => { asked.Add(initial.Button); done(new BrowserPathDialog.Answer("note.md", FileChoice)); };
            RunCommand(h, "New file…");
            yield return true;
            Assert.Equal(new[] { FileChoice }, asked);
            Assert.Equal("note.md", h.List.Current?.Name);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "note.md")));
        }
    }

    [Fact]
    public void New_scratchpad_from_the_menu_adds_adoc_to_a_name_without_an_extension_and_refuses_an_existing_name()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "taken.adoc")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var names = new Queue<string>(["taken", "plan"]);
            var errors = new List<string>();
            h.Browser.AskName = (_, _, done) => done(names.Dequeue());
            RunCommand(h, "New scratchpad…");
            yield return true;

            // The refusal is shown, and the name is asked for again once it is dismissed, here at once.
            Assert.Contains("already exists", Assert.Single(h.Host.Errors));
            Assert.Equal(new[] { System.IO.Path.Combine(h.Root, "plan.adoc") }, h.Host.Scratchpads);
        }
    }

    [Fact]
    public void New_folder_from_the_menu_asks_with_Folder_as_the_default_and_creates_the_folder()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<int>();
            h.Browser.AskPath = (_, _, _, initial, done) => { asked.Add(initial.Button); done(new BrowserPathDialog.Answer("newdir", FolderChoice)); };
            RunCommand(h, "New folder…");
            yield return true;
            Assert.Equal(new[] { FolderChoice }, asked);
            Assert.True(Directory.Exists(System.IO.Path.Combine(h.Root, "newdir")));
        }
    }

    [Fact]
    public void Rename_asks_with_the_old_name_and_selects_the_new_one()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            CursorTo(h, "b.txt");
            string? asked = null;
            h.Browser.AskName = (_, initial, done) => { asked = initial; done("renamed.txt"); };
            Press(h, Key.F2);
            yield return true;
            Assert.Equal("b.txt", asked);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "renamed.txt")));
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "b.txt")));
            Assert.Equal("renamed.txt", h.List.Current?.Name);
        }
    }

    [Fact]
    public void A_refused_rename_by_the_guard_shows_its_message_without_asking()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Host.Guard = (_, path) => $"Cannot rename: {path} is open.";
            bool asked = false;
            h.Browser.AskName = (_, _, done) => { asked = true; done("x.txt"); };
            Press(h, Key.R.WithCtrl);
            yield return true;
            Assert.False(asked);
            Assert.Single(h.Host.Errors);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
        }
    }

    [Fact]
    public void A_cancelled_rename_leaves_the_file()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.AskName = (_, _, done) => done(null);
            Press(h, Key.F2);
            yield return true;
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.Empty(h.Host.Errors);
        }
    }

    [Fact]
    public void Delete_declined_in_the_confirmation_leaves_the_files()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt"))
            , Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Choose = (_, _, choices, chosen) => { Assert.Equal([$"Move to _{TrashBin.Name}", "Delete _permanently", "_Cancel"], choices); chosen(2); };
            Press(h, Key.Delete);
            yield return true;
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void Delete_removes_the_marked_entries_and_not_the_unmarked_cursor_row()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
            Touch(System.IO.Path.Combine(root, "c.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            yield return true;
            Assert.Equal("c.txt", h.List.Current?.Name);
            Press(h, Key.Delete);
            foreach (bool tick in WaitFor(() => h.List.Entries.Count == 1, "The listing")) yield return tick;
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "b.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "c.txt")));
        }
    }

    [Fact]
    public void A_guard_refusal_of_one_entry_refuses_the_whole_delete()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Host.Guard = (_, path) => path.EndsWith("b.txt") ? "Cannot delete: b.txt is open." : null;
            bool asked = false;
            h.Browser.Choose = (_, _, _, chosen) => { asked = true; chosen(0); };
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.Delete);
            yield return true;
            Assert.False(asked);
            Assert.Single(h.Host.Errors);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "b.txt")));
        }
    }

    [Fact]
    public void A_delete_that_fails_is_reported_and_the_other_entries_are_still_deleted()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            // The file goes away after the confirmation, so its deletion fails and the next entry is not touched.
            h.Browser.Choose = (_, _, choices, chosen) => { File.Delete(System.IO.Path.Combine(h.Root, "a.txt")); chosen(DeleteChoice.Permanently(choices)); };
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.Delete);
            yield return true;

            // The job reports the item it could not delete, and goes on with the rest.
            Assert.Single(h.Host.Errors);
            Assert.Contains("a.txt", h.Host.Errors[0]);
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "b.txt")));
        }
    }

    [Fact]
    public void The_delete_question_names_a_file_a_folder_a_link_and_several_entries()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "termex-question");
        var file = new FolderEntry("a.txt", System.IO.Path.Combine(folder, "a.txt"), false, false, 1, null);
        var directory = new FolderEntry("docs", System.IO.Path.Combine(folder, "docs"), true, false, null, null);
        var link = new FolderEntry("link", System.IO.Path.Combine(folder, "link"), false, true, null, null);
        Assert.Equal(new DialogField("File", "a.txt", FieldKind.File), BrowserView.DeleteQuestion([file])[0]);
        var folderFields = BrowserView.DeleteQuestion([directory]);
        Assert.Equal(FieldKind.Folder, folderFields[0].Kind);
        Assert.Contains(folderFields, f => f.Kind == FieldKind.Warning && f.Value.Contains("contents"));
        var linkFields = BrowserView.DeleteQuestion([link]);
        Assert.Equal("Link", linkFields[0].Label);
        Assert.Contains(linkFields, f => f.Value.Contains("target intact"));
        var several = BrowserView.DeleteQuestion([file, directory, link, file]);
        Assert.Equal("4 items", several[0].Value);
        Assert.Equal(["a.txt", "docs", "link", "and 1 more"], several.Skip(1).Take(4).Select(f => f.Value));
        Assert.Contains(several, f => f.Kind == FieldKind.Warning && f.Value.Contains("Permanent deletion"));
    }

    [Fact]
    public void Del_offers_the_trash_first_and_Shift_Del_offers_the_permanent_delete_first()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var offered = new List<string[]>();
            h.Browser.Choose = (_, _, choices, chosen) => { offered.Add(choices); chosen(choices.Length - 1); };
            Press(h, Key.Delete);
            Press(h, Key.Delete.WithShift);
            yield return true;
            Assert.Equal(
                new[]
                {
                    new[] { $"Move to _{TrashBin.Name}", "Delete _permanently", "_Cancel" },
                    new[] { "Delete _permanently", $"Move to _{TrashBin.Name}", "_Cancel" },
                },
                offered);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.Empty(h.Host.Jobs);
        }
    }

    [Fact]
    public void Choosing_the_trash_moves_the_file_into_the_home_trash_and_the_listing_lets_it_go()
    {
        // The home trash hook is the freedesktop.org Trash; on Windows the file would go to the real Recycle Bin.
        if (!OperatingSystem.IsLinux()) return;
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            string trash = TrashBin.HomeTrashOverride.Value!;
            h.Browser.Choose = (_, _, choices, chosen) => chosen(Array.IndexOf(choices, $"Move to _{TrashBin.Name}"));
            Press(h, Key.Delete);
            foreach (bool tick in WaitFor(() => !h.List.Entries.Any(entry => entry.Name == "a.txt"), "The listing")) yield return tick;
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(trash, "files", "a.txt")));
        }
    }

    [Fact]
    public void Choosing_the_permanent_delete_with_Shift_Del_removes_the_file_and_puts_nothing_in_the_trash()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            string files = System.IO.Path.Combine(TrashBin.HomeTrashOverride.Value!, "files");
            h.Browser.Choose = (_, _, choices, chosen) => chosen(DeleteChoice.Permanently(choices));
            Press(h, Key.Delete.WithShift);
            foreach (bool tick in WaitFor(() => !File.Exists(System.IO.Path.Combine(h.Root, "a.txt")), "The deletion")) yield return tick;
            Assert.True(!Directory.Exists(files) || Directory.GetFileSystemEntries(files).Length == 0);
        }
    }

    [Fact]
    public void The_question_names_an_item_that_cannot_go_to_the_trash_and_still_offers_the_trash()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.TrashUnavailable = path => path.EndsWith("b.txt") ? "its file system has no Trash you can write to" : null;
            IReadOnlyList<DialogField>? message = null;
            var offered = new List<string[]>();
            h.Browser.Choose = (_, text, choices, chosen) => { message = text; offered.Add(choices); chosen(choices.Length - 1); };
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.Delete);
            yield return true;
            Assert.Equal(new DialogField("", "b.txt cannot go to the Trash: its file system has no Trash you can write to.", FieldKind.Warning), message![^1]);
            Assert.Equal([$"Move to _{TrashBin.Name}", "Delete _permanently", "_Cancel"], offered.Single());
        }
    }

    [Fact]
    public void Shift_Del_says_nothing_of_the_trash_and_offers_it_only_when_something_can_go_there()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "a"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.TrashUnavailable = path => path.EndsWith("b.txt") ? null : "a reason";
            var asked = new List<(string Title, IReadOnlyList<DialogField> Text, string[] Choices)>();
            h.Browser.Choose = (title, text, choices, chosen) => { asked.Add((title, text, choices)); chosen(choices.Length - 1); };
            Press(h, Key.Delete.WithShift);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.Delete.WithShift);
            yield return true;

            Assert.Equal(2, asked.Count);
            Assert.All(asked, question =>
            {
                Assert.Equal("Delete permanently", question.Title);
                Assert.DoesNotContain(question.Text, field => field.Value.Contains(TrashBin.Name));
            });
            Assert.Equal("The folder and everything in it will be deleted. This can't be undone.", asked[0].Text[^1].Value);
            Assert.Equal(["Delete _permanently", "_Cancel"], asked[0].Choices);
            Assert.Equal("Folders are deleted with everything in them. This can't be undone.", asked[1].Text[^1].Value);
            Assert.Equal(["Delete _permanently", $"Move to _{TrashBin.Name}", "_Cancel"], asked[1].Choices);
        }

        Assert.Equal("This can't be undone.", BrowserView.DeleteQuestion([EntryNamed("a.txt")], permanent: true)[^1].Value);
    }

    [Fact]
    public void An_item_whose_trash_check_throws_gets_no_warning()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.TrashUnavailable = _ => throw new UnauthorizedAccessException("No access.");
            IReadOnlyList<DialogField>? message = null;
            h.Browser.Choose = (_, text, choices, chosen) => { message = text; chosen(choices.Length - 1); };
            Press(h, Key.Delete);
            yield return true;
            Assert.Equal(BrowserView.DeleteQuestion([EntryNamed("a.txt")]), message);
        }
    }

    [Fact]
    public void The_palette_lists_Delete_permanently_with_Shift_Del_right_after_Delete()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            IReadOnlyList<PaletteCommand> commands = PaletteOf(h);
            yield return true;
            int at = commands.ToList().FindIndex(command => command.Name == "Delete");
            Assert.Equal("Del", commands[at].KeyText);
            Assert.Equal(("Delete permanently", "Shift+Del"), (commands[at + 1].Name, commands[at + 1].KeyText));
        }
    }

    [Fact]
    public void The_trash_warning_for_the_only_item_says_it_cannot_go()
    {
        const string reason = "its file system has no Trash you can write to";
        Assert.Equal("It cannot go to the Trash: its file system has no Trash you can write to.", BrowserView.TrashWarning([(EntryNamed("a.txt"), reason)], 1, "Trash"));
    }

    [Fact]
    public void The_trash_warning_names_one_of_several_and_gives_the_reason_once_for_the_same_reason()
    {
        const string reason = "its file system has no Trash you can write to";
        FolderEntry a = EntryNamed("a.txt");
        FolderEntry b = EntryNamed("b.txt");
        FolderEntry c = EntryNamed("c.txt");
        FolderEntry d = EntryNamed("d.txt");
        FolderEntry e = EntryNamed("e.txt");

        Assert.Equal("b.txt cannot go to the Trash: its file system has no Trash you can write to.", BrowserView.TrashWarning([(b, reason)], 2, "Trash"));
        Assert.Equal(
            "2 of them cannot go to the Trash: a.txt, b.txt. Its file system has no Trash you can write to.",
            BrowserView.TrashWarning([(a, reason), (b, reason)], 3, "Trash"));
        Assert.Equal(
            "4 of them cannot go to the Trash: a.txt, b.txt, c.txt and 1 more. Its file system has no Trash you can write to.",
            BrowserView.TrashWarning([(a, reason), (b, reason), (c, reason), (d, reason)], 5, "Trash"));
        Assert.Equal(
            "None of them can go to the Trash: its file system has no Trash you can write to.",
            BrowserView.TrashWarning([(a, reason), (b, reason), (c, reason), (d, reason), (e, reason)], 5, "Trash"));
    }

    [Fact]
    public void The_trash_warning_for_several_reasons_has_no_reason_sentence()
    {
        FolderEntry a = EntryNamed("a.txt");
        FolderEntry b = EntryNamed("b.txt");
        FolderEntry c = EntryNamed("c.txt");
        Assert.Equal("2 of them cannot go to the Trash: a.txt, b.txt.", BrowserView.TrashWarning([(a, "one reason"), (b, "another")], 3, "Trash"));
        Assert.Equal("None of them can go to the Trash.", BrowserView.TrashWarning([(a, "one reason"), (b, "another")], 2, "Trash"));
        Assert.Equal("c.txt cannot go to the Recycle Bin: a reason.", BrowserView.TrashWarning([(c, "a reason")], 2, "Recycle Bin"));
    }

    private static FolderEntry EntryNamed(string name) =>
        new(name, System.IO.Path.Combine(System.IO.Path.GetTempPath(), name), false, false, 1, null);

    // The folder menu of a browser with one side and no find.
    private static string[] PlainFolderMenu() =>
        ["New file…", "New folder…", "New scratchpad…", "Go to folder…", "Find by name", "Find in files", "Sort by…", "File types…", "Column formats…", "Refresh",
            "Split", "New browser tab", "Open shell here", "Run command…"];

    [Fact]
    public void The_context_menu_offers_nothing_on_an_empty_folder()
    {
        Scenario(_ => { }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<string> item = MenuNames(h);
            yield return true;
            Assert.Empty(item);
            Assert.Equal("No item here. ⇧F10 shows the folder's commands.", Assert.Single(h.Host.Info));
            Assert.Equal(PlainFolderMenu(), FolderMenuNames(h));
        }
    }

    [Fact]
    public void The_context_menu_of_one_file_offers_open_rename_delete_and_its_copy_items()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "b.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<string> names = MenuNames(h);
            yield return true;
            Assert.Equal(["Open", "Open with…", "Preview", "Copy…", "Move…", "Rename…", "Delete", "Copy b.txt"], names);
            Assert.Equal(PlainFolderMenu(), FolderMenuNames(h));
        }
    }

    [Fact]
    public void The_context_menu_of_one_folder_has_no_open_with_and_several_marks_have_no_rename_or_copy()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<string> folder = MenuNames(h);
            yield return true;
            Assert.Equal(["Open", "Copy…", "Move…", "Rename…", "Delete", "Copy sub"], folder);

            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            yield return true;
            List<string> several = MenuNames(h);
            yield return true;
            Assert.Equal(["Open", "Copy…", "Move…", "Delete"], several);
        }
    }

    [Fact]
    public void Copy_asks_for_a_folder_that_starts_at_the_pane_folder_and_copies_the_entry_there()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string sub = System.IO.Path.Combine(h.Root, "sub");
            var asked = new List<(string Title, string Initial)>();
            h.Browser.AskPath = (title, _, _, initial, done) => { asked.Add((title, initial.Text)); done(new("sub", 0)); };
            Press(h, Key.CursorDown);
            yield return true;
            Assert.Equal("a.txt", h.List.Current?.Name);

            Press(h, Key.C.WithAlt);
            yield return true;
            Assert.Equal(new[] { ("Copy to", h.Root) }, asked);
            Assert.Single(h.Host.Jobs);
            Assert.Equal(FileJobKind.Copy, h.Host.Jobs[0].Kind);
            Assert.Equal(sub, h.Host.Jobs[0].Destination);
            Assert.True(File.Exists(System.IO.Path.Combine(sub, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Copy_or_move_can_create_a_nested_destination(bool move)
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);
        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.AskPath = (_, _, _, _, done) => { Assert.Empty(h.Host.Errors); done(new("new/nested", 0, true)); };
            Press(h, move ? Key.M.WithAlt : Key.C.WithAlt);
            yield return true;
            var job = Assert.Single(h.Host.Jobs);
            Assert.True(job.CreateDestination);
            Assert.Equal(System.IO.Path.Combine(h.Root, "new", "nested"), job.Destination);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "new", "nested", "a.txt")));
            Assert.Equal(!move, File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
        }
    }

    [Fact]
    public void Copy_refuses_a_destination_that_is_not_an_existing_folder_and_asks_again()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<string>();
            h.Browser.AskPath = (_, _, _, initial, done) =>
            {
                asked.Add(initial.Text);
                done(new(asked.Count == 1 ? "missing" : "sub", 0));
            };
            Press(h, Key.CursorDown);
            yield return true;
            Press(h, Key.C.WithAlt);
            yield return true;
            Assert.Equal(new[] { h.Root, "missing" }, asked);
            Assert.Equal(["'missing' is not an existing folder."], h.Host.Errors);
            Assert.Single(h.Host.Jobs);
            Assert.Equal(System.IO.Path.Combine(h.Root, "sub"), h.Host.Jobs[0].Destination);
        }
    }

    [Fact]
    public void Move_guards_every_entry_before_the_question_and_refuses_all()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Host.Guard = (operation, path) => operation == "move" && path.EndsWith("b.txt") ? "Cannot move: b.txt is open." : null;
            bool asked = false;
            h.Browser.AskPath = (_, _, _, _, done) => { asked = true; done(new(h.Root, 0)); };
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.M.WithAlt);
            yield return true;
            Assert.False(asked);
            Assert.Equal(["Cannot move: b.txt is open."], h.Host.Errors);
            Assert.Empty(h.Host.Jobs);
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "b.txt")));
        }
    }

    [Fact]
    public void Move_runs_a_move_job_on_the_marked_entries_and_clears_the_marks()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
            Touch(System.IO.Path.Combine(root, "c.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string sub = System.IO.Path.Combine(h.Root, "sub");
            string? title = null;
            h.Browser.AskPath = (asked, _, _, _, done) => { title = asked; done(new(sub, 0)); };
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            yield return true;
            Assert.Equal(2, h.List.MarkedCount);

            Press(h, Key.M.WithAlt);
            yield return true;
            Assert.Equal("Move to", title);
            Assert.Single(h.Host.Jobs);
            Assert.Equal(FileJobKind.Move, h.Host.Jobs[0].Kind);
            Assert.Equal([System.IO.Path.Combine(h.Root, "a.txt"), System.IO.Path.Combine(h.Root, "b.txt")], h.Host.Jobs[0].Sources);
            Assert.Equal(0, h.List.MarkedCount);
            Assert.True(File.Exists(System.IO.Path.Combine(sub, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(sub, "b.txt")));
            Assert.False(File.Exists(System.IO.Path.Combine(h.Root, "a.txt")));
            Assert.True(File.Exists(System.IO.Path.Combine(h.Root, "c.txt")));
        }
    }

    [Fact]
    public void A_right_click_on_a_row_opens_the_context_menu_beside_the_click()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "b.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            int shown = 0;
            System.Drawing.Rectangle anchor = default;
            h.Browser.ShowMenu = (rectangle, _) => { shown++; anchor = rectangle; };
            var click = new System.Drawing.Point(6, h.List.FrameToScreen().Y + 1);
            var row = new System.Drawing.Point(h.List.FrameToScreen().X + 2, h.List.FrameToScreen().Y + 1);
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = click });
            yield return true;
            Assert.Equal(1, shown);
            Assert.Equal(new System.Drawing.Size(1, 1), anchor.Size);
            Assert.Equal(row, anchor.Location);
        }
    }

    [Fact]
    public void Ctrl_P_lists_the_same_commands_as_the_context_menu()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "b.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<string> item = MenuNames(h);
            List<string> folder = FolderMenuNames(h);
            IReadOnlyList<PaletteCommand> palette = PaletteOf(h);
            yield return true;
            string[] Section(string section) => [.. palette.Where(command => command.Section == section).Select(command => command.Name)];
            Assert.Equal(["Open", "Open with…", "Preview", "Copy…", "Move…", "Rename…", "Delete", "Delete permanently", "Copy b.txt", "Mark", "Item menu"], Section("Item"));
            Assert.Equal(["New file…", "New folder…", "New scratchpad…", "Go to folder…", "Parent folder", "Back", "Mark all", "Open shell here", "Run command…", "Folder menu"],
                Section("Folder"));
            Assert.Equal(["Find by name", "Find in files", "Sort by…", "File types…", .. FormatItemNames(), "Refresh", "Split", "New browser tab"], Section("View"));
            Assert.Equal(palette.Count, Section("Item").Length + Section("Folder").Length + Section("View").Length);

            // Every command of the two menus is in the palette; Column formats is there as its three commands.
            Assert.Empty(item.Concat(folder).Except(palette.Select(command => command.Name)).Except(["Column formats…"]));
        }
    }

    [Fact]
    public void The_item_menu_has_the_copy_items_of_the_cursor_entry_and_Shift_F1_does_nothing()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "b.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var copied = new List<string>();
            h.Browser.ShowMenu = (_, groups) => copied.AddRange(groups.SelectMany(group => group).Select(command => command.Name));
            Press(h, Key.F1.WithShift);
            Assert.Empty(copied);
            Press(h, Key.F10);
            yield return true;
            Assert.Contains("Copy b.txt", copied);
        }
    }

    [Fact]
    public void Open_of_several_marked_entries_opens_each_file_in_order_and_skips_folders()
    {
        Scenario(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            Press(h, Key.CursorDown);
            Press(h, Key.Space);
            yield return true;
            RunCommand(h, "Open");
            yield return true;
            Assert.Equal(new[] { System.IO.Path.Combine(h.Root, "a.txt"), System.IO.Path.Combine(h.Root, "b.txt") }, h.Host.Opened);
        }
    }

    [Fact]
    public void Open_shell_and_run_command_start_in_the_folder_shown()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            RunCommand(h, "Open shell here");
            RunCommand(h, "Run command…");
            yield return true;
            Assert.Equal(
                new[] { (TerminalAction.OpenShell, h.Root), (TerminalAction.RunCommand, h.Root) },
                h.Host.Terminal);
        }
    }

    [Fact]
    public void Clicking_a_hint_performs_its_key()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body, width: 110);

        IEnumerable<bool> Body(Harness h)
        {
            int last = h.App.Screen.Height - 1;
            string text = Row(h, last);
            int column = text.IndexOf("^R Rename", StringComparison.Ordinal) + 2;
            var asked = new List<string>();
            h.Browser.AskName = (_, initial, done) => { asked.Add(initial); done(null); };
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new System.Drawing.Point(column, last) });
            yield return true;
            Assert.Equal(["a.txt"], asked);
        }
    }

    // The format items of the view group, in order. Mode is shown only where the Mode column is (Linux).
    private static string[] FormatItemNames() =>
        OperatingSystem.IsLinux() ? ["Size format…", "Date format…", "Mode format…"] : ["Size format…", "Date format…"];

    // Runs a command of the palette that opens a menu, and returns the items of the menu it shows.
    private static List<PaletteCommand> MenuOf(Harness h, string command)
    {
        List<PaletteCommand>? items = null;
        h.Browser.ShowMenu = (_, groups) => items = groups.Single().ToList();
        RunCommand(h, command);
        return items!;
    }

    [Fact]
    public void The_size_menu_marks_the_current_unit_and_a_choice_changes_the_formats_and_the_header()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = MenuOf(h, "Size format…");
            yield return true;
            Assert.Equal(["● Automatic", "  B", "  KB", "  MB", "  GB"], menu.Select(command => command.Name));
            menu.Single(command => command.Name == "  KB").Execute!();
            yield return true;
            Assert.Equal(SizeFormat.Kilobytes, h.Host.Formats.Size);
            Assert.Contains("Size KB", Row(h, 2));
        }
    }

    [Fact]
    public void The_date_menu_names_each_format_and_shows_its_sample_of_31_december()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = MenuOf(h, "Date format…");
            yield return true;
            CultureInfo culture = CultureInfo.CurrentCulture;
            int year = DateTime.Now.Year;
            Assert.Equal($"● Automatic ({ModifiedText.Pattern(null, culture)})", menu[0].Name);
            Assert.Equal(ModifiedText.Sample(null, year, culture), menu[0].KeyText);
            for (int i = 0; i < ModifiedText.Presets.Count; i++)
            {
                Assert.Equal("  " + ModifiedText.Presets[i], menu[i + 1].Name);
                Assert.Equal(ModifiedText.Sample(ModifiedText.Presets[i], year, culture), menu[i + 1].KeyText);
            }

            Assert.Equal($"{year}-12-31 16:05", menu[1].KeyText);
            Assert.Equal("  Custom…", menu[^1].Name);
            Assert.Equal(ModifiedText.Presets.Count + 2, menu.Count);
        }
    }

    [Fact]
    public void A_date_format_in_use_that_is_not_a_preset_is_listed_before_custom_with_its_mark()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Host.SetFormats(h.Host.Formats with { Modified = "dd.MM.yyyy" });
            List<PaletteCommand> menu = MenuOf(h, "Date format…");
            yield return true;
            Assert.Equal("● dd.MM.yyyy", menu[^2].Name);
            Assert.Equal(ModifiedText.Sample("dd.MM.yyyy", DateTime.Now.Year, CultureInfo.CurrentCulture), menu[^2].KeyText);
            Assert.Equal("  Custom…", menu[^1].Name);
            Assert.DoesNotContain(menu, command => command.Name.Contains("Automatic (dd.MM"));
        }
    }

    [Fact]
    public void A_date_format_saved_with_one_digit_hours_is_marked_as_the_preset_with_two()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Host.SetFormats(h.Host.Formats with { Modified = "dd/MM/yyyy h:mm tt" });
            List<PaletteCommand> menu = MenuOf(h, "Date format…");
            yield return true;
            Assert.Equal("● " + ModifiedText.Presets[2], menu[3].Name);
            Assert.Equal("  " + ModifiedText.Presets[3], menu[4].Name);
            Assert.Equal(ModifiedText.Presets.Count + 2, menu.Count);
            Assert.StartsWith("  Automatic", menu[0].Name, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_custom_date_format_is_trimmed_and_a_refused_one_is_shown_and_asked_again()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            var asked = new List<(string Title, string Initial)>();
            var answers = new Queue<string?>(["  abc  ", "  dd.MM.yyyy  "]);
            h.Browser.AskName = (title, initial, done) => { asked.Add((title, initial)); done(answers.Dequeue()); };
            List<PaletteCommand> menu = MenuOf(h, "Date format…");
            yield return true;
            menu[^1].Execute!();
            yield return true;
            Assert.Equal(("Date format", ModifiedText.Pattern(null, CultureInfo.CurrentCulture)), asked[0]);
            Assert.Equal(["The format has no date or time."], h.Host.Errors);
            Assert.Equal(("Date format", "  abc  "), asked[1]);
            Assert.Equal("dd.MM.yyyy", h.Host.Formats.Modified);
        }
    }

    [Fact]
    public void Esc_in_the_custom_date_format_keeps_the_format_in_use()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            h.Browser.AskName = (_, _, done) => done(null);
            List<PaletteCommand> menu = MenuOf(h, "Date format…");
            yield return true;
            menu[^1].Execute!();
            yield return true;
            Assert.Empty(h.Host.Chosen);
            Assert.Empty(h.Host.Errors);
            Assert.Null(h.Host.Formats.Modified);
        }
    }

    [Fact]
    public void A_right_click_on_the_modified_header_opens_the_date_menu_under_the_header()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            System.Drawing.Rectangle? header = h.List.HeaderBounds(FileListColumnMenu.Modified);
            Assert.NotNull(header);
            List<PaletteCommand>? items = null;
            System.Drawing.Rectangle anchor = default;
            h.Browser.ShowMenu = (rectangle, groups) => { anchor = rectangle; items = groups.Single().ToList(); };
            var click = new System.Drawing.Point(header!.Value.X + 1, header.Value.Y);
            h.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.RightButtonClicked, ScreenPosition = click });
            yield return true;
            Assert.Equal(header, anchor);
            Assert.StartsWith("● Automatic", items![0].Name);
        }
    }

    [Fact]
    public void The_mode_menu_offers_text_and_numeric_with_their_examples_where_the_mode_column_is_shown()
    {
        // The Mode column is shown on Linux only.
        if (!OperatingSystem.IsLinux()) return;
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            List<PaletteCommand> menu = MenuOf(h, "Mode format…");
            yield return true;
            Assert.Equal(["● Text", "  Numeric"], menu.Select(command => command.Name));
            Assert.Equal(["- rw- r-- r--", "644"], menu.Select(command => command.KeyText));
            menu.Single(command => command.Name == "  Numeric").Execute!();
            yield return true;
            Assert.Equal(ModeFormat.Numeric, h.Host.Formats.Mode);
        }
    }

    [Fact]
    public void Open_with_is_listed_with_the_key_text_of_ctrl_enter()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            Assert.Equal("^Enter", PaletteOf(h).Single(command => command.Name == "Open with…").KeyText);
        }
    }

    [Fact]
    public void Ctrl_Enter_opens_the_file_under_the_cursor_with_the_menu_of_open_with()
    {
        Scenario(root => Touch(System.IO.Path.Combine(root, "a.txt")), Body);

        IEnumerable<bool> Body(Harness h)
        {
            yield return true;
            Press(h, Key.Enter.WithCtrl);
            yield return true;
            Assert.Equal(System.IO.Path.Combine(h.Root, "a.txt"), h.Host.OpenedWith.Single().Path);
            Assert.NotNull(h.Host.OpenedWith.Single().Anchor);
            Assert.Empty(h.Host.Opened);

            RunCommand(h, "Open with…");
            yield return true;
            Assert.Equal(2, h.Host.OpenedWith.Count);
            Assert.Equal(h.Host.OpenedWith[0].Path, h.Host.OpenedWith[1].Path);
        }
    }

    [Fact]
    public void Ctrl_Enter_on_a_folder_or_on_several_marks_does_nothing()
    {
        Scenario(root =>
        {
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Body);

        IEnumerable<bool> Body(Harness h)
        {
            string before = h.List.Folder;
            yield return true;
            Press(h, Key.Enter.WithCtrl);
            yield return true;
            Assert.Equal(before, h.List.Folder);
            Assert.Empty(h.Host.OpenedWith);
            Assert.Empty(h.Host.Opened);

            CursorTo(h, "a.txt");
            Press(h, Key.Space);
            CursorTo(h, "b.txt");
            Press(h, Key.Space);
            Press(h, Key.Enter.WithCtrl);
            yield return true;
            Assert.Empty(h.Host.OpenedWith);
            Assert.Empty(h.Host.Opened);
        }
    }

    [Fact]
    public void A_session_captured_before_the_folder_has_loaded_names_that_folder()
    {
        string captured = string.Empty;
        // The list waits a moment for a folder and then loads it in the background. Without the wait it is as on a slow disk: the load is applied only
        // once the application runs, so nothing is loaded yet in the preparation.
        Scenario(root => Touch(Path.Combine(root, "a.txt")), Body, prepare: h =>
        {
            typeof(FileListView).GetField("_grace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .SetValue(h.List, TimeSpan.Zero);
            h.Browser.Activate();
            captured = h.Browser.CaptureSession();
        });

        IEnumerable<bool> Body(Harness h)
        {
            using var restored = new BrowserView(h.App, h.Host, h.Root);
            Assert.False(restored.RestoreSession(captured, h.Root), "Nothing was missing");
            yield return true;
        }
    }
}
