using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Shared.Tui.Grid;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

[Collection("Terminal GUI")]
public sealed class MouseTests
{
    // The text at (0, 0) to (13, 3), the grid at (30, 0).
    private static readonly string Pad = PadRig.Text(
        PadRig.Note(0, 0, "one two\nthree", more: ",w=14"),
        PadRig.Table(30, 0, "4,4", "|a |b", "|c |d"));

    [Fact]
    public void A_click_elsewhere_writes_an_open_caption_and_then_moves_the_cursor()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            rig.Type("Clicked");
            rig.Click(31, 1);
            Assert.Equal("Clicked", rig.Pad.Blocks[0].Caption);
            Assert.Empty(rig.Window.SubViews.OfType<CellField>());
            Assert.Equal(rig.Pad.Blocks[1].Id, Assert.IsType<OnBlockCursor>(rig.Cursor).Block);
            yield break;
        }
    }

    [Fact]
    public void A_click_that_closes_a_scrolled_caption_goes_to_what_was_under_the_pointer()
    {
        string lines = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"* item {i}"));
        PadRig.Run(PadRig.Text($".Tall\n[x=0,y=10]\n{lines}"), Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter);
            for (int i = 0; i < 25; i++)
            {
                rig.Press(Key.CursorDown);
            }

            rig.Press(Key.F2);
            rig.Type("Top");
            PadPoint origin = rig.Window.Canvas.Origin;
            Assert.Equal(10, origin.Y);

            // The third item, which shows on the fourth row of the canvas now.
            rig.Click(4, 13);
            Assert.Equal("Top", rig.Pad.Blocks[0].Caption);
            Assert.Equal(origin, rig.Window.Canvas.Origin);
            Assert.Equal(2, Assert.IsType<ItemCursor>(rig.Cursor).Item);
            yield break;
        }
    }

    [Fact]
    public void The_wheel_does_nothing_while_a_caption_is_open()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            PadPoint origin = rig.Window.Canvas.Origin;
            rig.Mouse(MouseFlags.WheeledDown, 31, 6);
            rig.Mouse(MouseFlags.WheeledRight, 31, 6);
            Assert.Equal(origin, rig.Window.Canvas.Origin);
            Assert.Single(rig.Window.SubViews.OfType<CellField>());
            yield break;
        }
    }

    [Fact]
    public void A_caption_opens_from_the_menu_of_a_block_and_keeps_the_focus()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Menu(() => rig.Mouse(MouseFlags.RightButtonClicked, 5, 1), "Caption".Select(c => new Key(c)).Append(Key.Enter).ToArray());
            CellField field = rig.Window.SubViews.OfType<CellField>().Single();
            Assert.True(field.HasFocus);
            rig.Type("Menu");
            rig.Press(Key.Enter);
            Assert.Equal("Menu", rig.Pad.Blocks[0].Caption);
            yield break;
        }
    }

    [Fact]
    public void A_held_arrow_goes_faster_on_the_canvas_only_and_one_press_a_single_cell()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Click(16, 1);
            rig.Press(Key.CursorRight);
            Assert.Equal(new CanvasCursor(new PadPoint(17, 1)), rig.Cursor);
            rig.Hold(Key.CursorRight);
            Assert.Equal(new CanvasCursor(new PadPoint(21, 1)), rig.Cursor);
            rig.Hold(Key.CursorDown);
            Assert.Equal(new CanvasCursor(new PadPoint(21, 3)), rig.Cursor);
            rig.Press(Key.CursorUp.WithAlt);
            Assert.Equal(new CanvasCursor(new PadPoint(21, 3)), rig.Cursor);
            rig.Hold(Key.CursorUp);
            rig.Hold(Key.CursorLeft);
            rig.Hold(Key.CursorLeft);
            Assert.Equal(new PadPoint(13, 1), Assert.IsType<EdgeCursor>(rig.Cursor).Cell);

            // A terminal that does not tell: every arrow is a fast one, and Alt goes one cell.
            rig.Window.ReportsHeldKeys = false;
            rig.Press(Key.CursorRight, Key.CursorRight);
            Assert.Equal(new CanvasCursor(new PadPoint(18, 1)), rig.Cursor);
            rig.Press(Key.CursorDown.WithAlt);
            Assert.Equal(new CanvasCursor(new PadPoint(18, 2)), rig.Cursor);
            yield break;
        }
    }

    [Fact]
    public void Clicks_go_onto_a_block_and_then_in_and_a_double_click_goes_all_the_way()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Click(36, 1);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            rig.Click(36, 1);
            Assert.True(rig.Cursor is GridCursor { Row: 0, Column: 1 });
            rig.Click(31, 3);
            Assert.True(rig.Cursor is GridCursor { Row: 1, Column: 0 });

            // The first of the two clicks goes onto the text block, the second in; no word is selected.
            rig.DoubleClick(6, 1);
            Assert.True(rig.Cursor is TextCursor { Offset: 5, Anchor: 5 });
            rig.DoubleClick(6, 1);
            Assert.True(rig.Cursor is TextCursor { Offset: 7, Anchor: 4 });

            rig.DoubleClick(32, 1);
            Assert.True(rig.Cursor is TextCursor { Place: { Kind: TextPlaceKind.Cell, Row: 0, Column: 0 }, Offset: 1 });
            yield break;
        }
    }

    [Fact]
    public void A_drag_moves_a_block_resizes_at_an_edge_selects_cells_and_moves_the_view_on_the_canvas()
    {
        PadRig.Run(Pad, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Drag(5, 1, (6, 2), (8, 4));
            Assert.Equal((3, 3), (rig.Pad.Blocks[0].X, rig.Pad.Blocks[0].Y));
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            rig.Press(Key.Z.WithCtrl);
            Assert.Equal((0, 0), (rig.Pad.Blocks[0].X, rig.Pad.Blocks[0].Y));

            rig.Drag(13, 1, (15, 1), (17, 1));
            Assert.Equal(18, rig.Pad.Blocks[0].Width);

            rig.Click(31, 1);
            rig.Click(31, 1);
            rig.Drag(31, 1, (36, 3));
            Assert.True(rig.Cursor is GridCursor { Row: 0, Column: 0, EndRow: 1, EndColumn: 1 });

            PadPoint origin = rig.Window.Canvas.Origin;
            string before = rig.Pad.Text;
            rig.Mouse(MouseFlags.LeftButtonPressed, 40, 6);
            Assert.Equal(new CanvasCursor(new PadPoint(40, 6)), rig.Cursor);
            rig.Mouse(MouseFlags.LeftButtonPressed | MouseFlags.PositionReport, 37, 5);
            Assert.Equal(new PadPoint(origin.X + 3, origin.Y + 1), rig.Window.Canvas.Origin);
            rig.Mouse(MouseFlags.LeftButtonReleased, 40, 6);
            Assert.Equal(before, rig.Pad.Text);
            Assert.False(rig.App.Mouse.IsGrabbed(rig.Window.Canvas));
            yield break;
        }
    }

    [Fact]
    public void The_wheel_moves_the_view_and_the_next_key_brings_the_cursor_back()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadCursor cursor = rig.Cursor;
            PadPoint origin = rig.Window.Canvas.Origin;
            for (int turn = 0; turn < 4; turn++)
            {
                rig.Mouse(MouseFlags.WheeledDown, 20, 5 + (3 * turn));
            }

            rig.Mouse(MouseFlags.WheeledDown | MouseFlags.Shift, 20, 15);
            Assert.Equal(new PadPoint(origin.X + 6, origin.Y + 12), rig.Window.Canvas.Origin);
            Assert.Equal(cursor, rig.Cursor);
            rig.Press(Key.Enter);
            Assert.InRange(rig.Editor.Layout.CursorCell.Y, rig.Window.Canvas.Origin.Y, rig.Window.Canvas.Origin.Y + 5);
            yield break;
        }
    }

    [Fact]
    public void A_double_click_on_the_canvas_and_a_right_click_open_menus()
    {
        PadRig.Run(Pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Menu(() => rig.DoubleClick(5, 7), Key.CursorDown, Key.Enter);

            // The first character is where the click was.
            Assert.Equal((4, 6), (rig.Pad.Blocks[^1].X, rig.Pad.Blocks[^1].Y));

            // A right click keeps the selection that it is on.
            rig.Click(31, 1);
            rig.Click(31, 1);
            rig.Drag(31, 1, (36, 1));
            PadCursor selected = rig.Cursor;
            rig.Menu(() => rig.Mouse(MouseFlags.RightButtonClicked, 31, 1), Key.Esc);
            Assert.Equal(selected, rig.Cursor);
            rig.Menu(() => rig.Mouse(MouseFlags.RightButtonClicked, 31, 3), Key.Esc);
            Assert.True(rig.Cursor is GridCursor { Row: 1, Column: 0, EndColumn: 0 });
            yield break;
        }
    }
}
