using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Csvedit.Tests;

/// <summary>
/// The keys that the workspace shows in a tab: Ctrl+O asks the host to browse for a file (named <c>^O Browse</c> in the hints and
/// <c>Browse files</c> in the palette), and the palette's Copy file path… asks the workspace for its menu.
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
    public void Copy_file_path_of_the_palette_asks_the_host_for_the_menu_and_Shift_F1_and_Ctrl_F1_do_nothing()
    {
        OpenedCsv file = Opened("data.csv", Small);
        var handled = new List<bool>();

        Session session = Run(file, Width, Height, (app, window) =>
        {
            handled.Add(window.NewKeyDownEvent(Key.F1.WithShift));
            handled.Add(window.NewKeyDownEvent(Key.F1.WithCtrl));
            using var palette = new DialogWatch(app, "the command palette", view => view is CommandPaletteDialog, _ =>
            {
                foreach (char letter in "Copy file path") app.Keyboard.RaiseKeyDownEvent(new Key(letter));
                app.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            window.NewKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.Equal([false, false], handled);
        Assert.Equal(1, session.Host.FilePathCount);
        Assert.False(session.Editor.IsDirty);
    }
}
