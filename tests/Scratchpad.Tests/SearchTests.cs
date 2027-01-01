using Csvedit.Tests;
using Mdedit.Tui;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tui;
using Shared.Tui;
using Shared.Tui.TestSupport;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Scratchpad.Tests;

/// <summary>
/// The search of a scratchpad, as drawn: the bar above the canvas, the moves to matches and their messages, the highlights, the
/// search after an edit and after a reload, the caption and the palette.
/// </summary>
[Collection("Terminal GUI")]
public sealed class SearchTests
{
    // The match colours of mdedit's search, as the screen shows them.
    private static readonly Color MatchBackground = new(0x5F, 0xA8, 0xA8);
    private static readonly Color ActiveBackground = new(ColorName16.BrightYellow);

    // Two blocks with "web" in them, in Tab order, and one without.
    private static readonly string Two = PadRig.Text(
        PadRig.Note(0, 0, "one web here"),
        PadRig.Note(0, 5, "two plain"),
        PadRig.Note(0, 10, "three web"));

    private static IEnumerable<Key> Keys(string text) => text.Select(c => new Key(c));

    private static void Open(PadRig rig) => rig.Press(Key.F.WithCtrl);

    /// <summary>The attribute of the n-th (from 0) occurrence of a text on the canvas; the bar's row is not the canvas.</summary>
    private static Attribute Occurrence(TerminalScreen screen, string text, int n)
    {
        int seen = 0;
        for (int row = 1; row < screen.Cells.Count; row++)
        {
            string line = screen.Text(row);
            for (int column = line.IndexOf(text, StringComparison.Ordinal); column >= 0; column = line.IndexOf(text, column + 1, StringComparison.Ordinal))
            {
                if (seen++ == n)
                {
                    return screen.Cells[row][column].Attribute;
                }
            }
        }

        Assert.Fail($"No occurrence {n} of '{text}' on the screen.");
        return default;
    }

    /// <summary>The first row of the canvas, below the bar, whose text contains a text.</summary>
    private static int CanvasRow(TerminalScreen screen, string text)
    {
        for (int row = 1; row < screen.Cells.Count; row++)
        {
            if (screen.Text(row).Contains(text, StringComparison.Ordinal))
            {
                return row;
            }
        }

        Assert.Fail($"No row of the canvas contains '{text}'.");
        return -1;
    }

    [Fact]
    public void Ctrl_F_opens_the_bar_above_the_canvas_with_the_focus_in_its_field()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);

            Assert.True(rig.Window.Search.IsOpen);
            Assert.True(rig.Window.Search.Bar.HasFieldFocus);
            Assert.StartsWith("Find:", rig.Line(0), StringComparison.Ordinal);
            Assert.Equal(1, rig.Window.Canvas.Frame.Y);
            Assert.True(rig.Window.Canvas.Frame.Y + rig.Window.Canvas.Frame.Height <= rig.Height - 2, "the canvas ends above the message line");
            yield return true;
        }
    }

    [Fact]
    public void Typing_and_Enter_select_the_first_match_after_the_cursor_and_return_the_focus_to_the_canvas()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);

            var caret = Assert.IsType<TextCursor>(rig.Cursor);
            Assert.Equal(rig.Pad.Blocks[0].Id, caret.Block);
            Assert.Equal(4, caret.Offset);
            Assert.Equal(7, caret.Anchor);
            Assert.True(rig.Window.Canvas.HasFocus);
            Assert.Equal(2, rig.Window.Search.Matches.Length);
            yield return true;
        }
    }

    [Fact]
    public void F3_and_Shift_F3_move_through_the_matches_and_wrap_with_a_message()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);
            Assert.Equal(rig.Pad.Blocks[0].Id, ((TextCursor)rig.Cursor).Block);

            rig.Press(Key.F3);
            Assert.Equal(rig.Pad.Blocks[2].Id, ((TextCursor)rig.Cursor).Block);

            rig.Press(Key.F3);
            Assert.Equal(rig.Pad.Blocks[0].Id, ((TextCursor)rig.Cursor).Block);
            Assert.Equal(DocumentSearch.Wrapped, rig.MessageLine);

            rig.Press(Key.F3.WithShift);
            Assert.Equal(rig.Pad.Blocks[2].Id, ((TextCursor)rig.Cursor).Block);
            yield return true;
        }
    }

    [Fact]
    public void A_search_with_no_match_says_so_and_an_invalid_pattern_is_shown_in_the_bar()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("zebra");
            rig.Press(Key.Enter);
            Assert.Equal(DocumentSearch.NoMatches, rig.MessageLine);
            Assert.Empty(rig.Window.Search.Matches);

            rig.Press(Key.Esc);
            Open(rig);
            rig.Press(Key.R.WithAlt);
            rig.Type("(");
            Assert.Contains(DocumentSearch.InvalidPattern, rig.Line(0), StringComparison.Ordinal);
            Assert.Empty(rig.Window.Search.Matches);
            yield return true;
        }
    }

    [Fact]
    public void F3_goes_through_several_matches_of_a_caption_and_on_to_the_text()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "a web", "My web and web"), PadRig.Note(0, 5, "web two")), Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            rig.Press(Key.F3);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            rig.Press(Key.F3);
            Assert.Equal(rig.Pad.Blocks[0].Id, Assert.IsType<TextCursor>(rig.Cursor).Block);
            rig.Press(Key.F3);
            Assert.Equal(rig.Pad.Blocks[1].Id, Assert.IsType<TextCursor>(rig.Cursor).Block);
            rig.Press(Key.F3.WithShift, Key.F3.WithShift, Key.F3.WithShift);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            Assert.DoesNotContain("wrapped", rig.MessageLine);
            rig.Press(Key.F3.WithShift);
            Assert.Contains("wrapped", rig.MessageLine);
            yield break;
        }
    }

    [Fact]
    public void The_palette_opens_from_the_field_with_the_commands_of_the_canvas()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Menu(CommandPalette.OpenKey, [.. Keys("New text"), Key.Esc, Key.Esc]);
            Assert.True(rig.Window.Search.Bar.HasFieldFocus);
            yield break;
        }
    }

    [Fact]
    public void Esc_in_the_bar_closes_it_and_the_canvas_has_the_focus()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Esc);

            Assert.False(rig.Window.Search.IsOpen);
            Assert.True(rig.Window.Canvas.HasFocus);
            Assert.Equal(0, rig.Window.Canvas.Frame.Y);
            yield return true;
        }
    }

    [Fact]
    public void Esc_on_the_canvas_closes_an_open_bar_before_it_does_what_it_did()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter);
            Assert.IsType<TextCursor>(rig.Cursor);
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);
            Assert.True(rig.Window.Canvas.HasFocus);

            rig.Press(Key.Esc);

            Assert.False(rig.Window.Search.IsOpen);
            Assert.IsType<TextCursor>(rig.Cursor);
            yield return true;
        }
    }

    [Fact]
    public void A_match_far_off_on_the_canvas_and_a_match_in_a_block_taller_than_its_view_are_shown()
    {
        string tall = string.Join("\n", Enumerable.Range(1, 30).Select(line => line == 30 ? "row thirty target" : $"row {line}"));
        string far = PadRig.Text(PadRig.Note(0, 0, tall), PadRig.Note(200, 0, "far web"));
        PadRig.Run(far, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("target");
            rig.Press(Key.Enter);

            Assert.Equal(rig.Pad.Blocks[0].Id, ((TextCursor)rig.Cursor).Block);
            CanvasRow(rig.Screen(), "target");

            rig.Press(Key.Esc);
            rig.Press(Key.Esc);
            Open(rig);
            rig.Type("far");
            rig.Press(Key.Enter);

            // The block is 200 columns to the right: the view scrolls to the match, which is at the left of the block's text.
            Assert.Equal(rig.Pad.Blocks[1].Id, ((TextCursor)rig.Cursor).Block);
            Assert.Contains("far", rig.Screen().Text(CanvasRow(rig.Screen(), "far")), StringComparison.Ordinal);
            yield return true;
        }
    }

    [Fact]
    public void Every_match_is_highlighted_in_the_match_colour_and_the_active_one_in_the_active_colour_also_in_a_grid_cell()
    {
        string grid = PadRig.Text(PadRig.Note(0, 0, "one web"), PadRig.Table(0, 6, "6,6", "|web |b", "|c |d"));
        PadRig.Run(grid, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);

            TerminalScreen screen = rig.Screen();
            Assert.Equal(ActiveBackground, Occurrence(screen, "web", 0).Background);
            Assert.Equal(MatchBackground, Occurrence(screen, "web", 1).Background);
            yield return true;
        }
    }

    [Fact]
    public void An_edit_searches_again_and_drops_the_active_match_without_moving_the_cursor()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);
            Assert.Equal(0, rig.Window.Search.ActiveIndex);
            rig.Press(Key.End);

            rig.Type(" web");

            Assert.Equal("one web here web", ((TextBlock)rig.Pad.Blocks[0]).Content);
            Assert.Equal(3, rig.Window.Search.Matches.Length);
            Assert.Equal(-1, rig.Window.Search.ActiveIndex);
            var caret = Assert.IsType<TextCursor>(rig.Cursor);
            Assert.Equal(rig.Pad.Blocks[0].Id, caret.Block);
            Assert.Equal(16, caret.Offset);
            yield return true;
        }
    }

    [Fact]
    public void A_caption_that_is_edited_is_written_when_the_search_opens()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            rig.Type("Plan");
            Assert.True(rig.Window.EditingCaption);

            Open(rig);

            Assert.False(rig.Window.EditingCaption);
            Assert.Equal("Plan", rig.Pad.Blocks[0].Caption);
            Assert.True(rig.Window.Search.IsOpen);
            Assert.True(rig.Window.Search.Bar.HasFieldFocus);
            yield return true;
        }
    }

    [Fact]
    public void A_change_from_outside_searches_again()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.Enter);
            Assert.Equal(2, rig.Window.Search.Matches.Length);

            // The bar stays open while the file is reloaded, and the matches are those of the reloaded text.
            rig.Replace(PadRig.Text(PadRig.Note(0, 0, "web web web")));
            foreach (bool tick in UiScenario.Until(() => rig.Window.Search.Matches.Length == 3, "The matches after the reload")) yield return tick;

            Assert.True(rig.Window.Search.IsOpen);
            Assert.Equal(-1, rig.Window.Search.ActiveIndex);
            yield return true;
        }
    }

    [Fact]
    public void The_palette_has_find_find_next_and_find_previous_with_their_keys()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            var names = rig.Window.Commands().Where(command => command.Name.StartsWith("Find", StringComparison.Ordinal)).ToList();
            Assert.Equal(["Find", "Find next", "Find previous"], names.Select(command => command.Name));
            Assert.Equal(["^F", "F3", "⇧F3"], names.Select(command => command.KeyText));

            rig.Menu(CommandPalette.OpenKey, Keys("Find").Append(Key.Enter).ToArray());
            Assert.True(rig.Window.Search.IsOpen);
            yield return true;
        }
    }

    [Fact]
    public void The_hints_of_the_canvas_and_of_a_block_end_with_the_find_key()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Assert.EndsWith("^F Find", ScratchpadHints.For(new CanvasCursor(new PadPoint(0, 0)), canFit: false).Text, StringComparison.Ordinal);
            Assert.EndsWith("^F Find", ScratchpadHints.For(new OnBlockCursor(rig.Pad.Blocks[0].Id, new PadPoint(1, 1)), canFit: false).Text, StringComparison.Ordinal);
            yield return true;
        }
    }

    [Fact]
    public void Ctrl_F_in_the_field_goes_to_the_field_and_F3_after_a_closed_search_opens_the_bar_again()
    {
        PadRig.Run(Two, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Open(rig);
            rig.Type("web");
            rig.Press(Key.F.WithCtrl);
            Assert.True(rig.Window.Search.Bar.HasFieldFocus);

            rig.Press(Key.Esc);
            rig.Press(Key.Esc);
            Assert.False(rig.Window.Search.IsOpen);

            rig.Press(Key.F3);
            Assert.True(rig.Window.Search.IsOpen);
            Assert.Equal(rig.Pad.Blocks[0].Id, ((TextCursor)rig.Cursor).Block);
            yield return true;
        }
    }
}
