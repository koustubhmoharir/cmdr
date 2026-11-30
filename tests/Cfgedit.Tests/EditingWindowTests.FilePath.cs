using Cfgedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Cfgedit.Tests;

/// <summary>
/// The File path dialog of the window: Shift+F1 and a left click on the clickable title (the file name and the ▾ glyph) open it, Enter copies the first row
/// (the absolute path) with OSC 52 and says so, Esc copies nothing, Shift+F1 does nothing in an open field, Shift+F1 is not the F1 help, and a click on the
/// top border outside the clickable title does nothing.
/// </summary>
public sealed partial class EditingWindowTests
{
    private const string PathDocument = "{\n  \"a\": \"x\"\n}";

    // The first row of the dialog: the absolute path with "/" as the separator. The temp folder is in no git repository and not under the folder the
    // tests run in, so the relative rows are not offered.
    private static string FirstPathRow(string path) => Path.GetFullPath(path).Replace('\\', '/');

    [Fact]
    public void Shift_F1_opens_the_file_path_dialog_and_Enter_copies_the_first_row_and_says_so()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();
        Session session = Run(file, 100, 24, null, null, (app, w) =>
        {
            w.WriteRaw = written.Add;
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
        });

        string expected = FirstPathRow(file.Path);
        Assert.Equal(new[] { Osc52.Build(expected) }, written);
        Assert.Equal(MainWindow.CopiedFile(expected), session.Screens[^1].Text(22));
    }

    [Fact]
    public void Esc_in_the_file_path_dialog_copies_nothing()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();

        Run(file, 100, 24, null, null, (app, w) =>
        {
            w.WriteRaw = written.Add;
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            dialog.Finish();
        });

        Assert.Empty(written);
    }

    [Fact]
    public void A_left_click_on_the_file_name_in_the_top_border_opens_the_dialog()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();

        Run(file, 100, 24, null, null, (app, w) =>
        {
            w.WriteRaw = written.Add;
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Enter), null);

            // The title starts two columns in on the top border row, and the file name is "app.json".
            ClickScreen(app, 3, 0);
            dialog.Finish();
        });

        Assert.Equal(new[] { Osc52.Build(FirstPathRow(file.Path)) }, written);
    }

    [Fact]
    public void A_click_on_the_top_border_beside_the_file_name_or_on_the_body_does_not_open_the_dialog()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Run(file, 100, 24, null, null, (app, _) =>
        {
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            ClickScreen(app, 40, 0);
            ClickScreen(app, 0, 0);
            ClickScreen(app, 3, 5);
            Assert.False(dialog.Opened);
        });
    }

    [Fact]
    public void Shift_F1_does_nothing_while_an_inline_field_is_open()
    {
        OpenedFile file = Open("app.json", PathDocument);
        var written = new List<string>();

        Run(file, 100, 24, null, null, (app, w) =>
        {
            w.WriteRaw = written.Add;

            // Down to the value of "a", then Enter opens its field.
            Keys(w, Key.CursorDown, Key.Enter);
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            w.NewKeyDownEvent(MainWindow.FilePathKey);
            Assert.False(dialog.Opened);
        });

        Assert.Empty(written);
    }

    [Fact]
    public void Shift_F1_is_not_the_F1_help()
    {
        OpenedFile file = Open("app.json", PathDocument);

        Run(file, 100, 24, null, null, (app, w) =>
        {
            using var help = new DialogWatch(app, "the help", view => view is HelpDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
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

        Run(file, 100, 24, null, null, (app, w) =>
        {
            first = TerminalHarness.Snapshot(app, w, 100, 24);
            using (var glyph = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null))
            {
                // The name is at columns 2 to 9, the space at 10 and the glyph at 11: the glyph is the last clickable column.
                ClickScreen(app, 11, 0);
                glyphOpened = glyph.Opened;
            }

            using var format = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
            ClickScreen(app, 13, 0);
            formatOpened = format.Opened;
        });

        Assert.NotNull(first);
        Assert.Contains("app.json ▾ [jsonc]", first.Text(0), StringComparison.Ordinal);
        Assert.True(glyphOpened, "a click on the glyph opens the dialog");
        Assert.False(formatOpened, "a click on the format does not");
    }

    [Fact]
    public void A_button_release_on_the_file_name_does_not_open_the_dialog_only_the_click_does()
    {
        // A terminal's click arrives as a release and then a click. Opening on both opened the dialog a second time after it closed.
        OpenedFile file = Open("app.json", PathDocument);

        Run(file, 100, 24, null, null, (app, _) =>
        {
            using var dialog = new DialogWatch(app, "the file path dialog", view => view is FilePathDialog, view => app.Keyboard.RaiseKeyDownEvent(Key.Esc), null);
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
