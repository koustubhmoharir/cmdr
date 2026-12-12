using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The file path menu of the window, in both modes: Shift+F1 opens it (in edit mode too, past the editor), Enter copies the first item (the absolute
/// path) through OSC 52 and to the application clipboard and says so, Esc copies nothing, and a click on the title opens it while a click on the
/// position at the right does not.
/// </summary>
public sealed partial class MainWindowTests
{
    private const string PathNotes = "# Title\n\nSome text.\n";

    // The path of the first item of the menu (Copy and the path): the absolute path with "/" as the separator. The temp folder is in no git repository and not under the folder the
    // tests run in, so the relative items are not offered.
    private static string FirstPathRow(string path) => Path.GetFullPath(path).Replace('\\', '/');

    [Fact]
    public void Shift_F1_in_view_mode_opens_the_file_path_menu_and_Enter_copies_the_first_item()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        var written = new List<string>();

        Session session = Run(file, 120, 12, (_, window) => window.WriteRaw = written.Add, (app, window) =>
        {
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);
            window.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
        });

        string expected = FirstPathRow(file.Path);
        Assert.Equal(new[] { Osc52.Build(expected) }, written);
        Assert.Equal(FilePathMenu.Copied(expected), session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Shift_F1_in_edit_mode_is_not_typed_into_the_text_and_opens_the_menu()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        var written = new List<string>();
        string? text = null;

        Session session = Run(file, 120, 12, (_, window) => window.WriteRaw = written.Add, (app, window) =>
        {
            window.NewKeyDownEvent(MainWindow.ModeKey);
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);

            // The key goes through the focus chain, so the editor has its turn before the window does.
            app.Keyboard.RaiseKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
            text = window.Editor.Buffer.Text;
        });

        Assert.Equal(PathNotes, text);
        Assert.Equal(new[] { Osc52.Build(FirstPathRow(file.Path)) }, written);
        Assert.Equal(FilePathMenu.Copied(FirstPathRow(file.Path)), session.Screens[^1].Text(MessageRow));
    }

    [Fact]
    public void Esc_in_the_file_path_menu_copies_nothing()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        var written = new List<string>();

        Run(file, 120, 12, (_, window) => window.WriteRaw = written.Add, (app, window) =>
        {
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            window.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
        });

        Assert.Empty(written);
    }

    [Fact]
    public void A_left_click_on_the_title_opens_the_menu_and_a_click_on_the_position_does_not()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        var written = new List<string>();

        Run(file, 120, 12, (_, window) => window.WriteRaw = written.Add, (app, _) =>
        {
            using var clickedPosition = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);

            // The position is at the right of the bar; the gap between the title and it is not the title either.
            ClickTitleBar(app, 118);
            ClickTitleBar(app, 60);
            Assert.False(clickedPosition.Opened);
        });

        Assert.Empty(written);

        Run(file, 120, 12, (_, window) => window.WriteRaw = written.Add, (app, _) =>
        {
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);
            ClickTitleBar(app, 2);
            dialog.Finish();
        });

        Assert.Equal(new[] { Osc52.Build(FirstPathRow(file.Path)) }, written);
    }

    [Fact]
    public void The_glyph_after_the_name_is_clickable_and_the_space_after_it_is_not()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        TerminalScreen? first = null;
        bool glyphOpened = false;
        bool afterOpened = false;

        Run(file, 120, 12, (app, window) =>
        {
            first = TerminalHarness.Snapshot(app, window, 120, 12);
            using (var glyph = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null))
            {
                // The name is at columns 0 to 7, the space at 8 and the glyph at 9.
                ClickTitleBar(app, 9);
                glyphOpened = glyph.Opened;
            }

            using var after = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            ClickTitleBar(app, 10);
            afterOpened = after.Opened;
        });

        Assert.NotNull(first);
        Assert.StartsWith("notes.md ▾", first.Text(0), StringComparison.Ordinal);
        Assert.True(glyphOpened, "a click on the glyph opens the menu");
        Assert.False(afterOpened, "a click on the space after the glyph does not");
    }

    [Fact]
    public void A_button_release_on_the_title_does_not_open_the_menu_only_the_click_does()
    {
        // A terminal's click arrives as a release and then a click. Opening on both opened the menu a second time after it closed.
        OpenedFile file = Opened("notes.md", PathNotes);

        Run(file, 120, 12, (app, _) =>
        {
            using var dialog = new DialogWatch(app, "the file path menu", view => view is CommandPaletteDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonReleased, ScreenPosition = new(2, 0) });
            app.LayoutAndDraw();
            Assert.False(dialog.Opened);
        });
    }

    // A left click on the title bar's row, at a column, through the application's mouse routing.
    private static void ClickTitleBar(IApplication app, int column)
    {
        app.Mouse.RaiseMouseEvent(new Mouse { Flags = MouseFlags.LeftButtonClicked, ScreenPosition = new(column, 0) });
        app.LayoutAndDraw();
    }
}
