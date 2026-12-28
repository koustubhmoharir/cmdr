using Mdedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Mdedit.Tests;

/// <summary>
/// The file path menu of the window: the palette's Copy file path… asks the host for it in every mode. The keys that once ran it and opened the
/// palette (Shift+F1 and Ctrl+F1) do nothing and type nothing.
/// </summary>
public sealed partial class MainWindowTests
{
    private const string PathNotes = "# Title\n\nSome text.\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Shift_F1_and_Ctrl_F1_do_nothing_and_type_nothing(bool edit)
    {
        OpenedFile file = Opened("notes.md", PathNotes);
        var handled = new List<bool>();

        Session session = Run(file, 40, 12, (app, window) =>
        {
            if (edit) window.NewKeyDownEvent(MainWindow.ModeKey);
            using var palette = WatchPalette(app, _ => { });
            handled.Add(window.NewKeyDownEvent(Key.F1.WithShift));
            handled.Add(window.NewKeyDownEvent(Key.F1.WithCtrl));
            Assert.False(palette.Opened);
        });

        Assert.Equal([false, false], handled);
        Assert.Equal(PathNotes, session.Window.Editor.Buffer.Text);
        Assert.Equal(0, session.Host.FilePathCount);
    }

    [Theory]
    [InlineData("view")]
    [InlineData("edit")]
    [InlineData("read")]
    public void Copy_file_path_of_the_palette_asks_the_host_for_the_menu(string mode)
    {
        OpenedFile file = Opened("notes.md", PathNotes);

        Session session = Run(file, 40, 12, (app, window) =>
        {
            if (mode == "edit") window.NewKeyDownEvent(MainWindow.ModeKey);
            if (mode == "read") window.NewKeyDownEvent(MainWindow.ReadKey);
            using var palette = WatchPalette(app, dialog =>
            {
                dialog.Filter.Text = "Copy file path";
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            window.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.Equal(1, session.Host.FilePathCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ctrl_P_opens_the_palette_from_the_text_and_from_the_search_field(bool edit)
    {
        OpenedFile file = Opened("notes.md", PathNotes);

        Run(file, 60, 12, (app, window) =>
        {
            if (edit) window.NewKeyDownEvent(MainWindow.ModeKey);
            using (var palette = WatchPalette(app, _ => app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl)))
            {
                app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
                palette.Finish();
            }

            app.Keyboard.RaiseKeyDownEvent(Key.F.WithCtrl);
            using (var fromField = WatchPalette(app, _ => { }))
            {
                app.Keyboard.RaiseKeyDownEvent(Key.P.WithCtrl);
                fromField.Finish();
            }
        });
    }
}
