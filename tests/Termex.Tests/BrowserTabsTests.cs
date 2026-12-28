using Shared.Core;
using Shared.Tui;
using Shared.Tui.Files;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Termex;

namespace Termex.Tests;

/// <summary>
/// Several browser tabs: Shift+F6 and the new tab's state, the origin of a document that Ctrl+O returns to, the question about an open find, the closing
/// of browser tabs, and the labels of the tab row.
/// </summary>
public sealed class BrowserTabsTests
{
    private sealed class Factory : IEditorFactory
    {
        public string Id => "test";
        public string Name => "Test";
        public bool Matches(string path) => true;
        public List<Session> Opened { get; } = [];
        public IEditorSession Open(IEditorHost host, string path, FileCreation creation)
        {
            var session = new Session(path);
            Opened.Add(session);
            return session;
        }
    }

    private sealed class Session(string path) : IEditorSession
    {
        public View View { get; } = new TextField();
        public string Path => path;
        public bool IsDirty { get; set; }
        public bool IsBusy { get; set; }
        public long Revision { get; set; }
        public string? LossWarning => null;
        public event Action? Changed { add { } remove { } }
        public bool PrepareToLeave() => true;
        public void Activate() { }
        public void Deactivate() { }
        public void Save(Action<bool> completed) => completed(true);
        public bool Disposed { get; private set; }
        public void Dispose()
        {
            Disposed = true;
            View.Dispose();
        }
    }

    private sealed class Context
    {
        public required IApplication App { get; init; }
        public required Workspace Workspace { get; init; }
        public required Factory Factory { get; init; }
        public required string Root { get; init; }

        // The browser that is shown, which is the only one with its tab's content visible.
        public BrowserView Shown => Workspace.Browsers.Single(browser => browser.Visible);
    }

    // The folder is called docs, so the tab label is short enough to show whole on an 80 column screen.
    private static string NewFolder(out string parent)
    {
        parent = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"termex-bt-{Guid.NewGuid():N}");
        string root = System.IO.Path.Combine(parent, "docs");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Touch(string path) => File.WriteAllText(path, "text\n");

    private static string Row(IApplication app, int row) => UiScenario.Row(app, row);

    private static string ScreenText(IApplication app) => string.Join("\n", Enumerable.Range(0, app.Screen.Height).Select(row => Row(app, row)));

    private static void Press(Context c, Key key) => c.App.Keyboard.RaiseKeyDownEvent(key);

    private static void MiddleClickTab(Context c, string title)
    {
        int column = Row(c.App, 0).IndexOf(title, StringComparison.Ordinal);
        Assert.True(column >= 0);
        c.App.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.MiddleButtonClicked, ScreenPosition = new(column + 1, 0) });
    }

    // Types the text into the focused field, one key at a time.
    private static void Type(Context c, string text)
    {
        foreach (char ch in text) Press(c, (Key)ch);
    }

    // Runs the steps on the UI loop of a workspace over a new folder, which setup fills.
    private static void RunSteps(Action<string> setup, Func<Context, IEnumerable<bool>> steps, int width = 80, int height = 20)
    {
        using var homeTrash = new TestHomeTrash();
        string root = NewFolder(out string parent);
        try
        {
            setup(root);
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, height);
            var factory = new Factory();
            using var workspace = new Workspace(app, [factory], root, null);
            workspace.ReportError = _ => { };
            workspace.WriteRaw = _ => { };
            var context = new Context { App = app, Workspace = workspace, Factory = factory, Root = root };
            UiScenario.Run(app, workspace, () => steps(context));
        }
        finally { Directory.Delete(parent, true); }
    }

    // Runs the body on the UI loop of a workspace over a new folder, after the workspace started. A body that waits uses RunSteps.
    private static void Run(Action<string> setup, Action<Context> body, int width = 80, int height = 20)
    {
        RunSteps(setup, c => Once(c, body), width, height);

        static IEnumerable<bool> Once(Context c, Action<Context> body)
        {
            body(c);
            yield return true;
        }
    }

    // Waits until the browser's list has read its folder, which is the folder of the workspace.
    private static IEnumerable<bool> Loaded(Context c, BrowserView browser) =>
        UiScenario.Until(() => !browser.List.IsLoading && browser.List.Folder == c.Root, "The folder");

    // Waits until the entry is the cursor's, with the keys of the list.
    private static IEnumerable<bool> CursorTo(Context c, BrowserView browser, string name)
    {
        int guard = 0;
        while (browser.List.Current?.Name != name)
        {
            Assert.True(++guard < 100, $"The cursor reaches {name}");
            Press(c, Key.CursorDown);
            yield return true;
        }
    }

    // Shows the find in files of the shown browser, types the text and searches it, then waits for the lines it gives.
    private static IEnumerable<bool> FindInFiles(Context c, string text, int lines)
    {
        Press(c, Key.F.WithAlt);
        Type(c, text);
        Press(c, Key.Enter);
        foreach (bool tick in UiScenario.Until(() => c.Shown.List.ContentQuery is not null && !c.Shown.List.IsSearchRunning && c.Shown.List.MatchCount == lines, "The content search")) yield return tick;
    }

    // Shows a new browser tab from the shown one with Shift+F6, and waits until it has read its folder.
    private static IEnumerable<bool> NewTab(Context c)
    {
        int before = c.Workspace.Browsers.Count;
        Press(c, Key.F6.WithShift);
        foreach (bool tick in UiScenario.Until(() => c.Workspace.Browsers.Count == before + 1, "The new tab")) yield return tick;
        foreach (bool tick in Loaded(c, c.Shown)) yield return tick;
    }

    // The names of the commands that the shown browser's palette would list, which the palette replaced by the test shows.
    private static List<string> PaletteNames(Context c)
    {
        IReadOnlyList<PaletteCommand>? shown = null;
        c.Shown.ShowPalette = commands => shown = commands;
        Press(c, CommandPalette.OpenKey);
        Assert.NotNull(shown);
        return shown!.Select(command => command.Name).ToList();
    }

    // Chooses the menu item that the filter leaves first, from the Alt+T menu, which is opened by the key.
    private static void ChooseInMenu(Context c, string filter)
    {
        c.App.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (c.App.TopRunnableView is not CommandPaletteDialog) return true;
            Type(c, filter);
            Press(c, Key.Enter);
            return false;
        });
        Press(c, Key.T.WithAlt);
    }

    private static IEnumerable<bool> Find(Context c, string text)
    {
        Press(c, Key.F.WithCtrl);
        Type(c, text);
        foreach (bool tick in UiScenario.Until(() => c.Shown.Active.IsNameFind && c.Shown.Active.FindField.Text == text, "The name find")) yield return tick;
    }

    [Fact]
    public void Shift_F6_opens_a_browser_tab_first_and_selected_with_the_folder_cursor_sort_and_type_of_the_shown_one_and_no_find()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
            Touch(System.IO.Path.Combine(root, "c.md"));
            Directory.CreateDirectory(System.IO.Path.Combine(root, "sub"));
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            first.List.Sort(FolderSortColumn.Name, ascending: false);
            foreach (bool tick in CursorTo(c, first, "b.txt")) yield return tick;
            first.Active.SetFileType(new FileTypeFilter("Text files", entry => entry.IsFolder || entry.Extension == ".txt"));

            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView added = c.Shown;
            Assert.NotSame(first, added);
            Assert.Same(added, c.Workspace.Browsers[0]);
            Assert.Same(first, c.Workspace.Browsers[1]);
            Assert.Equal(c.Root, added.Folder);
            Assert.Equal("b.txt", added.List.Current?.Name);
            Assert.Equal(FolderSortColumn.Name, added.List.SortColumn);
            Assert.False(added.List.SortAscending);
            Assert.Equal("Text files", added.Active.FileType?.Name);
            Assert.False(added.Active.IsNameFind);
            Assert.False(added.ContentFind.Visible);
            Assert.True(added.List.HasFocus);
            Assert.False(first.Visible);
        }
    }

    [Fact]
    public void The_palette_lists_New_browser_tab_beside_the_split_command()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            List<string> names = PaletteNames(c);
            Assert.Contains("New browser tab", names);
            Assert.Equal(names.IndexOf("Split") + 1, names.IndexOf("New browser tab"));
        });
    }

    [Fact]
    public void Two_browser_tabs_keep_their_own_finds_and_Ctrl_PgDn_and_PgUp_go_between_the_browsers_and_the_documents_and_wrap()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            File.WriteAllText(System.IO.Path.Combine(root, "b.txt"), "beta\n");
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in FindInFiles(c, "text", 1)) yield return tick;

            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView added = c.Shown;
            foreach (bool tick in FindInFiles(c, "beta", 1)) yield return tick;
            Assert.Equal("text", first.List.SearchTerms);
            Assert.Equal("beta", added.List.SearchTerms);

            // Three places in the tab row: the two browsers, then a.txt, which is shown.
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Press(c, Key.PageDown.WithCtrl);
            Assert.Same(added, c.Shown);
            Assert.Equal("beta", c.Shown.List.SearchTerms);

            Press(c, Key.PageDown.WithCtrl);
            Assert.Same(first, c.Shown);
            Assert.Equal("text", c.Shown.List.SearchTerms);

            Press(c, Key.PageDown.WithCtrl);
            Assert.True(c.Factory.Opened[0].View.Visible);

            Press(c, Key.PageDown.WithCtrl);
            Assert.Same(added, c.Shown);

            Press(c, Key.PageUp.WithCtrl);
            Assert.True(c.Factory.Opened[0].View.Visible);
        }
    }

    [Fact]
    public void Document_browser_is_temporary_and_preserves_each_permanent_search()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            File.WriteAllText(System.IO.Path.Combine(root, "b.txt"), "beta\n");
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in FindInFiles(c, "text", 1)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView second = c.Shown;
            foreach (bool tick in Find(c, "b")) yield return tick;
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Session document = c.Factory.Opened.Single();

            Press(c, Key.O.WithCtrl);
            BrowserView temporary = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in Loaded(c, temporary)) yield return tick;
            Assert.Equal("a.txt", temporary.List.Current?.Name);
            Assert.Same(document, c.Workspace.Active);
            Assert.True(document.View.Visible);
            Assert.Equal(2, c.Workspace.Browsers.Count);
            Assert.DoesNotContain(temporary, c.Workspace.Browsers);
            Assert.Equal("text", first.List.SearchTerms);
            Assert.Equal("b", second.Active.FindField.Text);

            Press(c, Key.O.WithCtrl);
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.True(document.View.HasFocus);
            ChooseInMenu(c, "Find and recent");
            temporary = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in UiScenario.Until(() => temporary.Active.IsNameFind, "The recent files")) yield return tick;
            Assert.True(temporary.Active.FindField.HasFocus);
            Assert.Equal(string.Empty, temporary.Active.FindField.Text);
            Assert.Equal("text", first.List.SearchTerms);
            Assert.Equal("b", second.Active.FindField.Text);
            Assert.Equal(2, c.Workspace.Browsers.Count);
        }
    }

    [Fact]
    public void Promoting_the_temporary_browser_keeps_its_find_and_allows_a_split()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);
        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView permanent = c.Shown;
            foreach (bool tick in Loaded(c, permanent)) yield return tick;
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            ChooseInMenu(c, "Find and recent");
            BrowserView temporary = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in UiScenario.Until(() => temporary.Active.IsNameFind, "The recent find")) yield return tick;
            Type(c, "a");
            Press(c, Key.T.WithCtrl);
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.Same(temporary, c.Shown);
            Assert.Contains(temporary, c.Workspace.Browsers);
            Assert.True(temporary.Active.IsNameFind);
            Assert.Equal("a", temporary.Active.FindField.Text);
            Press(c, Key.Esc);
            Press(c, Key.F6);
            Assert.True(temporary.Divider.Visible);
        }
    }

    [Fact]
    public void Promotion_preserves_preview_and_its_scroll_position()
    {
        RunSteps(root => File.WriteAllLines(System.IO.Path.Combine(root, "a.txt"), Enumerable.Range(0, 100).Select(i => $"line {i}")), Steps);
        IEnumerable<bool> Steps(Context c)
        {
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Press(c, Key.O.WithCtrl);
            BrowserView browser = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in Loaded(c, browser)) yield return tick;
            Press(c, Key.CursorRight);
            foreach (bool tick in UiScenario.Until(() => browser.Active.IsPreviewing, "The preview")) yield return tick;
            Press(c, Key.PageDown);
            int top = browser.Active.Preview.Area.Viewport.Y;
            Assert.True(top > 0);
            Press(c, Key.T.WithCtrl);
            Assert.Same(browser, c.Shown);
            Assert.True(browser.Active.IsPreviewing);
            Assert.Equal(top, browser.Active.Preview.Area.Viewport.Y);
        }
    }

    [Fact]
    public void Opening_same_or_another_file_dismisses_temporary_browser_and_idle_permanent_escape_keeps_it_shown()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Steps);
        IEnumerable<bool> Steps(Context c)
        {
            string a = System.IO.Path.Combine(c.Root, "a.txt");
            string b = System.IO.Path.Combine(c.Root, "b.txt");
            Assert.True(c.Workspace.Open(a));
            Press(c, Key.O.WithCtrl);
            BrowserView temporary = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in Loaded(c, temporary)) yield return tick;
            Press(c, Key.Enter);
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.Single(c.Factory.Opened);
            Press(c, Key.O.WithCtrl);
            temporary = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in Loaded(c, temporary)) yield return tick;
            foreach (bool tick in CursorTo(c, temporary, "b.txt")) yield return tick;
            Press(c, Key.Enter);
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.Equal(b, c.Workspace.Active?.Path);
            c.Workspace.Browse();
            BrowserView permanent = c.Shown;
            Press(c, Key.Esc);
            Assert.Same(permanent, c.Shown);
            Assert.Null(c.Workspace.Active);
            Assert.Equal(2, c.Workspace.Sessions.Count);
        }
    }

    [Fact]
    public void Last_document_closes_to_the_last_used_permanent_browser()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);
        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            foreach (bool tick in Loaded(c, c.Shown)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView last = c.Shown;
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Press(c, Key.O.WithCtrl);
            Assert.NotNull(c.Workspace.TemporaryBrowser);
            c.Workspace.Close(c.Factory.Opened.Single());
            Assert.Null(c.Workspace.TemporaryBrowser);
            Assert.Same(last, c.Shown);
        }
    }

    [Fact]
    public void Middle_click_closes_a_background_document_without_selecting_it()
    {
        Run(root => Touch(System.IO.Path.Combine(root, "a.txt")), c =>
        {
            c.Workspace.Browse();
            BrowserView browser = c.Shown;
            Assert.True(((IBrowserHost)c.Workspace).OpenFile(System.IO.Path.Combine(c.Root, "a.txt")));
            Session document = c.Factory.Opened.Single();
            c.Workspace.Browse();
            MiddleClickTab(c, "a.txt");
            Assert.True(document.Disposed);
            Assert.Same(browser, c.Shown);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Closing_a_browser_tab_shows_the_neighbour_and_the_last_one_stays(bool middleClick)
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        void CloseFirst(Context c)
        {
            if (middleClick) MiddleClickTab(c, "docs/");
            else Press(c, Key.F4.WithCtrl);
        }

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            CloseFirst(c);
            Assert.Single(c.Workspace.Browsers);
            Assert.Same(first, c.Shown);

            foreach (bool tick in NewTab(c)) yield return tick;
            CloseFirst(c);
            Assert.Single(c.Workspace.Browsers);
            Assert.Same(first, c.Shown);
            Assert.True(first.List.HasFocus);
        }
    }

    [Fact]
    public void Close_others_from_a_document_keeps_the_document_and_the_first_browser()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Touch(System.IO.Path.Combine(root, "b.txt"));
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView added = c.Shown;
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "b.txt")));
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));

            ChooseInMenu(c, "Close others");

            Assert.Single(c.Workspace.Browsers);
            Assert.Same(added, c.Workspace.Browsers[0]);
            Assert.Equal(2, c.Factory.Opened.Count);
            Assert.True(c.Factory.Opened[0].View.Visible);
            Assert.True(c.Factory.Opened[1].Disposed);
        }
    }

    [Fact]
    public void Close_others_from_a_browser_closes_the_documents_and_the_other_browsers_and_the_browser_is_left_shown()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView added = c.Shown;
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            c.Workspace.Browse();
            Assert.Same(added, c.Shown);

            ChooseInMenu(c, "Close others");

            Assert.Single(c.Workspace.Browsers);
            Assert.Same(added, c.Workspace.Browsers[0]);
            Assert.Same(added, c.Shown);
            Assert.True(c.Factory.Opened[0].Disposed);
        }
    }

    [Fact]
    public void Close_all_from_a_browser_leaves_the_first_browser()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView second = c.Shown;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView third = c.Shown;
            Assert.Equal(3, c.Workspace.Browsers.Count);

            ChooseInMenu(c, "Close all");

            Assert.Single(c.Workspace.Browsers);
            Assert.Same(third, c.Workspace.Browsers[0]);
            Assert.Same(third, c.Shown);
        }
    }

    [Fact]
    public void A_cancelled_question_of_a_document_keeps_every_tab()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            c.Factory.Opened[0].IsDirty = true;
            c.Workspace.ClosePrompt = _ => 2;

            ChooseInMenu(c, "Close all");

            Assert.Equal(2, c.Workspace.Browsers.Count);
            Assert.True(c.Factory.Opened[0].View.Visible);
            Assert.False(c.Factory.Opened[0].Disposed);
        }
    }

    [Theory]
    [InlineData("docs/", "parseLine", "docs/ \"parseLine\"")]
    [InlineData("docs/", "", "docs/")]
    public void The_browser_label_adds_the_searched_text_in_quotes_and_keeps_the_folder_without_one(string folder, string text, string expected)
    {
        Assert.Equal(expected, Workspace.BrowserTabText(folder, text));
    }

    [Theory]
    [InlineData("docs/", "a long text that does not fit in the tab row at all and goes on")]
    [InlineData("a_folder_with_a_very_long_name_that_fills_the_row/", "parseLine")]
    [InlineData("a_folder_with_a_very_long_name_that_fills_the_row/", "a long text that does not fit in the tab row at all and goes on")]
    [InlineData("日本語のフォルダ名がとても長いフォルダ名です/", "検索する文字列はとても長いので切り詰められます")]
    [InlineData("docs/", "日本語")]
    public void The_browser_label_stays_within_the_width_of_a_tab_title(string folder, string text)
    {
        string label = Workspace.BrowserTabText(folder, text);
        Assert.True(TextWidth.Columns(label) <= TabBarLayout.MaxTitleWidth, label);
        Assert.EndsWith("\"", label);
        Assert.Contains(" \"", label);
    }

    [Fact]
    public void Folders_with_the_same_name_show_the_shortest_parent_that_tells_them_apart_and_equal_folders_keep_their_name()
    {
        string left = System.IO.Path.Combine("x", "left", "docs");
        string right = System.IO.Path.Combine("x", "right", "docs");
        Assert.Equal(new[] { "left" + System.IO.Path.DirectorySeparatorChar + "docs", "right" + System.IO.Path.DirectorySeparatorChar + "docs" }, Workspace.ShortestLabels([left, right]));
        Assert.Equal(new[] { "docs", "docs" }, Workspace.ShortestLabels([left, left]));

        // Two tabs on one folder do not stop it from being told apart from a third.
        char sep = System.IO.Path.DirectorySeparatorChar;
        Assert.Equal(new[] { $"left{sep}docs", $"left{sep}docs", $"right{sep}docs" }, Workspace.ShortestLabels([left, left, right]));
    }

    [Fact]
    public void The_tab_row_shows_the_searched_text_of_a_browser_while_there_are_several_and_drops_it_when_the_find_ends()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in FindInFiles(c, "text", 1)) yield return tick;

            // One browser: its tab is its folder, even with a find in files.
            Assert.DoesNotContain("\"text\"", Row(c.App, 0));

            foreach (bool tick in NewTab(c)) yield return tick;
            foreach (bool tick in UiScenario.Until(() => Row(c.App, 0).Contains("docs/ \"text\""), "The tab label with the search")) yield return tick;

            // The find in files of the first browser ends with Esc in its field, and its label loses the text.
            Press(c, Key.PageDown.WithCtrl);
            Assert.Same(first, c.Shown);
            Press(c, Key.F.WithAlt);
            Press(c, Key.Esc);
            foreach (bool tick in UiScenario.Until(() => !Row(c.App, 0).Contains("\"text\""), "The tab label without the search")) yield return tick;
        }
    }

    [Fact]
    public void A_format_choice_reaches_every_browser_tab_and_the_hidden_one_shows_it_when_shown()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps, width: 120);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;

            ((IBrowserHost)c.Workspace).SetFormats(((IBrowserHost)c.Workspace).Formats with { Size = SizeFormat.Kilobytes });
            yield return true;
            Assert.Contains("Size KB", ScreenText(c.App));

            Press(c, Key.PageDown.WithCtrl);
            Assert.Same(first, c.Shown);
            yield return true;
            Assert.Contains("Size KB", ScreenText(c.App));
        }
    }

    [Fact]
    public void Quit_with_a_dialog_open_in_a_hidden_browser_cancels_it_and_quits()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            var answers = new List<int?>();
            Confirm.Choose(c.App, first, "Question", "Keep it?", ["_Yes", "_No"], answers.Add);
            Assert.True(DialogScope.Of(first)!.HasOpenDialog);

            // A document is shown, so the browser with the dialog is hidden.
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            Assert.False(first.Visible);
            Assert.True(DialogScope.Of(first)!.HasOpenDialog);

            c.Workspace.Quit();

            Assert.False(DialogScope.Of(first)!.HasOpenDialog);
            Assert.Equal(new int?[] { null }, answers);
        }
    }

    [Fact]
    public void A_job_question_is_asked_in_the_browser_that_started_the_job_and_moves_to_the_browser_left_when_that_one_is_closed()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(Destination(root));
            Touch(System.IO.Path.Combine(Destination(root), "a.txt"));
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView added = c.Shown;

            // The copy's name clash is asked in the browser that started the copy, and only there.
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(added, new FileJobRequest(FileJobKind.Copy, [System.IO.Path.Combine(c.Root, "a.txt")], Destination(c.Root))));
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(added)!.HasOpenDialog, "The question")) yield return tick;
            Assert.False(DialogScope.Of(first)!.HasOpenDialog);

            // Esc leaves the question unanswered, and closing the browser that started the job keeps the question for the browser left.
            Press(c, Key.Esc);
            foreach (bool tick in UiScenario.Until(() => !DialogScope.Of(added)!.HasOpenDialog, "The question is closed")) yield return tick;
            Press(c, Key.F4.WithCtrl);
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(first)!.HasOpenDialog, "The question in the browser left")) yield return tick;
            Assert.Same(first, c.Shown);
            Assert.Single(c.Workspace.Browsers);
        }
    }

    [Fact]
    public void Closing_the_hidden_browser_of_an_open_job_question_asks_it_at_once_in_the_shown_one_and_in_no_other()
    {
        RunSteps(root =>
        {
            Touch(System.IO.Path.Combine(root, "a.txt"));
            Directory.CreateDirectory(Destination(root));
            Touch(System.IO.Path.Combine(Destination(root), "a.txt"));
        }, Steps);

        IEnumerable<bool> Steps(Context c)
        {
            c.Workspace.Browse();
            BrowserView first = c.Shown;
            foreach (bool tick in Loaded(c, first)) yield return tick;
            foreach (bool tick in NewTab(c)) yield return tick;
            BrowserView added = c.Shown;
            Assert.True(((IBrowserHost)c.Workspace).StartFileJob(added, new FileJobRequest(FileJobKind.Copy, [System.IO.Path.Combine(c.Root, "a.txt")], Destination(c.Root))));
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(added)!.HasOpenDialog, "The question")) yield return tick;

            Press(c, Key.PageDown.WithCtrl);
            Assert.Same(first, c.Shown);
            ChooseInMenu(c, "Close others");
            foreach (bool tick in UiScenario.Until(() => DialogScope.Of(first)!.HasOpenDialog, "The question in the shown browser")) yield return tick;
            Assert.Same(first, Assert.Single(c.Workspace.Browsers));

            // The question stays with that browser: a browser shown after it does not ask it again, also after the recheck interval.
            ((IBrowserHost)c.Workspace).NewBrowserTab(first);
            BrowserView other = c.Shown;
            Assert.NotSame(first, other);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            foreach (bool tick in UiScenario.Until(() => watch.ElapsedMilliseconds > 600, "The recheck interval")) yield return tick;
            Assert.False(DialogScope.Of(other)!.HasOpenDialog);
            Assert.True(DialogScope.Of(first)!.HasOpenDialog);
        }
    }

    // The destination of the copy: a sibling folder of the browser's folder, which holds a.txt.
    private static string Destination(string root) => System.IO.Path.GetFullPath(System.IO.Path.Combine(root, "..", "dest"));

    [Fact]
    public void A_find_for_a_browser_that_was_never_shown_is_shown_once_its_folder_has_loaded()
    {
        RunSteps(root => Touch(System.IO.Path.Combine(root, "a.txt")), Steps);

        IEnumerable<bool> Steps(Context c)
        {
            // The document is opened before the browser is ever shown, so the browser has no folder yet when the find is asked for.
            Assert.True(c.Workspace.Open(System.IO.Path.Combine(c.Root, "a.txt")));
            ChooseInMenu(c, "Find and recent");
            BrowserView browser = Assert.IsType<BrowserView>(c.Workspace.TemporaryBrowser);
            foreach (bool tick in UiScenario.Until(() => browser.Active.IsNameFind && !browser.List.IsLoading, "The find of the first folder")) yield return tick;
            Assert.True(browser.Active.FindField.HasFocus);
            Assert.Equal(string.Empty, browser.Active.FindField.Text);
        }
    }
}
