using System.Text;
using Mdedit.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// Going to a line and a column from outside the window (the browser's content find, through the line navigation of the editor), in view mode, in edit
/// mode, and before the view's first layout, when the place is kept until the layout takes it.
/// </summary>
public sealed partial class MainWindowTests
{
    [Fact]
    public void GoToLine_in_view_mode_puts_the_cursor_on_the_line_and_column_and_shows_the_line()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(file, 40, 12, (_, window) => window.GoToLine(12, 2));

        // The list marker is not rendered text, so the cursor is on the first rendered character of the item, as Ctrl+G puts it.
        Assert.Equal(Index(Lined, "item a"), session.Window.View.CursorOffset);
        Assert.True(session.Screens[^1].RowOf("item a") >= 0, "the line must be on screen");
    }

    [Fact]
    public void GoToLine_in_edit_mode_puts_the_editor_caret_on_the_line_and_column()
    {
        OpenedFile file = Opened("notes.md", Lined);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.GoToLine(12, 2));

        Assert.True(session.Window.InEditMode);
        Assert.Equal(Index(Lined, "item a"), session.Window.Editor.CaretOffset);
        Assert.True(session.Screens[^1].RowOf("item a") >= 0, "the line must be on screen");
    }

    [Fact]
    public void GoToLine_clamps_the_line_to_the_document_and_the_column_to_its_line_in_edit_mode()
    {
        OpenedFile file = Opened("notes.md", Unterminated);

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(Key.E.WithCtrl),
            (_, window) => window.GoToLine(99, 500),
            (_, window) => Assert.Equal(Unterminated.Length, window.Editor.CaretOffset),
            (_, window) => window.GoToLine(0, -3));

        Assert.Equal(0, session.Window.Editor.CaretOffset);
    }

    [Fact]
    public void GoToLine_before_the_first_layout_is_kept_and_taken_by_the_first_layout_in_view_mode()
    {
        OpenedFile file = Opened("notes.md", Lined);
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(40, 12);
        var host = new FakeEditorHost(app);
        using var window = new MainWindow(file, host, (_, _) => () => { }, display: NoLineNumbers());
        host.Window = window;
        window.ShowEditableView();
        window.ActivateSession();

        // The window has no width yet, so the view has no layout: the place waits for the first one.
        Assert.Equal(0, window.View.Viewport.Width);
        window.GoToLine(12, 2);
        int caret = -1;
        TerminalHarness.RunWindow(app, window, 40, 12, () => caret = window.View.CursorOffset);

        Assert.Equal(Index(Lined, "item a"), caret);
    }
}
