using Mdedit.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The file path key of the window, in both modes: Shift+F1 is not taken by the window, so the tab takes it and shows the file path menu, and the
/// key is not typed into the text in edit mode. The palette's File path entry sends that key.
/// </summary>
public sealed partial class MainWindowTests
{
    private const string PathNotes = "# Title\n\nSome text.\n";

    [Fact]
    public void Shift_F1_in_view_mode_is_not_taken_by_the_window_so_the_tab_can_take_it()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        bool handled = true;

        Session session = Run(file, 40, 12, (_, window) => handled = window.NewKeyDownEvent(MainWindow.FilePathKey));

        Assert.False(handled);
        Assert.Equal(PathNotes, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void Shift_F1_in_edit_mode_is_not_taken_by_the_window_and_is_not_typed_into_the_text()
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        bool handled = true;

        Session session = Run(
            file,
            40,
            12,
            (_, window) => window.NewKeyDownEvent(MainWindow.ModeKey),
            (_, window) => handled = window.NewKeyDownEvent(MainWindow.FilePathKey));

        Assert.False(handled);
        Assert.Equal(PathNotes, session.Window.Editor.Buffer.Text);
    }

    [Fact]
    public void The_palette_File_path_entry_sends_the_key_that_the_tab_takes()
    {
        Assert.Contains(
            MdeditHints.ViewCommands(onLink: false, inTable: false),
            command => command.Name == "File path" && command.Key == MainWindow.FilePathKey);
        Assert.Contains(
            MdeditHints.ReadCommands(onLink: false, inTable: false),
            command => command.Name == "File path" && command.Key == MainWindow.FilePathKey);
    }
}
