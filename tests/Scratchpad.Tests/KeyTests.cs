using Mdedit.Core.Editing;
using Scratchpad.Core;
using Scratchpad.Core.Canvas;
using Scratchpad.Tui;
using Shared.Tui;
using Shared.Tui.Grid;
using Shared.Tui.TestSupport;
using Terminal.Gui.Input;

namespace Scratchpad.Tests;

[Collection("Terminal GUI")]
public sealed class KeyTests
{
    // One block of each kind, in Tab order.
    private static readonly string Three = PadRig.Text(
        PadRig.Note(0, 0, "alpha beta", "Note"),
        PadRig.Bullets(20, 0, "* one", "* two"),
        PadRig.Table(34, 0, "4,4", "|a |b", "|c |d").Replace("[x=34,", "[%noheader,x=34,", StringComparison.Ordinal));

    private static PadBlock Block(PadRig rig, int index) => rig.Pad.Blocks[index];

    private static string Text(PadRig rig) => ((TextBlock)Block(rig, 0)).Content;

    private static string Items(PadRig rig) => string.Join("|", ((ListBlock)Block(rig, 1)).Items.Select(i => new string('*', i.Level + 1) + i.Text));

    private static string Cells(PadRig rig) => string.Join("/", ((GridBlock)Block(rig, 2)).Rows.Select(r => string.Join("|", r)));

    private static void On(PadRig rig, int tabs)
    {
        for (int i = 0; i < tabs; i++)
        {
            rig.Press(Key.Tab);
        }
    }

    [Fact]
    public void Color_menu_previews_every_role_including_the_selected_one()
    {
        PadRig.Run(Three, Steps, width: 80, height: 25);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter, Key.End);
            using var watch = new Csvedit.Tests.DialogWatch(rig.App, "Color preview", top => top is CommandPaletteDialog, _ =>
            {
                rig.App.LayoutAndDraw();
                var screen = rig.Screen();
                foreach (string name in PadTextColors.Names)
                {
                    string label = char.ToUpperInvariant(name[0]) + name[1..];
                    var preview = screen.At(label);
                    var expected = PadColors.Combination(name);
                    Assert.Equal(expected.Text, preview.Foreground);
                    Assert.Equal(expected.Background, preview.Background);
                }
                rig.App.Keyboard.RaiseKeyDownEvent(Key.Enter);
            });
            rig.Press(Key.B.WithAlt);
            watch.Finish();
            Assert.Equal("alpha beta", Text(rig));
            rig.Press(Key.X);
            Assert.Contains("[.red]", Text(rig));
            rig.Press(Key.E.WithAlt);
            Assert.True(Assert.IsType<TextCursor>(rig.Cursor).Source);
            yield break;
        }
    }

    [Fact]
    public void Text_items_and_cells_are_formatted_with_keys_and_colored_from_a_menu()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter, Key.End, Key.CursorLeft.WithCtrl.WithShift, Key.B.WithCtrl);
            Assert.Equal("alpha *beta*", Text(rig));
            rig.Press(Key.I.WithCtrl);
            Assert.Equal("alpha *_beta_*", Text(rig));
            rig.Menu(PadWindow.ColorKey, Key.CursorDown, Key.Enter);
            Assert.Equal("alpha [.orange]#*_beta_*#", Text(rig));
            rig.Press(Key.Z.WithCtrl, Key.Z.WithCtrl, Key.Z.WithCtrl, Key.End, Key.W.WithCtrl);
            Assert.Equal("alpha ", Text(rig));

            // The menu's filter takes a name.
            rig.Press(Key.Esc, Key.Tab, Key.Enter, Key.CursorDown.WithShift, Key.I.WithCtrl);
            rig.Menu(PadWindow.ColorKey, Key.T, Key.E, Key.A, Key.L, Key.Enter);
            Assert.Equal("*[.teal]#_one_#|*[.teal]#_two_#", Items(rig));

            rig.Press(Key.Esc, Key.Tab, Key.Enter, Key.CursorRight.WithShift, Key.B.WithCtrl);
            Assert.Equal("*a*|*b*/c|d", Cells(rig));
            rig.Press(Key.I.WithCtrl);
            Assert.Equal("*_a_*|*_b_*/c|d", Cells(rig));
            rig.Press(Key.Home, InsertKeys.Column);
            Assert.Equal("*_a_*||*_b_*/c||d", Cells(rig));
            Assert.DoesNotContain(InlineFormatter.NothingToFormat, rig.MessageLine);
            rig.Press(Key.B.WithCtrl);
            Assert.Contains(InlineFormatter.NothingToFormat, rig.MessageLine);
            yield break;
        }
    }

    [Fact]
    public void Inside_a_text_every_editing_and_travel_key_does_its_work()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter, Key.End);
            TextCursor At() => Assert.IsType<TextCursor>(rig.Cursor);
            Assert.Equal(10, At().Offset);

            rig.Press(Key.Home);
            Assert.Equal(0, At().Offset);
            rig.Press(Key.CursorRight.WithCtrl);
            Assert.Equal(6, At().Offset);
            rig.Press(Key.CursorLeft.WithCtrl.WithShift);
            Assert.Equal((0, 6), (At().Offset, At().Anchor));
            rig.Press(Key.End.WithShift);
            Assert.Equal((10, 6), (At().Offset, At().Anchor));
            rig.Press(Key.Home.WithCtrl, Key.CursorRight, Key.CursorRight.WithShift);
            Assert.Equal((2, 1), (At().Offset, At().Anchor));
            rig.Press(Key.End.WithCtrl);
            Assert.Equal(10, At().Offset);

            rig.Press(Key.Backspace.WithCtrl);
            Assert.Equal("alpha ", Text(rig));
            rig.Press(Key.Home, Key.Delete.WithCtrl);
            Assert.Equal(string.Empty, Text(rig).Trim());
            rig.Press(Key.Z.WithCtrl, Key.Z.WithCtrl);
            Assert.Equal("alpha beta", Text(rig));
            rig.Press(Key.Y.WithCtrl);
            Assert.Equal("alpha ", Text(rig));
            rig.Press(Key.Z.WithCtrl);

            rig.Press(Key.End.WithCtrl, Key.Enter.WithShift);
            rig.Type("x y");
            Assert.Equal("alpha beta\nx y", Text(rig).ReplaceLineEndings("\n"));
            rig.Press(Key.CursorUp);
            Assert.Equal(3, At().Offset);
            rig.Press(Key.CursorDown);
            Assert.Equal(14, At().Offset);
            rig.Press(Key.PageUp.WithShift);
            Assert.NotEqual(At().Offset, At().Anchor);
            rig.Press(Key.PageDown);
            Assert.Equal(At().Offset, At().Anchor);

            rig.Press(Key.A.WithCtrl);
            Assert.Equal((14, 0), (At().Offset, At().Anchor));
            rig.Press(Key.Delete);
            Assert.Equal(string.Empty, Text(rig));
            rig.Press(Key.Z.WithCtrl, Key.Home.WithCtrl, Key.Delete);
            Assert.StartsWith("lpha", Text(rig));
            rig.Press(Key.Tab);
            Assert.StartsWith(" ", Text(rig));
            rig.Press(Key.Tab.WithShift);
            Assert.StartsWith("lpha", Text(rig));
            rig.Press(Key.Esc);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            yield break;
        }
    }

    [Fact]
    public void On_a_block_an_edge_and_the_canvas_the_arrows_move_resize_and_remove_and_no_key_leaves_the_view()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.CursorDown.WithShift, Key.CursorRight.WithShift);
            Assert.Equal((1, 1), (Block(rig, 0).X, Block(rig, 0).Y));
            rig.Press(Key.Z.WithCtrl, Key.Z.WithCtrl);
            Assert.Equal((0, 0), (Block(rig, 0).X, Block(rig, 0).Y));

            rig.Press(Key.Esc, Key.CursorLeft, Key.CursorLeft, Key.CursorLeft, Key.CursorLeft);
            Assert.IsType<CanvasCursor>(rig.Cursor);

            // Keys that do nothing here are kept, so that the focus stays.
            rig.Press(Key.Enter, Key.Delete, Key.Backspace.WithCtrl, Key.CursorUp.WithAlt, Key.F2, Key.A.WithCtrl, Key.Esc, Key.Enter.WithShift);
            Assert.True(rig.Window.Canvas.HasFocus);
            Assert.Equal(Three.Replace("\r\n", "\n", StringComparison.Ordinal), rig.Pad.Text);

            rig.Press(Key.Home, Key.End, Key.Home.WithCtrl, Key.End.WithCtrl, Key.PageUp, Key.PageDown, Key.PageUp.WithShift);
            Assert.True(rig.Window.Canvas.HasFocus);

            rig.Press(Key.Tab);
            Assert.IsType<OnBlockCursor>(rig.Cursor);
            rig.Press(Key.Delete);
            Assert.Equal(2, rig.Pad.Blocks.Length);
            rig.Press(Key.Z.WithCtrl);
            Assert.Equal(3, rig.Pad.Blocks.Length);
            yield break;
        }
    }

    [Fact]
    public void On_items_and_cells_the_keys_add_move_level_and_clear()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            On(rig, 1);
            rig.Press(Key.Enter);
            Assert.IsType<ItemCursor>(rig.Cursor);
            rig.Press(Key.CursorDown, Key.CursorUp.WithAlt);
            Assert.Equal("*two|*one", Items(rig));
            rig.Press(Key.CursorDown.WithAlt, Key.Tab);
            Assert.Equal("*one|**two", Items(rig));
            rig.Press(Key.Tab.WithShift, InsertKeys.RowAbove);
            rig.Type("above");
            Assert.Equal("*one|*above|*two", Items(rig));
            rig.Press(Key.Esc, Key.Delete, Key.End, InsertKeys.Row);
            rig.Type("new");
            Assert.Equal("*one|*two|*new", Items(rig));
            rig.Press(Key.Enter);
            rig.Type("more");
            Assert.Equal("*one|*two|*new|*more", Items(rig));
            rig.Press(Key.Esc, Key.Delete);
            Assert.Equal("*one|*two|*new", Items(rig));
            rig.Press(Key.A.WithCtrl, Key.Delete);
            Assert.DoesNotContain("new", rig.Pad.Text);
            rig.Press(Key.Z.WithCtrl);

            rig.Press(Key.Esc, Key.Tab);
            rig.Press(Key.Enter);
            Assert.IsType<GridCursor>(rig.Cursor);
            rig.Press(Key.CursorRight.WithAlt);
            Assert.Equal("b|a/d|c", Cells(rig));
            rig.Press(Key.CursorDown.WithAlt);
            Assert.Equal("d|c/b|a", Cells(rig));
            rig.Press(Key.Z.WithCtrl, Key.Z.WithCtrl, Key.Home.WithCtrl, Key.A.WithCtrl, Key.Delete);
            Assert.Equal("|/|", Cells(rig));
            rig.Press(Key.Z.WithCtrl, Key.Home.WithCtrl, InsertKeys.Row);
            Assert.Equal(3, ((GridBlock)Block(rig, 2)).Rows.Length);
            rig.Press(Key.Z.WithCtrl, Key.Home.WithCtrl, Key.Tab);
            Assert.Equal(1, Assert.IsType<GridCursor>(rig.Cursor).Column);
            rig.Press(Key.Tab.WithShift, Key.Enter);
            Assert.IsType<TextCursor>(rig.Cursor);
            rig.Press(Key.Enter);
            Assert.Equal(1, Assert.IsType<TextCursor>(rig.Cursor).Place.Row);
            yield break;
        }
    }

    [Fact]
    public void On_a_cell_keys_add_and_remove_rows_and_columns_and_inside_one_they_only_add()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            On(rig, 2);
            rig.Press(Key.Enter, InsertKeys.Row);
            Assert.Equal("a|b/|/c|d", Cells(rig));
            rig.Press(InsertKeys.Column);
            Assert.Equal("a||b/||/c||d", Cells(rig));
            Assert.Equal((1, 1), (((GridCursor)rig.Cursor).Row, ((GridCursor)rig.Cursor).Column));
            rig.Press(Key.Delete.WithAlt);
            Assert.Equal("a||b/c||d", Cells(rig));
            rig.Press(Key.Delete.WithCtrl);
            Assert.Equal("a|b/c|d", Cells(rig));

            // With Shift before the cursor's: left of the column, above the row.
            rig.Press(Key.Home.WithCtrl, InsertKeys.ColumnLeft);
            Assert.Equal("|a|b/|c|d", Cells(rig));
            rig.Press(InsertKeys.RowAbove);
            Assert.Equal("||/|a|b/|c|d", Cells(rig));
            rig.Press(Key.Z.WithCtrl, Key.Z.WithCtrl);
            Assert.Equal("a|b/c|d", Cells(rig));

            // The last row and the last column stay.
            rig.Press(Key.Delete.WithCtrl, Key.Delete.WithCtrl, Key.Delete.WithAlt, Key.Delete.WithAlt);
            Assert.Single(((GridBlock)Block(rig, 2)).Rows);
            Assert.Single(((GridBlock)Block(rig, 2)).ColumnWidths);
            rig.Press(Key.Z.WithCtrl, Key.Z.WithCtrl);
            Assert.Equal("a|b/c|d", Cells(rig));

            // Inside a cell: a word is deleted, no row or column.
            rig.Press(Key.Home.WithCtrl, Key.Enter, Key.Home, Key.Delete.WithAlt);
            Assert.Equal("a|b/c|d", Cells(rig));
            rig.Press(Key.Delete.WithCtrl);
            Assert.Equal("|b/c|d", Cells(rig));
            Assert.IsType<TextCursor>(rig.Cursor);
            rig.Press(InsertKeys.Row);
            Assert.Equal("|b/|/c|d", Cells(rig));
            Assert.Equal(1, Assert.IsType<GridCursor>(rig.Cursor).Row);
            rig.Press(Key.Enter, InsertKeys.Column);
            Assert.Equal("||b/||/c||d", Cells(rig));

            // Nothing outside of a grid.
            rig.Press(Key.Esc, Key.Tab.WithShift, Key.Enter);
            Assert.IsType<ItemCursor>(rig.Cursor);
            string before = rig.Pad.Text;
            rig.Press(InsertKeys.ColumnLeft, Key.Delete.WithAlt, Key.Delete.WithCtrl);
            Assert.Equal(before, rig.Pad.Text);
            yield break;
        }
    }

    [Fact]
    public void Alt_I_on_the_canvas_opens_a_menu_of_the_kinds_of_blocks_and_typing_there_starts_a_text()
    {
        PadRig.Run(null, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Menu(InsertKeys.Row, Key.CursorDown, Key.Enter);
            rig.Type("item");
            Assert.IsType<ListBlock>(rig.Pad.Blocks.Single());
            rig.Press(Key.Esc, Key.Esc);
            Assert.IsType<OnBlockCursor>(rig.Cursor);

            // A new block where there is one: said, not done.
            rig.Press(InsertKeys.Row);
            Assert.Contains(PadWindow.NotEmptyPlace, rig.MessageLine);
            rig.Press(Key.CursorRight);
            Assert.DoesNotContain(PadWindow.NotEmptyPlace, rig.MessageLine);

            rig.Press(Key.End.WithCtrl, Key.CursorDown, Key.CursorDown, Key.CursorDown);
            rig.Menu(InsertKeys.Row, Key.CursorDown, Key.CursorDown, Key.Enter);
            Assert.IsType<GridBlock>(rig.Pad.Blocks.Last());
            rig.Press(Key.Z.WithCtrl);
            rig.Menu(InsertKeys.Row, Key.Esc);
            Assert.Single(rig.Pad.Blocks);

            Assert.IsType<CanvasCursor>(rig.Cursor);
            rig.Type("typed");
            Assert.Equal("typed", ((TextBlock)rig.Pad.Blocks.Last()).Content);
            foreach (bool tick in rig.Saved())
            {
                yield return tick;
            }

            Assert.Contains("typed", rig.File());
            Assert.Equal(string.Empty, rig.MessageLine.Trim());
        }
    }

    // The caption field over the top border of a block, which is open.
    private static CellField Field(PadRig rig) => rig.Window.SubViews.OfType<CellField>().Single();

    [Fact]
    public void F2_sets_the_caption_from_a_block_from_an_item_and_from_inside_a_cell()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            Assert.False(rig.Scope.HasOpenDialog);
            rig.Type("Block");
            rig.Press(Key.Enter);
            Assert.Equal("Block", Block(rig, 0).Caption);
            Assert.Empty(rig.Window.SubViews.OfType<CellField>());

            On(rig, 1);
            rig.Press(Key.Enter, Key.F2);
            rig.Type("Items");
            rig.Press(Key.Enter);
            Assert.Equal("Items", Block(rig, 1).Caption);
            Assert.IsType<ItemCursor>(rig.Cursor);

            rig.Press(Key.Esc, Key.Tab, Key.Enter, Key.Enter, Key.F2);
            rig.Type("Table");
            rig.Press(Key.Enter);
            Assert.Equal("Table", Block(rig, 2).Caption);
            Assert.IsType<TextCursor>(rig.Cursor);

            rig.Press(Key.F2);
            rig.Type("X");
            rig.Press(Key.Esc);
            Assert.Equal("Table", Block(rig, 2).Caption);
            yield break;
        }
    }

    [Fact]
    public void The_caption_is_a_field_on_the_top_border_with_its_text_selected()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadCursor before = rig.Cursor;
            PadPoint origin = rig.Window.Canvas.Origin;
            rig.Press(Key.F2);
            CellField field = Field(rig);
            Assert.False(rig.Scope.HasOpenDialog);
            Assert.True(field.HasFocus);
            Assert.Equal("Note", field.Text);
            Assert.Equal("Note", field.SelectedText);

            // The caption text starts two columns into the block, on its top row.
            Assert.Equal(2 - origin.X, field.Frame.X);
            Assert.Equal(0 - origin.Y, field.Frame.Y);
            Assert.Equal(before, rig.Cursor);
            Assert.Contains("Enter Apply", rig.Line(rig.Height - 1));
            Assert.Contains("Esc Cancel", rig.Line(rig.Height - 1));
            yield break;
        }
    }

    [Fact]
    public void Esc_keeps_the_caption_and_the_cursor_stays()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadCursor before = rig.Cursor;
            rig.Press(Key.F2);
            rig.Type("Other");
            rig.Press(Key.Esc);
            Assert.Equal("Note", Block(rig, 0).Caption);
            Assert.Empty(rig.Window.SubViews.OfType<CellField>());
            Assert.True(rig.Window.Canvas.HasFocus);
            Assert.Equal(before, rig.Cursor);
            Assert.Contains("F2 Caption", rig.Line(rig.Height - 1));
            yield break;
        }
    }

    [Fact]
    public void Tab_and_Shift_Tab_write_the_caption_and_the_cursor_stays()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            PadCursor before = rig.Cursor;
            rig.Press(Key.F2);
            rig.Type("Tabbed");
            rig.Press(Key.Tab);
            Assert.Equal("Tabbed", Block(rig, 0).Caption);
            Assert.Equal(before, rig.Cursor);
            Assert.True(rig.Window.Canvas.HasFocus);

            rig.Press(Key.F2);
            rig.Type("Back");
            rig.Press(Key.Tab.WithShift);
            Assert.Equal("Back", Block(rig, 0).Caption);
            Assert.Equal(before, rig.Cursor);
            yield break;
        }
    }

    [Fact]
    public void An_empty_caption_removes_it_and_F2_Up_and_Down_do_nothing_in_the_field()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            rig.Press(Key.F2, Key.CursorUp, Key.CursorDown);
            Assert.Equal("Note", Field(rig).Text);
            Assert.Equal("Note", Field(rig).SelectedText);

            rig.Press(Key.Backspace, Key.Enter);
            Assert.Null(Block(rig, 0).Caption);
            yield break;
        }
    }

    [Fact]
    public void A_caption_that_is_not_changed_makes_no_undo_step()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            bool undo = rig.Editor.CanUndo;
            string text = rig.Pad.Text;
            rig.Press(Key.F2, Key.Enter);
            Assert.Equal(undo, rig.Editor.CanUndo);
            Assert.Equal(text, rig.Pad.Text);
            yield break;
        }
    }

    [Fact]
    public void A_changed_caption_is_one_undo_step()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            rig.Type("New");
            rig.Press(Key.Enter);
            Assert.Equal("New", Block(rig, 0).Caption);

            rig.Press(Key.Z.WithCtrl);
            Assert.Equal("Note", Block(rig, 0).Caption);
            yield break;
        }
    }

    [Fact]
    public void A_caption_above_the_view_scrolls_to_its_border_and_back_when_it_closes()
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

            Assert.IsType<ItemCursor>(rig.Cursor);
            PadCursor cursor = rig.Cursor;
            PadPoint origin = rig.Window.Canvas.Origin;
            Assert.True(origin.Y > 10);

            rig.Press(Key.F2);
            Assert.Equal(0, Field(rig).Frame.Y);
            Assert.Equal(new PadPoint(origin.X, 10), rig.Window.Canvas.Origin);

            rig.Type("Top");
            rig.Press(Key.Enter);
            Assert.Equal("Top", Block(rig, 0).Caption);
            Assert.Equal(origin, rig.Window.Canvas.Origin);
            Assert.Equal(cursor, rig.Cursor);
            yield break;
        }
    }

    [Fact]
    public void A_caption_near_the_right_edge_scrolls_so_that_the_field_fits()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(50, 0, "end", "Right")), Steps, width: 60);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            CellField field = Field(rig);
            Assert.Equal(20, field.Frame.Width);
            Assert.True(field.Frame.X >= 0 && field.Frame.X + field.Frame.Width <= 60);
            Assert.Contains("Right", rig.Line(field.Frame.Y));
            rig.Press(Key.Esc);
            Assert.Empty(rig.Window.SubViews.OfType<CellField>());
            yield break;
        }
    }

    [Fact]
    public void A_resized_view_places_an_open_caption_again()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(50, 0, "end", "Right")), Steps, width: 60);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            rig.App.Driver!.SetScreenSize(40, 15);
            rig.App.LayoutAndDraw();
            CellField field = Field(rig);
            foreach (bool tick in UiScenario.Until(() => field.Frame.X >= 0 && field.Frame.X + field.Frame.Width <= 40, "The field in view")) yield return tick;
            Assert.Equal(20, field.Frame.Width);
        }
    }

    [Fact]
    public void Save_and_leaving_the_tab_write_an_open_caption()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.F2);
            rig.Type("Saved");
            bool? saved = null;
            rig.Session.Save(ok => saved = ok);
            foreach (bool tick in UiScenario.Until(() => saved is not null, "The save")) yield return tick;
            Assert.True(saved);
            Assert.Equal("Saved", Block(rig, 0).Caption);
            Assert.Empty(rig.Window.SubViews.OfType<CellField>());
            foreach (bool tick in rig.Saved()) yield return tick;
            Assert.Contains("Saved", rig.File());

            rig.Press(Key.F2);
            rig.Type("Away");
            rig.Session.Deactivate();
            Assert.Equal("Away", Block(rig, 0).Caption);
            Assert.Empty(rig.Window.SubViews.OfType<CellField>());
        }
    }

    [Fact]
    public void The_caption_opens_from_the_palette_and_keeps_the_focus_after_it_closes()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Menu(CommandPalette.OpenKey, "Caption".Select(c => new Key(c)).Append(Key.Enter).ToArray());
            CellField field = Field(rig);
            Assert.True(field.HasFocus);
            rig.Type("Palette");
            rig.Press(Key.Enter);
            Assert.Equal("Palette", Block(rig, 0).Caption);
            yield break;
        }
    }

    [Fact]
    public void Alt_O_goes_to_the_chosen_caption()
    {
        string pad = PadRig.Text(PadRig.Note(0, 0, "a", "First"), PadRig.Note(100, 50, "b", "Second"));
        PadRig.Run(pad, Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(PadWindow.OutlineKey);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Press(Key.CursorDown, Key.Enter);
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal(rig.Pad.Blocks[1].Id, Assert.IsType<OnBlockCursor>(rig.Cursor).Block);
            Assert.Contains("Second", rig.Screen().Text(rig.Screen().RowOf("Second")));
        }
    }

    [Fact]
    public void An_outline_without_captions_says_so()
    {
        PadRig.Run(PadRig.Text(PadRig.Note(0, 0, "a")), Steps);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(PadWindow.OutlineKey);
            Assert.Contains(PadWindow.NoCaptions, rig.MessageLine);
            Assert.False(rig.Scope.HasOpenDialog);
            yield break;
        }
    }

    [Fact]
    public void Ctrl_apostrophe_writes_inline_code_over_a_selection_and_the_palette_offers_it()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter, Key.End, Key.CursorLeft.WithCtrl.WithShift, PadWindow.InlineCodeKey);
            Assert.Equal("alpha `beta`", Text(rig));
            rig.Press(Key.Z.WithCtrl);
            Assert.Equal("alpha beta", Text(rig));

            // Without a selection the palette entry asks for the code.
            rig.Press(Key.End);
            rig.Window.Commands().Single(command => command.Name == "Inline code…").Execute!();
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Enter("x");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal("alpha beta``x``", Text(rig));
        }
    }

    [Fact]
    public void Ctrl_apostrophe_without_a_selection_asks_for_the_code_and_Esc_writes_nothing()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter, Key.End, PadWindow.InlineCodeKey);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Press(Key.Esc);
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal("alpha beta", Text(rig));
            Assert.False(rig.Editor.CanUndo);

            rig.Press(PadWindow.InlineCodeKey);
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Enter("two");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal("alpha beta``two``", Text(rig));
        }
    }

    [Fact]
    public void The_formatting_keys_are_hinted_together_at_the_end_of_an_item_and_a_narrow_window_cuts_that_group_first()
    {
        PadRig.Run(Three, Steps, width: 60);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            On(rig, 1);
            rig.Press(Key.Enter);
            string screen = Screen(rig);
            Assert.Contains("Enter Edit", screen);
            Assert.DoesNotContain("^' Code", screen);
            yield break;
        }
    }

    [Fact]
    public void The_formatting_keys_are_hinted_together_in_a_text_and_in_an_item_and_a_cell()
    {
        PadRig.Run(Three, Steps, width: 200);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter);
            Assert.Contains("^B Bold  ^I Italic  ^' Code  Alt+B Color", Screen(rig));
            yield break;
        }
    }

    [Fact]
    public void The_formatting_keys_are_hinted_in_an_item_and_in_a_cell_when_the_window_is_wide()
    {
        PadRig.Run(Three, Steps, width: 200);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            On(rig, 1);
            rig.Press(Key.Enter);
            Assert.Contains("Enter Edit", Screen(rig));
            Assert.Contains("Tab Level  Esc Back  ^B Bold  ^I Italic  ^' Code  Alt+B Color", Screen(rig));
            rig.Press(Key.Esc);
            On(rig, 1);
            rig.Press(Key.Enter);
            Assert.Contains("Alt+←↑→↓ Move  Esc Back  ^B Bold  ^I Italic  ^' Code  Alt+B Color", Screen(rig));
            yield break;
        }
    }

    [Fact]
    public void In_a_narrow_window_the_formatting_group_is_cut_from_its_end_in_a_text_and_in_a_cell()
    {
        PadRig.Run(Three, Steps, width: 60);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.Press(Key.Enter);
            Assert.Contains("Esc Back  ^B Bold  ^I Italic  ^' Code", Screen(rig));
            Assert.DoesNotContain("Alt+B Color", Screen(rig));
            rig.Press(Key.Esc);
            On(rig, 2);
            rig.Press(Key.Enter);
            Assert.Contains("Enter Edit", Screen(rig));
            Assert.DoesNotContain("^' Code", Screen(rig));
            yield break;
        }
    }

    private static string Screen(PadRig rig) => rig.Screen().Cells.Select((_, row) => rig.Line(row)).Aggregate(string.Concat);

    [Fact]
    public void The_column_width_is_asked_with_the_rule_for_a_wrong_one()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            On(rig, 2);
            rig.Press(Key.Enter);
            void Open() => rig.Window.Commands().Single(c => c.Name == "Column width…").Execute!();

            Open();
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Enter("x1");
            yield return true;
            yield return true;
            Assert.Contains(PadWindow.WidthRule[..30], rig.Screen().Cells.Select((_, row) => rig.Line(row)).Aggregate(string.Concat));
            rig.Press(Key.Enter);
            yield return true;
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Enter("12");
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Equal(12, ((GridBlock)Block(rig, 2)).ColumnWidths[0]);

            Open();
            foreach (bool tick in rig.Dialog()) yield return tick;
            rig.Enter(string.Empty);
            foreach (bool tick in rig.NoDialog()) yield return tick;
            Assert.Null(((GridBlock)Block(rig, 2)).ColumnWidths[0]);
        }
    }

    [Fact]
    public void The_palette_lists_what_does_something_at_the_cursor()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            string[] Names() => [.. rig.Window.Commands().Select(c => c.Name)];
            Assert.Contains("Remove block", Names());
            Assert.Contains("New grid", Names());
            Assert.DoesNotContain("Column width…", Names());
            Assert.DoesNotContain("Undo", Names());

            rig.Press(Key.CursorLeft);
            Assert.Contains("Move edge left", Names());
            Assert.DoesNotContain("Move edge up", Names());

            rig.Press(Key.CursorRight, Key.Enter);
            Assert.Contains("New line in text", Names());

            rig.Press(Key.Esc, Key.Tab, Key.Enter);
            Assert.Contains("Level in", Names());
            rig.Press(Key.Enter);
            Assert.Contains("New line in item", Names());

            rig.Press(Key.Esc, Key.Esc, Key.Tab, Key.Enter);
            foreach (string name in new[] { "Column width…", "New column right", "Remove column", "Remove row", "Header row", "Paste" })
            {
                Assert.Contains(name, Names());
            }

            rig.Window.Commands().Single(c => c.Name == "New column right").Execute!();
            rig.Window.Commands().Single(c => c.Name == "Header row").Execute!();
            Assert.Equal(3, ((GridBlock)Block(rig, 2)).ColumnWidths.Length);
            Assert.True(((GridBlock)Block(rig, 2)).HasHeader);
            Assert.Contains("Undo", Names());

            rig.Press(Key.Enter);
            Assert.Contains("New line in cell", Names());
            rig.Menu(CommandPalette.OpenKey, Key.Esc);
            yield break;
        }
    }

    [Fact]
    public void Ctrl_P_opens_the_palette_over_the_canvas_and_over_a_text_and_its_Copy_file_path_asks_the_host()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            Key[] choose = [.. "Copy file path".Select(c => c == ' ' ? Key.Space : new Key(c)), Key.Enter];
            rig.Menu(CommandPalette.OpenKey, choose);
            Assert.Equal(1, rig.Host.FilePathCount);

            // Inside a text block the palette opens too, and the removed keys do nothing.
            rig.Press(Key.Enter);
            rig.Menu(CommandPalette.OpenKey, choose);
            Assert.Equal(2, rig.Host.FilePathCount);
            string before = Text(rig);
            rig.Press(Key.F1.WithShift, Key.F1.WithCtrl);
            Assert.Equal(before, Text(rig));
            Assert.Equal(2, rig.Host.FilePathCount);
            yield break;
        }
    }

    [Fact]
    public void Copy_cut_and_paste_go_through_the_clipboard_and_a_refused_paste_says_why()
    {
        PadRig.Run(Three, Steps, width: 80);

        static IEnumerable<bool> Steps(PadRig rig)
        {
            rig.App.Driver!.Clipboard = new Terminal.Gui.Drivers.FakeClipboard();
            var written = new List<string>();
            rig.Window.WriteRaw = written.Add;
            rig.Press(Key.Enter, Key.A.WithCtrl, Key.C.WithCtrl);
            Assert.Single(written);
            Assert.Contains(PadWindow.Copied, rig.MessageLine);
            rig.Press(Key.X.WithCtrl);
            Assert.Equal(string.Empty, Text(rig));
            rig.Press(Key.V.WithCtrl);
            Assert.Equal("alpha beta", Text(rig));

            // The terminal's paste goes the same way.
            rig.App.RaisePasteEvent("!");
            Assert.Equal("alpha beta!", Text(rig));

            rig.Press(Key.Esc, Key.V.WithCtrl);
            Assert.Contains("Nothing was pasted", rig.MessageLine);

            rig.Press(Key.CursorUp, Key.CursorUp, Key.C.WithCtrl);
            Assert.Contains(PadWindow.NothingToCopy, rig.MessageLine);
            rig.Press(Key.X.WithCtrl);
            Assert.Contains(PadWindow.NothingToCut, rig.MessageLine);
            rig.App.RaisePasteEvent("pasted");
            Assert.Equal(4, rig.Pad.Blocks.Length);
            yield break;
        }
    }
}
