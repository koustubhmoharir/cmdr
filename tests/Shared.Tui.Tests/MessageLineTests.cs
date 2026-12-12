using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Shared.Tui.Tests;

/// <summary>
/// The message line's drawing, with and without a right part (see <see cref="MessageLine.SetPosition"/>), and the layout arithmetic it shares
/// with the other lines that have one (<see cref="RightPartLayout"/>).
/// </summary>
[Collection("Terminal GUI")]
public sealed class MessageLineTests
{
    // Draws the line in a window of the given width and returns its row as the driver holds it.
    private static string Draw(int width, Action<MessageLine> setup)
    {
        using IApplication app = Application.Create();
        app.Init("ansi");
        app.Driver!.SetScreenSize(width, 1);
        using var window = new Window { BorderStyle = LineStyle.None, Width = Dim.Fill(), Height = Dim.Fill() };
        var line = new MessageLine { X = 0, Y = 0, Width = Dim.Fill(), Height = 1 };
        setup(line);
        window.Add(line);
        string row = string.Empty;
        app.AddTimeout(TimeSpan.FromMilliseconds(20), () =>
        {
            app.LayoutAndDraw();
            row = string.Concat(Enumerable.Range(0, width).Select(c => app.Driver!.Contents![0, c].Grapheme));
            app.RequestStop(window);
            return false;
        });
        app.Run(window);
        return row;
    }

    [Fact]
    public void Without_a_right_part_the_status_fills_the_row_as_before()
    {
        Assert.Equal("status    ", Draw(10, line => line.SetStatus("status")));
    }

    [Fact]
    public void The_right_part_is_at_the_right_edge_and_the_status_keeps_the_left()
    {
        Assert.Equal("status".PadRight(18) + "All  3 lines", Draw(30, line => { line.SetStatus("status"); line.SetPosition("All  3 lines"); }));
    }

    [Fact]
    public void The_status_is_cut_with_a_gap_of_two_columns_before_the_right_part()
    {
        // Width 20, right part 6 columns: the status has 20 - 6 - 2 = 12 columns, the last one an ellipsis, then the gap.
        Assert.Equal("0123456789a…  [view]", Draw(20, line => { line.SetStatus("0123456789abcdef"); line.SetPosition("[view]"); }));
    }

    [Fact]
    public void The_right_part_stays_while_a_message_is_shown()
    {
        string row = Draw(30, line => { line.SetPosition("Top"); line.ShowMessage("Copied", error: false); });
        Assert.StartsWith("Copied", row);
        Assert.EndsWith("Top", row);
    }

    [Fact]
    public void A_right_part_wider_than_half_the_line_is_cut_to_half_the_width()
    {
        string row = Draw(10, line => line.SetPosition("0123456789abcdef"));
        Assert.Equal(10, row.Length);
        Assert.EndsWith("0123…", row);
        Assert.Equal(5, row.TrimStart().Length);
    }

    [Theory]
    [InlineData(20, "abc", 15, "abc", 17)]
    [InlineData(20, "", 20, "", 20)]
    [InlineData(10, "0123456789", 3, "0123…", 5)]
    [InlineData(1, "abc", 1, "", 1)]
    [InlineData(0, "abc", 0, "", 0)]
    public void The_layout_gives_the_left_text_the_columns_the_right_part_and_gap_leave(int width, string right, int left, string cut, int start)
    {
        RightPartLayout layout = RightPartLayout.For(width, right);
        Assert.Equal(left, layout.LeftWidth);
        Assert.Equal(cut, layout.Right);
        Assert.Equal(start, layout.RightStart);
    }
}
