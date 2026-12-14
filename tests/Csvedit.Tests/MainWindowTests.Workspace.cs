using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

/// <summary>
/// The keys that the workspace shows in a tab: Ctrl+O asks the host to browse for a file (named <c>^O Browse</c> in the hints and
/// <c>Browse files</c> in the palette), and Shift+F1 is not the window's, so the window passes it on to the workspace.
/// </summary>
public sealed partial class MainWindowTests
{
    [Fact]
    public void The_hints_line_names_Ctrl_O_as_Browse()
    {
        OpenedCsv file = Opened("data.csv", Small);

        // Wide enough for the left group of the hints, which is cut at the window's width.
        TerminalScreen screen = Run(file, 120, Height).Screens[0];

        Assert.Contains("^O Browse", screen.Text(HintsRow), StringComparison.Ordinal);
        Assert.DoesNotContain("^O Open", screen.Text(HintsRow), StringComparison.Ordinal);
    }

    [Fact]
    public void The_palette_names_Ctrl_O_as_Browse_files()
    {
        OpenedCsv file = Opened("data.csv", Small);
        TerminalScreen? open = null;

        Run(file, Width, PaletteHeight, (app, window) =>
        {
            using var palette = WatchPalette(app, window, screen => open = screen);
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotNull(open);
        Assert.Contains(
            Enumerable.Range(0, PaletteHeight),
            row => open.Text(row).Contains("Browse files", StringComparison.Ordinal) && open.Text(row).Contains("^O", StringComparison.Ordinal));
        Assert.DoesNotContain(
            Enumerable.Range(0, PaletteHeight),
            row => open.Text(row).Contains("Open file", StringComparison.Ordinal));
    }

    [Fact]
    public void Ctrl_O_asks_the_host_to_browse_and_the_document_stays_as_it_is()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(file, Width, Height, (_, window) => window.NewKeyDownEvent(Key.O.WithCtrl));

        Assert.Equal(1, session.Host.BrowseCount);
        Assert.Equal(0, session.Host.QuitCount);
        Assert.False(session.Editor.IsDirty);
    }

    [Fact]
    public void Ctrl_O_with_unsaved_changes_asks_the_host_to_browse_and_writes_nothing()
    {
        OpenedCsv file = Opened("data.csv", Small);

        Session session = Run(
            file,
            Width,
            Height,
            (_, window) =>
            {
                window.Document.Edit(o => o.SetCells(0, 0, [["changed"]]));
                window.DocumentChanged();
            },
            (_, window) => window.NewKeyDownEvent(Key.O.WithCtrl));

        Assert.Equal(1, session.Host.BrowseCount);
        Assert.True(session.Editor.IsDirty);
        Assert.Equal(Small, File.ReadAllText(file.Path));
    }

    [Fact]
    public void Shift_F1_is_not_taken_by_the_window_so_the_workspace_shows_the_file_path()
    {
        OpenedCsv file = Opened("data.csv", Small);
        bool handled = true;

        Run(file, Width, Height, (_, window) => handled = window.NewKeyDownEvent(MainWindow.FilePathKey));

        Assert.False(handled);
    }
}
