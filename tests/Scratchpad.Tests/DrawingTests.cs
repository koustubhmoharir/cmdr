using Csvedit.Tests;
using Mdedit.Tui;
using Scratchpad.Core.Canvas;
using Scratchpad.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

[Collection("Terminal GUI")]
public sealed class DrawingTests
{
    private static readonly string Small = PadRig.Text(
        PadRig.Note(0, 0, "Ship *Friday*, see it.\nSecond line.", "Release plan", ",w=26"),
        PadRig.Table(30, 0, "6,3", "|Name |Qty", "|Nut |4").Replace("[x=30,y=0,", "[%header,x=30,y=0,", StringComparison.Ordinal),
        PadRig.Bullets(0, 6, "* one", "** two"));

    // The colour of the border of the cursor's block.
    private static Color Soft(PadRig rig)
    {
        Color background = rig.Window.Canvas.GetAttributeForRole(VisualRole.Normal).Background;
        return PadColors.Softer(MdColors.Accent, background.A == 0 ? rig.App.Driver!.DefaultAttribute?.Background ?? Color.None : background);
    }

    [Fact]
    public void A_small_pad_draws_borders_captions_and_formatted_content_and_the_cursor_is_on_the_first_block()
    {
        PadRig.Run(Small, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            TerminalScreen screen = rig.Screen();

            // The first block starts 4 columns and 2 rows inside the view.
            Assert.Equal("    ╭┸Release plan ──────────╮    ╭──────┬───╮", screen.Text(2));
            Assert.Equal("   ╺┥Ship Friday, see it.    ┝╸   │Name  │Qty│", screen.Text(3));
            Assert.Equal("    │Second line.            │    ├──────┼───┤", screen.Text(4));
            Assert.Equal("    ╰┰───────────────────────╯    │Nut   │4  │", screen.Text(5));
            Assert.Equal("                                  ╰──────┴───╯", screen.Text(6));
            Assert.Equal("    ╭───────╮", screen.Text(8));
            Assert.Equal("    │• one  │", screen.Text(9));
            Assert.Equal("    │  ◦ two", screen.Text(10)[..12]);

            OnBlockCursor cursor = Assert.IsType<OnBlockCursor>(rig.Cursor);
            Assert.Equal(new PadPoint(1, 1), cursor.Cell);
            Assert.Null(rig.Window.Canvas.Cursor.Position);

            // The border of the cursor's block in a soft shade, its notches in the accent colour, the other borders dim.
            Assert.Equal(Soft(rig), screen.At("╭┸Release").Foreground);
            Assert.Equal(MdColors.Accent, screen.At("┸Release").Foreground);
            Assert.Equal(MdColors.Accent, screen.At("╺┥").Foreground);
            Assert.Equal(MdColors.Accent, screen.At("┝╸").Foreground);
            Assert.Equal(MdColors.Accent, screen.Cells[3][30].Attribute.Foreground);
            Assert.Equal(MdColors.Dim, screen.At("╭──────┬").Foreground);
            Assert.True(screen.At("Friday").Style.HasFlag(TextStyle.Bold));
            Assert.True(screen.At("Name").Style.HasFlag(TextStyle.Bold));
            Assert.False(screen.At("Nut").Style.HasFlag(TextStyle.Bold));
            Assert.True(screen.At("Release").Style.HasFlag(TextStyle.Bold));
            yield break;
        }
    }

    [Fact]
    public void Colored_text_has_its_own_background_and_keeps_its_style()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "aa [.red]#bb *cc*# dd")), Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            TerminalScreen screen = rig.Screen();
            (Color text, Color background) = PadColors.Combination("red");
            Assert.Equal((text, background), (screen.At("bb").Foreground, screen.At("bb").Background));
            Assert.Equal(background, screen.At(" cc").Background);
            Assert.Equal((text, background), (screen.At("cc").Foreground, screen.At("cc").Background));
            Assert.True(screen.At("cc").Style.HasFlag(TextStyle.Bold));
            Assert.NotEqual(background, screen.At(" dd").Background);
            yield break;
        }
    }

    [Fact]
    public void Every_color_combination_is_readable()
    {
        foreach (string name in PadTextColors.Names)
        {
            (Color text, Color background) = PadColors.Combination(name);
            Assert.True(Shared.Tui.ColorContrast.ContrastRatio(text, background) >= 4.5, name);
        }
    }

    [Fact]
    public void On_an_edge_only_that_side_is_in_the_accent_colour_and_inside_the_cursor_is_a_bar_on_formatted_text()
    {
        PadRig.Run(Small, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.CursorLeft);
            Assert.IsType<EdgeCursor>(rig.Cursor);
            TerminalScreen screen = rig.Screen();
            Assert.Equal(MdColors.Accent, screen.Cells[3][4].Attribute.Foreground);
            Assert.Equal(MdColors.Dim, screen.Cells[3][29].Attribute.Foreground);
            Assert.Equal(MdColors.Dim, screen.Cells[2][20].Attribute.Foreground);

            rig.Press(Key.CursorRight, Key.Enter);
            screen = rig.Screen();
            Assert.Equal("    │Ship Friday, see it.    │    │Name  │Qty│", screen.Text(3));
            rig.Press(Key.E.WithAlt);
            Assert.Equal("    │Ship *Friday*, see it.  │    │Name  │Qty│", rig.Screen().Text(3));
            Assert.Equal(CursorStyle.BlinkingBar, rig.Window.Canvas.Cursor.Style);
            yield break;
        }
    }

    [Fact]
    public void The_bullet_of_the_current_item_is_on_its_own_colour_and_a_text_selection_is_reversed()
    {
        PadRig.Run(Small, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Tab, Key.Tab);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            TerminalScreen before = rig.Screen();
            rig.Press(Key.Enter);
            Assert.IsType<ItemCursor>(rig.Cursor);
            TerminalScreen screen = rig.Screen();
            Assert.NotEqual(before.At("•").Background, screen.At("•").Background);
            Assert.Equal(before.At("◦").Background, screen.At("◦").Background);
            Assert.Equal(before.At("one").Background, screen.At("one").Background);

            rig.Press(Key.Enter, Key.Home.WithShift);
            screen = rig.Screen();
            Assert.True(screen.At("one").Style.HasFlag(TextStyle.Reverse));
            Assert.False(screen.At("two").Style.HasFlag(TextStyle.Reverse));
            Assert.Equal(before.At("•").Background, screen.At("•").Background);
            yield break;
        }
    }

    [Fact]
    public void The_terminal_cursor_shows_on_the_canvas_on_an_edge_and_inside_only()
    {
        PadRig.Run(Small, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            System.Drawing.Point? Shown() => rig.Window.Canvas.Cursor.Position;

            Assert.IsType<OnBlockCursor>(rig.Cursor);
            Assert.Null(Shown());
            rig.Press(Key.CursorLeft);
            Assert.IsType<EdgeCursor>(rig.Cursor);
            Assert.NotNull(Shown());
            Assert.Equal(CursorStyle.BlinkingBlock, rig.Window.Canvas.Cursor.Style);
            rig.Press(Key.CursorLeft);
            Assert.IsType<CanvasCursor>(rig.Cursor);
            Assert.NotNull(Shown());

            // Back onto the block, then to the table, a cell and its text.
            rig.Press(Key.CursorRight, Key.CursorRight, Key.Tab);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            Assert.Null(Shown());
            rig.Press(Key.Enter);
            Assert.IsType<GridCursor>(rig.Cursor);
            Assert.Null(Shown());
            rig.Press(Key.Enter);
            Assert.IsType<TextCursor>(rig.Cursor);
            Assert.NotNull(Shown());

            rig.Press(Key.Esc, Key.Esc, Key.Tab, Key.Enter);
            Assert.IsType<ItemCursor>(rig.Cursor);
            Assert.Null(Shown());
            yield break;
        }
    }

    [Fact]
    public void On_a_cell_the_lines_are_coloured_and_it_has_no_background()
    {
        PadRig.Run(Small, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Tab);
            TerminalScreen before = rig.Screen();
            Assert.Equal(Soft(rig), before.Cells[3][41].Attribute.Foreground);
            rig.Press(Key.Enter);
            Assert.IsType<GridCursor>(rig.Cursor);
            TerminalScreen screen = rig.Screen();

            Assert.Equal(before.At("Name").Background, screen.At("Name").Background);
            Assert.Equal(before.At("Nut").Background, screen.At("Nut").Background);
            Assert.Equal(MdColors.Accent, screen.Cells[3][41].Attribute.Foreground);
            Assert.Equal(MdColors.Accent, screen.Cells[4][36].Attribute.Foreground);
            Assert.Equal(Soft(rig), screen.Cells[4][43].Attribute.Foreground);

            // Thick lines go around several selected cells: green, and in the accent colour around the one where the selection started.
            rig.Press(Key.CursorRight.WithShift);
            screen = rig.Screen();
            Assert.Equal(before.At("Name").Background, screen.At("Name").Background);
            Assert.Equal(before.At("Qty").Background, screen.At("Qty").Background);
            Assert.Equal("╭━━━━━━┬━━━╮", screen.Text(2)[34..46]);
            Assert.Equal("┃Name  ┃Qty┃", screen.Text(3)[34..46]);
            Assert.Equal("├━━━━━━┼━━━┤", screen.Text(4)[34..46]);
            Assert.Equal(MdColors.Accent, screen.Cells[3][34].Attribute.Foreground);
            Assert.Equal(MdColors.Accent, screen.Cells[3][41].Attribute.Foreground);
            Assert.Equal(PadColors.SelectionLine, screen.Cells[3][45].Attribute.Foreground);
            Assert.Equal(PadColors.SelectionLine, screen.Cells[4][43].Attribute.Foreground);
            Assert.Equal(before.At("Nut").Background, screen.At("Nut").Background);
            yield break;
        }
    }

    [Fact]
    public void A_caption_letter_under_a_notch_is_reversed()
    {
        PadRig.Run(Small, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Assert.True(rig.Editor.PlaceAt(new PadPoint(2, 1)));
            rig.App.LayoutAndDraw();
            TerminalScreen screen = rig.Screen();

            Assert.Equal("R", screen.Cells[2][6].Grapheme);
            Assert.True(screen.Cells[2][6].Attribute.Style.HasFlag(TextStyle.Reverse));
            Assert.Equal(MdColors.Accent, screen.Cells[2][6].Attribute.Foreground);
            Assert.False(screen.Cells[2][7].Attribute.Style.HasFlag(TextStyle.Reverse));
            yield break;
        }
    }

    [Fact]
    public void A_tick_covers_half_of_a_neighbours_wide_character_and_is_clipped_at_the_edge_of_the_view()
    {
        string pad = PadRig.Text(
            PadRig.Note(0, 0, "x", more: ",w=4"),
            PadRig.Note(3, 0, "漢", more: ",w=5"));
        PadRig.Run(pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            TerminalScreen screen = rig.Screen();
            Assert.Equal("   ╺┥x ┝╸  │", screen.Text(3));
            Assert.Equal(MdColors.Accent, screen.Cells[3][8].Attribute.Foreground);

            rig.Window.Canvas.Origin = new PadPoint(0, -2);
            rig.App.LayoutAndDraw();
            Assert.Equal("┥x ┝╸  │", rig.Line(3));
            yield break;
        }
    }

    [Fact]
    public void A_later_block_covers_an_earlier_one_and_a_wide_character_that_is_cut_shows_a_blank()
    {
        string pad = PadRig.Text(
            PadRig.Note(0, 0, "日本日本日本", more: ",w=14"),
            PadRig.Note(4, 0, "x", more: ",w=4"));
        PadRig.Run(pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            // The cursor's block is in front; with the cursor on the canvas the later block is.
            rig.Press(Key.CursorUp, Key.CursorUp);
            Assert.IsType<CanvasCursor>(rig.Cursor);
            TerminalScreen screen = rig.Screen();
            int row = screen.RowOf("│x");
            string line = screen.Text(row);

            // The second character of the first block is cut by the later block's border.
            Assert.StartsWith("│日  │x │", line.TrimStart(), StringComparison.Ordinal);
            yield break;
        }
    }

    [Fact]
    public void The_view_follows_the_cursor_with_a_margin_and_shows_the_whole_block_after_a_jump()
    {
        string pad = PadRig.Text(PadRig.Note(0, 0, "a"), PadRig.Note(100, 40, "far away", "Far", ",w=20"));
        PadRig.Run(pad, Steps, width: 40, height: 12);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadView view = rig.Window.Canvas;
            Assert.Equal(new PadPoint(-4, -2), view.Origin);

            // Left on the canvas: scrolled only when the margin is reached.
            rig.Press(Key.CursorLeft, Key.CursorLeft);
            Assert.Equal(new PadPoint(-5, -2), view.Origin);
            rig.Press(Key.CursorLeft);
            Assert.Equal(new PadPoint(-6, -2), view.Origin);
            rig.Press(Key.CursorRight);
            Assert.Equal(new PadPoint(-6, -2), view.Origin);

            rig.Press(Key.Tab);
            PadRect rect = rig.Editor.Layout.Block(((OnBlockCursor)rig.Cursor).Block)!.Rect;
            Assert.True(rect.X >= view.Origin.X && rect.Right < view.Origin.X + 40, "The block shows from side to side.");
            Assert.True(rect.Y >= view.Origin.Y && rect.Bottom < view.Origin.Y + 10, "The block shows from top to bottom.");
            Assert.Equal(rect.Right + 4, view.Origin.X + 39);
            yield break;
        }
    }

    [Fact]
    public void An_empty_pad_starts_on_the_canvas_cell_zero_a_little_inside_the_view()
    {
        PadRig.Run(null, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Assert.Equal(new CanvasCursor(new PadPoint(0, 0)), rig.Cursor);
            Assert.Equal(new System.Drawing.Point(4, 2), rig.Window.Canvas.Cursor.Position);
            foreach (bool tick in rig.Saved())
            {
                yield return tick;
            }

            Assert.False(rig.Session.IsDirty);
        }
    }

    [Theory]
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0xFF, 0xFF, 0xFF)]
    public void Borders_and_the_accent_stay_readable_on_a_dark_and_a_light_background(int r, int g, int b)
    {
        var background = new Color(r, g, b);
        foreach (Color colour in new[] { MdColors.Accent, MdColors.Dim })
        {
            Assert.True(Shared.Tui.ColorContrast.ContrastRatio(PadColors.Readable(colour, background), background) >= 3);
        }

        // The soft shade is still readable, and stands out less than the accent colour.
        Color accent = PadColors.Readable(MdColors.Accent, background);
        double soft = Shared.Tui.ColorContrast.ContrastRatio(PadColors.Softer(accent, background), background);
        Assert.InRange(soft, 3, Shared.Tui.ColorContrast.ContrastRatio(accent, background) * 0.7);
    }
}
