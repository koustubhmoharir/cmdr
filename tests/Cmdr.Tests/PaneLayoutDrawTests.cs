using Cmdr.Core.Session;
using Cmdr.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.Views;
using static Cmdr.Tests.LayoutRig;

namespace Cmdr.Tests;

/// <summary>
/// The panes' headers, the divider between the list and the details, and the junctions where the divider meets the headers, as they are
/// drawn; and a press on each header, which focuses its pane.
/// </summary>
[Collection("Terminal GUI")]
public sealed class PaneLayoutDrawTests
{
    private const int Width = 120;
    private const int Height = 40;

    // The list is 40% of the width, at least 32 columns: its header ends at 47, the divider is column 48, and the details start at 49.
    private const int Divider = 48;
    private const int DetailsStart = 49;

    [Fact]
    public void Run_mode_draws_the_three_headers_the_divider_and_both_junctions()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            CommandListSource source = Field<CommandListSource>(controller, "_source");
            int top = TopRows(source);

            Assert.StartsWith("── Commands ", RowText(app, 0), StringComparison.Ordinal);
            Assert.Equal("─", CellText(app, 0, DetailsStart));
            Assert.Equal("┬", CellText(app, 0, Divider));
            for (int row = 1; row < top; row++)
            {
                Assert.Equal("│", CellText(app, row, Divider));
            }

            Assert.Equal("┴", CellText(app, top, Divider));
            Assert.StartsWith("── Output", RowText(app, top).TrimStart(), StringComparison.Ordinal);

            // The divider, its junctions and the headers' rules are drawn in one colour.
            var rule = CellAttribute(app, 0, 0);
            Assert.Equal(rule, CellAttribute(app, 0, Divider));
            Assert.Equal(rule, CellAttribute(app, 1, Divider));
            Assert.Equal(rule, CellAttribute(app, top, Divider));
        });
    }

    [Fact]
    public void Edit_mode_draws_the_divider_down_to_the_last_pane_row_and_no_junction_below_the_headers()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            Assert.True(controller.OnGlobalKey(Key.E.WithCtrl));
            app.LayoutAndDraw();

            Assert.Equal("┬", CellText(app, 0, Divider));
            for (int row = 1; row <= Height - 3; row++)
            {
                Assert.Equal("│", CellText(app, row, Divider));
            }

            // The message line is the row under the last pane row: the divider stops above it.
            Assert.NotEqual("│", CellText(app, Height - 2, Divider));
            Assert.Equal(0, CountOf(app, "┴"));
        });
    }

    [Fact]
    public void Maximized_output_draws_no_divider_and_no_junction()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            Assert.True(controller.OnGlobalKey((Key)'='));
            app.LayoutAndDraw();

            Assert.StartsWith("── Output", RowText(app, 0), StringComparison.Ordinal);
            Assert.Equal("─", CellText(app, 0, Divider));
            Assert.Equal(0, CountOf(app, "┬"));
            Assert.Equal(0, CountOf(app, "┴"));
            Assert.Equal(0, CountOf(app, "│"));
        });
    }

    [Fact]
    public void A_press_on_each_header_focuses_its_pane()
    {
        using TempSession temp = TempSession.Sample();

        Run(temp, Width, Height, (app, controller) =>
        {
            CommandListView list = Field<CommandListView>(controller, "_list");
            DetailsView details = Field<DetailsView>(controller, "_details");
            PaneHeader detailsHeader = Field<PaneHeader>(controller, "_detailsHeader");
            PaneHeader outputHeader = Field<PaneHeader>(controller, "_outputHeader");
            PaneHeader listHeader = Field<PaneHeader>(controller, "_listHeader");
            list.SetFocus();
            app.LayoutAndDraw();

            System.Drawing.Rectangle screen = detailsHeader.FrameToScreen();
            Click(app, screen.X + 5, screen.Y);
            Assert.True(details.HasFocus);
            Assert.False(list.HasFocus);

            screen = outputHeader.FrameToScreen();
            Click(app, screen.X + 5, screen.Y);
            Assert.True(Field<OutputView>(controller, "_output").HasFocus);

            screen = listHeader.FrameToScreen();
            Click(app, screen.X + 5, screen.Y);
            Assert.True(list.HasFocus);
        });
    }

    /// <summary>The height of the top row in run mode, as the layout sets it: the header and the list's lines, within the minimum and 60% of the window.</summary>
    private static int TopRows(CommandListSource source) => Math.Min(Math.Max(4, source.Count + 1), Height * 60 / 100);

    /// <summary>How many cells of the screen show the grapheme.</summary>
    private static int CountOf(IApplication app, string grapheme)
    {
        int count = 0;
        for (int row = 0; row < Height; row++)
        {
            for (int column = 0; column < Width; column++)
            {
                if (CellText(app, row, column) == grapheme)
                {
                    count++;
                }
            }
        }

        return count;
    }
}
