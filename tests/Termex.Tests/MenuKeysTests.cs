using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Termex.Tests;

/// <summary>
/// The menu keys in termex: Alt+T for the workspace menu, Ctrl+P for the command palette, F10 for the context menu, and the file path menu that
/// a hosted editor asks for. The keys that did these before do nothing.
/// </summary>
public sealed class MenuKeysTests
{
    private const string Table = "| a | b |\n|---|---|\n| one | two |\n";

    [Fact]
    public void Alt_T_opens_the_workspace_menu_from_the_text_and_from_its_search_field()
    {
        Run("a.txt", "one", (app, workspace) =>
        {
            var session = Assert.IsType<TextEditorSession>(workspace.Active);
            Assert.True(session.Editor.Area.HasFocus);
            string[] fromText = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt)));
            Assert.Contains(fromText, row => row.Contains("Find and recent files", StringComparison.Ordinal));

            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            Assert.True(session.View.SubViews.OfType<SearchBar>().Single().HasFieldFocus);
            string[] fromField = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt)));
            Assert.Contains(fromField, row => row.Contains("Find and recent files", StringComparison.Ordinal));
            Assert.Equal("one", session.Editor.Area.Text);
        });
    }

    [Fact]
    public void Ctrl_P_opens_the_palette_in_a_document_and_the_removed_keys_do_nothing()
    {
        Run("a.txt", "one", (app, workspace) =>
        {
            var session = Assert.IsType<TextEditorSession>(workspace.Active);
            Assert.Empty(Menus(app, () =>
            {
                app.Keyboard.RaiseKeyDownEvent(Key.F1.WithCtrl);
                app.Keyboard.RaiseKeyDownEvent(Key.F1.WithShift);
            }));
            Assert.Equal("one", session.Editor.Area.Text);

            string[] palette = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl)));
            Assert.Contains(palette, row => row.Contains("Go to line", StringComparison.Ordinal));
            Assert.DoesNotContain(palette, row => row.Contains("Find and recent files", StringComparison.Ordinal));
            Assert.Null(workspace.TemporaryBrowser);
        });
    }

    [Theory]
    [InlineData("a.txt", false)]
    [InlineData("a.md", false)]
    [InlineData("a.md", true)]
    public void Copy_file_path_of_a_hosted_editors_palette_opens_the_file_path_menu(string name, bool source)
    {
        Run(name, "one\n", (app, _) =>
        {
            if (source) app.Keyboard.RaiseKeyDownEvent(Key.E.WithAlt);
            Key[] choose = [.. "Copy file path".Select(c => c == ' ' ? Key.Space : new Key(c)), Key.Enter];
            List<string[]> menus = Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl), choose);

            Assert.Equal(2, menus.Count);
            Assert.Contains(menus[1], row => row.Contains("Copy full path", StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("a.txt", false)]
    [InlineData("a.md", true)]
    public void F10_opens_the_text_areas_menu_with_Copy_file_path(string name, bool source)
    {
        Run(name, "one\n", (app, workspace) =>
        {
            if (source) app.Keyboard.RaiseKeyDownEvent(Key.E.WithAlt);
            app.LayoutAndDraw();
            app.Keyboard.RaiseKeyDownEvent(Key.F10);
            app.LayoutAndDraw();
            Assert.Contains(Screen(app), row => row.Contains("Copy file path…", StringComparison.Ordinal));
            app.Keyboard.RaiseKeyDownEvent(Key.Esc);
        });
    }

    [Fact]
    public void F10_in_the_view_of_a_Markdown_document_offers_no_workspace_menu()
    {
        Run("a.md", "one\n", (app, _) =>
        {
            string[] menu = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.F10)));
            Assert.Contains(menu, row => row.Contains("Copy text", StringComparison.Ordinal));
            Assert.Contains(menu, row => row.Contains("Copy file path…", StringComparison.Ordinal));
            Assert.DoesNotContain(menu, row => row.Contains("Find and recent files", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Ctrl_T_opens_the_table_menu_of_a_hosted_Markdown_table()
    {
        Run("a.md", Table, (app, workspace) =>
        {
            // The document opens in read mode, which refuses the table menu: Alt+E to the source and back leaves it.
            app.Keyboard.RaiseKeyDownEvent(Key.E.WithAlt);
            app.Keyboard.RaiseKeyDownEvent(Key.E.WithAlt);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            app.Keyboard.RaiseKeyDownEvent(Key.CursorDown);
            string[] menu = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.T.WithCtrl)));
            Assert.Contains(menu, row => row.Contains("Insert row", StringComparison.Ordinal));
            Assert.Null(workspace.TemporaryBrowser);
        });
    }

    [Fact]
    public void Ctrl_P_opens_the_palette_from_the_browser_list_and_its_find_field_and_no_servers_hint_shows_with_none_running()
    {
        Run(null, string.Empty, (app, workspace) =>
        {
            Assert.DoesNotContain(Screen(app), row => row.Contains("Servers", StringComparison.Ordinal));
            string[] fromList = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl)));
            Assert.Contains(fromList, row => row.Contains("Sort by", StringComparison.Ordinal) || row.Contains("Find", StringComparison.Ordinal));

            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            string[] fromField = Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl)));
            Assert.Contains(fromField, row => row.Contains("Find", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void The_workspace_menu_has_the_shell_commands_in_a_document_and_not_in_a_browser()
    {
        Run("a.txt", "one", (app, workspace) =>
        {
            string[] Tabs() => Assert.Single(Menus(app, () => app.Keyboard.RaiseKeyDownEvent(Key.T.WithAlt)));
            static bool Has(string[] menu, string command) => menu.Any(row => row.Contains(command, StringComparison.Ordinal));

            string[] document = Tabs();
            Assert.True(Has(document, "Open shell here"));
            Assert.True(Has(document, "Run command…"));

            // The temporary browser, above the document.
            app.Keyboard.RaiseKeyDownEvent(Key.O.WithCtrl);
            app.LayoutAndDraw();
            Assert.True(workspace.TemporaryBrowser!.HasFocus);
            string[] temporary = Tabs();
            Assert.False(Has(temporary, "Open shell here"));
            Assert.False(Has(temporary, "Run command…"));
            Assert.True(Has(temporary, "Quit"));

            // A browser tab, and its Alt+T hint clicked.
            workspace.Browse();
            app.LayoutAndDraw();
            string[] screen = Screen(app);
            int row = Array.FindLastIndex(screen, line => line.Contains("^P Commands", StringComparison.Ordinal));
            int column = screen[row].IndexOf("Alt+T Tabs", StringComparison.Ordinal);
            Assert.True(column >= 0);
            string[] browser = Assert.Single(Menus(app, () => app.Mouse.RaiseMouseEvent(
                new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(column + 1, row) })));
            Assert.True(Has(browser, "Find and recent files"));
            Assert.False(Has(browser, "Open shell here"));
            Assert.False(Has(browser, "Run command…"));
        }, width: 120);
    }

    // Runs open, and answers each palette that it leads to, in turn, with the given keys (Esc when there are none left). Returns the screen of
    // each, as it was when it opened.
    private static List<string[]> Menus(IApplication app, Action open, params Key[][] answers)
    {
        var menus = new List<string[]>();
        View? last = null;
        object? timer = app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            if (app.TopRunnableView is not CommandPaletteDialog dialog || dialog == last) return true;
            last = dialog;
            app.LayoutAndDraw();
            menus.Add(Screen(app));
            Key[] keys = menus.Count <= answers.Length ? answers[menus.Count - 1] : [Key.Esc];
            foreach (Key key in keys) app.Keyboard.RaiseKeyDownEvent(key);
            return true;
        });
        open();
        if (timer is not null) app.RemoveTimeout(timer);
        return menus;
    }

    private static string[] Screen(IApplication app)
    {
        app.LayoutAndDraw();
        return [.. Enumerable.Range(0, app.Screen.Height).Select(row => UiScenario.Row(app, row))];
    }

    // A workspace over a new folder, showing the file of that name, or the browser when there is no name.
    private static void Run(string? name, string text, Action<IApplication, Workspace> steps, int width = 100)
    {
        string folder = Directory.CreateTempSubdirectory("termex-keys-").FullName;
        try
        {
            using IApplication app = Application.Create();
            app.Init("ansi");
            app.Driver!.SetScreenSize(width, 30);
            using var workspace = new Workspace(app, [new MarkdownEditorFactory(), new TextEditorFactory()], folder, null);
            if (name is not null) File.WriteAllText(System.IO.Path.Combine(folder, name), text);
            UiScenario.Run(app, workspace, Steps);

            IEnumerable<bool> Steps()
            {
                if (name is null) workspace.Browse();
                else Assert.True(workspace.Open(System.IO.Path.Combine(folder, name)));
                yield return true;
                yield return true;
                steps(app, workspace);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
