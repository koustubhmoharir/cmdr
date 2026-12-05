using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tests;

/// <summary>The Terminal.Gui tests run one at a time, as the Logvu and Cmdr tests do.</summary>
[CollectionDefinition("Terminal GUI", DisableParallelization = true)]
public sealed class TerminalGuiCollection
{
}

/// <summary>
/// Runs a window in the application's loop with the ANSI driver, and reads the drawn cells back after each step. The steps run on the
/// application's thread, one after another, each followed by a layout and a draw.
/// </summary>
internal static class TerminalHarness
{
    /// <summary>
    /// Lays out and draws the window at a size, then runs each step and draws again. Returns one screen after the first draw and one after each
    /// step, in order. An exception in a step is rethrown after the application has stopped.
    /// </summary>
    /// <param name="app">The initialised application the window runs in.</param>
    /// <param name="window">The window. It is sized to the screen.</param>
    /// <param name="width">The screen width in columns.</param>
    /// <param name="height">The screen height in rows.</param>
    /// <param name="steps">The steps, run in order.</param>
    public static List<TerminalScreen> RunWindow(IApplication app, Window window, int width, int height, params Action[] steps)
    {
        window.X = 0;
        window.Y = 0;
        window.Width = width;
        window.Height = height;

        var screens = new List<TerminalScreen>();
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                screens.Add(Capture(app, width, height));
                foreach (Action step in steps)
                {
                    step();
                    app.LayoutAndDraw();
                    screens.Add(Capture(app, width, height));
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                app.RequestStop(window);
            }

            return false;
        });
        app.Run(window);

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return screens;
    }

    /// <summary>The cells the driver holds now, row by row. The caller lays out and draws first.</summary>
    /// <param name="app">The application whose driver holds the cells.</param>
    /// <param name="width">The screen width in columns.</param>
    /// <param name="height">The screen height in rows.</param>
    internal static TerminalScreen Capture(IApplication app, int width, int height)
    {
        var driver = app.Driver!;
        var cells = new List<(string Grapheme, Attribute Attribute)[]>(height);
        for (int r = 0; r < height; r++)
        {
            var row = new (string, Attribute)[width];
            for (int c = 0; c < width; c++)
            {
                row[c] = (driver.Contents![r, c].Grapheme, driver.Contents[r, c].Attribute ?? default);
            }

            cells.Add(row);
        }

        return new TerminalScreen(cells);
    }
}

/// <summary>The drawn cells of a screen: each cell's grapheme and attribute, row by row.</summary>
/// <param name="Cells">The cells, row by row.</param>
internal sealed record TerminalScreen(IReadOnlyList<(string Grapheme, Attribute Attribute)[]> Cells)
{
    /// <summary>The text of a row, with trailing spaces trimmed.</summary>
    public string Text(int row) => string.Concat(Cells[row].Select(cell => cell.Grapheme)).TrimEnd();

    /// <summary>The index of the first row whose text contains <paramref name="text"/>. Fails the test when there is none.</summary>
    public int RowOf(string text)
    {
        for (int row = 0; row < Cells.Count; row++)
        {
            if (Text(row).Contains(text, StringComparison.Ordinal))
            {
                return row;
            }
        }

        Assert.Fail($"No row contains '{text}'. Rows:\n{string.Join("\n", Enumerable.Range(0, Cells.Count).Select(Text))}");
        return -1;
    }

    /// <summary>The attribute of the first cell of <paramref name="text"/> in the first row that contains it.</summary>
    public Attribute At(string text)
    {
        int row = RowOf(text);
        int column = Text(row).IndexOf(text, StringComparison.Ordinal);
        return Cells[row][column].Attribute;
    }
}
