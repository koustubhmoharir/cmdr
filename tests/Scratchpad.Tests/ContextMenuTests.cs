using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tui;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

/// <summary>
/// The context menu, which the right button and F10 open: the groups for each place, with only what acts there; Ctrl+D and Alt+C; and
/// a menu entry that is run does its action.
/// </summary>
[Collection("Terminal GUI")]
public sealed class ContextMenuTests
{
    // A text 30 columns wide with a short line, from the top left.
    private static readonly string Wide = PadRig.Text("[x=0,y=0,w=30]\n****\nabcd\n****");

    // A note with a caption and a width, so that it can be fitted to its content.
    private static readonly string Captioned = PadRig.Text(PadRig.Note(0, 0, "alpha beta", "Note", ",w=30"));

    private static readonly string Items = PadRig.Text(PadRig.Bullets(0, 0, "* one", "* two"));

    // A table without a header, and one with it.
    private static readonly string Cells = PadRig.Text(
        PadRig.Table(0, 0, "4,4", "|a |b", "|c |d").Replace("[x=0,", "[%noheader,x=0,", StringComparison.Ordinal));

    private static readonly string Header = PadRig.Text(PadRig.Table(0, 0, "4,4", "|a |b", "|c |d"));

    // The names of the groups of the menu, in order: the names of a group are joined by commas, the groups by bars.
    private static string Menu(PadRig rig) =>
        string.Join(" | ", rig.Window.MenuGroups().Select(group => string.Join(", ", group.Select(command => command.Name))));

    private static int Rows(PadRig rig) => ((GridBlock)rig.Pad.Blocks[0]).Rows.Length;

    [Fact]
    public void On_the_canvas_the_menu_has_the_new_blocks_and_paste()
    {
        PadRig.Run(Wide, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Assert.True(rig.Editor.PlaceAt(new PadPoint(50, 10)));
            Assert.IsType<CanvasCursor>(rig.Cursor);
            Assert.Equal("New text, New list, New grid | Paste | Copy file path…", Menu(rig));
            yield break;
        }
    }

    [Fact]
    public void On_an_edge_the_menu_copies_and_fits_the_edge_and_nothing_moves_it()
    {
        PadRig.Run(Wide, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadRect rect = rig.Editor.Layout.Blocks[0].Rect;
            Assert.True(rig.Editor.PlaceAt(new PadPoint(rect.Right, rect.Y + 1)));
            Assert.IsType<EdgeCursor>(rig.Cursor);
            Assert.Equal("Copy text, Copy source | Fit edge to content | Copy file path…", Menu(rig));
            yield break;
        }
    }

    [Fact]
    public void On_a_block_the_menu_has_the_copies_caption_fit_and_remove()
    {
        PadRig.Run(Captioned, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadRect rect = rig.Editor.Layout.Blocks[0].Rect;
            Assert.True(rig.Editor.PlaceAt(new PadPoint(rect.X + 2, rect.Y + 1)));
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            Assert.Equal("Cut, Copy text, Copy source | Caption, Fit to content | Remove block | Copy file path…", Menu(rig));
            yield break;
        }
    }

    [Fact]
    public void Inside_an_item_the_menu_has_the_formats_and_the_item_commands()
    {
        PadRig.Run(Items, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            rig.Editor.Enter();
            Assert.IsType<ItemCursor>(rig.Cursor);
            Assert.Equal(
                "Cut, Copy text, Copy source | Bold, Italic, Inline code…, Text color… | New item above, New item below, "
                    + "Level in, Level out, Move item up, Move item down, Remove item | Caption | Copy file path…",
                Menu(rig));

            rig.Press(Key.Enter);
            Assert.True(rig.Cursor is TextCursor { Place.Kind: TextPlaceKind.Item });
            Assert.Equal(
                "Paste | Bold, Italic, Inline code…, Text color…, Edit source | New item above, New item below, Level in, Level out, "
                    + "Move item up, Move item down, Remove item | Caption | Copy file path…",
                Menu(rig));
            yield break;
        }
    }

    [Fact]
    public void On_a_grid_cell_the_menu_has_the_copies_rows_columns_and_the_header()
    {
        PadRig.Run(Cells, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            rig.Editor.Enter();
            Assert.IsType<GridCursor>(rig.Cursor);
            Assert.Equal(
                "Cut, Copy text, Copy source, Paste, Clear cells | Bold, Italic, Inline code…, Text color… | "
                    + "New row above, New row below, Duplicate rows, Move row up, Move row down, Remove row | "
                    + "New column left, New column right, Column width…, Move column left, Move column right, Remove column | "
                    + "Header row, Caption | Copy file path…",
                Menu(rig));
            yield break;
        }
    }

    [Fact]
    public void Inside_a_text_the_menu_has_select_all_without_copies_until_something_is_selected()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "abc", "Note")), Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            rig.Editor.Enter();
            Assert.True(rig.Cursor is TextCursor { Place.Kind: TextPlaceKind.Whole });
            Assert.Equal(
                "Paste, Select all | Bold, Italic, Inline code…, Text color…, Edit source | Caption | Copy file path…", Menu(rig));

            rig.Press(Key.CursorRight.WithShift);
            Assert.StartsWith("Cut, Copy text, Copy source, Paste, Select all | ", Menu(rig));
            yield break;
        }
    }

    [Fact]
    public void F10_opens_the_context_menu_and_the_palette_has_it_too()
    {
        PadRig.Run(Wide, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Assert.True(rig.Editor.PlaceAt(new PadPoint(50, 10)));
            rig.Menu(() => rig.Press(Key.F10), Key.Esc);
            Assert.Contains(rig.Window.Commands(), command => command.Name == "Context menu" && command.KeyText == "F10");
            yield break;
        }
    }

    [Fact]
    public void Ctrl_D_duplicates_the_rows_of_a_grid_cell_and_does_nothing_elsewhere()
    {
        PadRig.Run(Cells, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            rig.Editor.Enter();
            rig.Press(Key.D.WithCtrl);
            Assert.Equal(3, Rows(rig));
            yield break;
        }
    }

    [Fact]
    public void The_duplicate_entry_of_the_menu_runs_the_action()
    {
        PadRig.Run(Cells, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            rig.Editor.Enter();
            rig.Window.MenuGroups().SelectMany(group => group).Single(command => command.Name == "Duplicate rows").Execute!();
            Assert.Equal(3, Rows(rig));
            rig.Press(Key.Z.WithCtrl);
            Assert.Equal(2, Rows(rig));
            yield break;
        }
    }

    [Fact]
    public void The_header_row_is_refused_from_the_key_and_the_rows_stay()
    {
        PadRig.Run(Header, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Editor.GoTo(rig.Pad.Blocks[0].Id);
            rig.Editor.Enter();
            rig.Press(Key.D.WithCtrl);
            Assert.Equal(2, Rows(rig));
            yield break;
        }
    }
}
