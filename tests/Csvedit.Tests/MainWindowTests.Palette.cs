using Csvedit.Tui;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;

namespace Csvedit.Tests;

/// <summary>
/// The command palette of the window: Ctrl+F1 opens it over the grid, listing the grid's commands with their keys, and Esc closes it. The palette
/// dialog is found by its title (the palette's dialog type is internal to Shared.Tui), and its rows are read from the screen while it is open.
/// </summary>
public sealed partial class MainWindowTests
{
    // A taller window shows all 45 commands, plus Edit skipped lines when the layout skips lines.
    private const int PaletteHeight = 49;

    [Fact]
    public void Ctrl_F1_opens_the_palette_listing_the_grid_commands_with_their_keys_and_Esc_closes_it()
    {
        OpenedCsv file = Opened("data.csv", Small);
        TerminalScreen? open = null;

        Session session = Run(file, Width, PaletteHeight, (app, window) =>
        {
            using var palette = WatchPalette(app, window, screen => open = screen);
            app.Keyboard.RaiseKeyDownEvent(CommandPalette.OpenKey);
            palette.Finish();
        });

        Assert.NotNull(open);
        // Every command is on a row of the palette with its key's text.
        foreach (PaletteCommand command in CsveditHints.GridCommands())
        {
            Assert.Contains(
                Enumerable.Range(0, PaletteHeight),
                row => open.Text(row).Contains(command.Name, StringComparison.Ordinal) && open.Text(row).Contains(command.KeyText, StringComparison.Ordinal));
        }

        // The first command is highlighted while focus is in the filter.
        Assert.NotEqual(open.At("Next cell").Foreground, open.At("Tab").Foreground);
        Assert.Equal(open.At("Next cell").Background, open.At("Tab").Background);

        // Esc closes the palette, and the window is still there with its cursor where it was.
        Assert.Equal("row 1 / 3  col 1 / 3", WindowFixture.MessagePosition(session.Screens[^1].Line(PaletteHeight - 2)));
        Assert.False(session.Editor.IsDirty);
        Assert.Equal(0, session.Host.QuitCount);
    }

    [Fact]
    public void The_palette_lists_45_commands_and_46_when_the_layout_skips_lines()
    {
        Assert.Equal(45, CsveditHints.GridCommands().Count);
        Assert.Equal(46, CsveditHints.GridCommands(skippedLines: true).Count);
    }

    [Fact]
    public void Edit_skipped_lines_is_listed_in_the_palette_only_when_the_layout_skips_lines()
    {
        Assert.DoesNotContain(CsveditHints.GridCommands(), command => command.Name == "Edit skipped lines");
        PaletteCommand skipped = Assert.Single(CsveditHints.GridCommands(skippedLines: true), command => command.Name == "Edit skipped lines");
        Assert.Equal(MainWindow.EditSkippedKey, skipped.Key);
    }

    // Watches for the palette: its dialog is the one titled Commands. While it is open the screen is read, then Esc closes it, unless the
    // action has already closed it, so that a failing test never leaves the dialog open.
    private static DialogWatch WatchPalette(IApplication app, MainWindow window, Action<TerminalScreen> whileOpen) =>
        new(app, "the command palette", view => view is CommandPaletteDialog, dialog =>
        {
            try
            {
                whileOpen(TerminalHarness.Snapshot(app, window, Width, PaletteHeight));
            }
            finally
            {
                if (app.TopRunnableView == dialog)
                {
                    app.Keyboard.RaiseKeyDownEvent(Key.Esc);
                }

                if (app.TopRunnableView == dialog && dialog is IRunnable runnable)
                {
                    app.RequestStop(runnable);
                }
            }
        });
}
