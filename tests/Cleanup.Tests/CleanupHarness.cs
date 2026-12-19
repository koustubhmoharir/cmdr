using System.Runtime.ExceptionServices;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cleanup.Tests;

/// <summary>The Terminal.Gui tests run one at a time, as the other projects' do.</summary>
[CollectionDefinition("Terminal GUI", DisableParallelization = true)]
public sealed class TerminalGuiCollection
{
}

/// <summary>
/// Runs a view in a Terminal.Gui application with the ANSI driver. The steps run on the application's thread, one after another, each followed by a
/// layout and a draw, and the drawn cells are read back after each step. Steps send real keys and mouse events through the application.
/// </summary>
internal static class CleanupHarness
{
    /// <summary>
    /// Lays out and draws the view at a size, then runs each step and draws again. Returns one screen after the first draw and one after each step,
    /// in order. An exception in a step is rethrown after the application has stopped.
    /// </summary>
    public static List<Screen> Run(View content, int width, int height, params Action<IApplication>[] steps)
    {
        content.X = 0;
        content.Y = 0;
        content.Width = Dim.Fill();
        content.Height = Dim.Fill();
        var window = new Window { X = 0, Y = 0, Width = width, Height = height, BorderStyle = LineStyle.None };
        window.Add(content);

        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, height);
        var screens = new List<Screen>();
        Exception? failure = null;
        app.AddTimeout(TimeSpan.FromMilliseconds(100), () =>
        {
            try
            {
                app.LayoutAndDraw();
                screens.Add(Capture(app, content, width, height));
                foreach (Action<IApplication> step in steps)
                {
                    step(app);
                    app.LayoutAndDraw();
                    screens.Add(Capture(app, content, width, height));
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

    private static Screen Capture(IApplication app, View content, int width, int height)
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

        return new Screen(cells, content.GetAttributeForRole(VisualRole.Focus), content.GetAttributeForRole(VisualRole.Normal));
    }
}

/// <summary>The drawn cells of a screen, with the focus and normal attributes of the view that was drawn.</summary>
internal sealed record Screen(IReadOnlyList<(string Grapheme, Attribute Attribute)[]> Cells, Attribute Focus, Attribute Normal)
{
    /// <summary>The text of a row, with trailing spaces trimmed. Columns of the text are the cell indices, for single-column text.</summary>
    public string Text(int row) => string.Concat(Cells[row].Select(cell => cell.Grapheme)).TrimEnd();

    /// <summary>The index of the first row whose text contains the text. Fails the test when there is none.</summary>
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

    /// <summary>The attribute of the first cell of the text, in the first row that contains it.</summary>
    public Attribute At(string text)
    {
        int row = RowOf(text);
        int column = Columns(row).IndexOf(text, StringComparison.Ordinal);
        return Cells[row][column].Attribute;
    }

    /// <summary>The column index of the first cell of the text, in the first row that contains it.</summary>
    public int ColumnOf(string text)
    {
        int row = RowOf(text);
        return Columns(row).IndexOf(text, StringComparison.Ordinal);
    }

    // The text of a row as one character per cell, so that a column index is a cell index.
    private string Columns(int row) => string.Concat(Cells[row].Select(cell => cell.Grapheme));
}
