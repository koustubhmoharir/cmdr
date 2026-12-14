using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Cfgedit.Tests;

/// <summary>
/// The file path menu of the window: Shift+F1 and a left click on the clickable title (the file name and the ▾ glyph) open it, Enter copies the first item
/// (the absolute path) with OSC 52 and says so, Esc copies nothing, Shift+F1 does nothing in an open field, Shift+F1 is not the F1 help, and a click on the
/// title bar outside the clickable title does nothing.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string PathDocument = "{\n  \"a\": \"x\"\n}";

    // The path of the first item of the menu (Copy and the path): the absolute path with "/" as the separator. The temp folder is in no git repository and not under the folder the
    // tests run in, so the relative items are not offered.
    private static string FirstPathRow(string path) => Path.GetFullPath(path).Replace('\\', '/');

    [Fact]
    public void Shift_F1_opens_the_file_path_menu_and_Enter_copies_the_first_item_and_says_so()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();
        Session session = RunNested(file, 100, 24, null, (app, w) =>
        {
            w.WriteRaw = written.Add;
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
        });

        string expected = FirstPathRow(file.Path);
        Assert.Equal(new[] { Osc52.Build(expected) }, written);
        Assert.Equal(FilePathMenu.Copied(expected), Head(session.Screens[^1].Text(22), FilePathMenu.Copied(expected)));
    }

    [Fact]
    public void Esc_in_the_file_path_menu_copies_nothing()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();

        RunNested(file, 100, 24, null, (app, w) =>
        {
            w.WriteRaw = written.Add;
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
        });

        Assert.Empty(written);
    }

    [Fact]
    public void A_left_click_on_the_file_name_in_the_title_bar_opens_the_menu()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();

        RunNested(file, 100, 24, null, (app, w) =>
        {
            w.WriteRaw = written.Add;
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);

            // The title bar is the first row, and the file name starts at its first column.
            ClickScreen(app, 3, 0);
            dialog.Finish();
        });

        Assert.Equal(new[] { Osc52.Build(FirstPathRow(file.Path)) }, written);
    }

    [Fact]
    public void A_click_on_the_title_bar_beside_the_file_name_or_on_the_body_does_not_open_the_menu()
    {
        OpenedFile file = Open("app.json", PathDocument);

        RunNested(file, 100, 24, null, (app, _) =>
        {
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            ClickScreen(app, 40, 0);
            ClickScreen(app, 20, 0);
            ClickScreen(app, 3, 5);
            Assert.False(dialog.Opened);
        });
    }

    [Fact]
    public void Shift_F1_does_nothing_while_an_inline_field_is_open()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();

        RunNested(file, 100, 24, null, (app, w) =>
        {
            w.WriteRaw = written.Add;

            // Down to the value of "a", then Enter opens its field.
            Keys(w, Key.CursorDown, Key.Enter);
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            Assert.False(dialog.Opened);
        });

        Assert.Empty(written);
    }

    [Fact]
    public void Shift_F1_is_not_the_F1_help()
    {
        OpenedFile file = Open("app.json", PathDocument);

        RunNested(file, 100, 24, null, (app, w) =>
        {
            using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
            Assert.False(help.Opened);
        });
    }

    [Fact]
    public void The_glyph_after_the_file_name_is_clickable_and_the_text_after_it_is_not()
    {
        OpenedFile file = Open("app.json", PathDocument);
        TerminalScreen? first = null;
        bool glyphOpened = false;
        bool formatOpened = false;

        RunNested(file, 100, 24, null, (app, w) =>
        {
            first = TerminalHarness.Snapshot(app, w, 100, 24);
            using (var glyph = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null))
            {
                // The name is at columns 0 to 7, the space at 8 and the glyph at 9: the glyph is the last clickable column.
                ClickScreen(app, 9, 0);
                glyphOpened = glyph.Opened;
            }

            using var format = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            ClickScreen(app, 12, 0);
            formatOpened = format.Opened;
        });

        Assert.NotNull(first);
        Assert.Contains("app.json ▾ [jsonc]", first.Text(0), StringComparison.Ordinal);
        Assert.True(glyphOpened, "a click on the glyph opens the menu");
        Assert.False(formatOpened, "a click on the format does not");
    }

    [Fact]
    public void A_button_release_on_the_file_name_does_not_open_the_menu_only_the_click_does()
    {
        // A terminal's click arrives as a release and then a click. Opening on both opened the menu a second time after it closed.
        OpenedFile file = Open("app.json", PathDocument);

        RunNested(file, 100, 24, null, (app, _) =>
        {
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = new(3, 0) });
            app.LayoutAndDraw();
            Assert.False(dialog.Opened);
        });
    }

    // A left click at a screen position, through the application's mouse routing, then a layout and draw.
    private static void ClickScreen(IApplication app, int x, int y)
    {
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(x, y) });
        app.LayoutAndDraw();
    }
}
