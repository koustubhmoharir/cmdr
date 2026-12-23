using System.Globalization;
using Scratchpad.Core.Canvas;
using static Scratchpad.Core.Tests.Canvas.Pads;

namespace Scratchpad.Core.Tests.Canvas;

public class CanvasPropertyTests
{
    private static readonly PadDirection[] Directions =
        [PadDirection.Left, PadDirection.Right, PadDirection.Up, PadDirection.Down];

    /// <summary>A random pad with blocks near each other, so that they overlap and the cursor meets them.</summary>
    private static Pad Near(RandomPads random)
    {
        Pad pad = Pad.Empty("\n");
        int count = random.Next(5);
        for (int block = 0; block < count; block++)
        {
            PadBlock made = random.Block();
            pad = pad.Add(made with
            {
                X = random.Next(40) - 20,
                Y = random.Next(20) - 10,
                Width = made.Width is { } width && random.Next(2) == 0 ? 3 + (width % 12) : made.Width,
                Height = made.Height is { } height ? 3 + (height % 6) : null,
            });
        }

        return pad;
    }

    private static string Step(PadEditor editor, RandomPads random)
    {
        PadDirection direction = Directions[random.Next(4)];
        bool flag = random.Next(3) == 0;

        // Into a block often, so that the commands inside get their share.
        if (editor.Cursor is not ContentCursor && editor.Pad.Blocks.Length > 0 && random.Next(5) == 0)
        {
            editor.GoTo(editor.Pad.Blocks[random.Next(editor.Pad.Blocks.Length)].Id);
            editor.Enter();
            return flag && editor.Enter() ? "into a text" : "into a block";
        }

        switch (random.Next(38))
        {
            case 0 or 1 or 2 or 3 or 4 or 5:
                editor.Move(direction, flag);
                return $"Move {direction} {flag}";
            case 6:
                editor.Jump(direction, flag);
                return $"Jump {direction} {flag}";
            case 7:
                editor.Rearrange(direction);
                return $"Rearrange {direction}";
            case 8 or 9:
                return $"Enter {editor.Enter()}";
            case 10:
                return $"Esc {editor.Esc()}";
            case 11:
                return $"Tab {flag} {editor.Tab(flag)}";
            case 12 or 13:
                string typed = random.Line();
                editor.Type(typed);
                return $"Type {typed}";
            case 14:
                string pasted = random.Text();
                editor.Paste(pasted);
                return $"Paste {pasted}";
            case 15:
                return $"Backspace {editor.Backspace()}";
            case 16:
                return $"Delete {editor.Delete()}";
            case 17:
                return $"DeleteWord {(flag ? editor.DeleteWordLeft() : editor.DeleteWordRight())} {flag}";
            case 18:
                return $"NewLine {editor.NewLine()}";
            case 19:
                return $"Home {flag} {(random.Next(2) == 0 ? editor.Home(flag) : editor.ToStart(flag))}";
            case 20:
                return $"End {flag} {(random.Next(2) == 0 ? editor.End(flag) : editor.ToEnd(flag))}";
            case 21:
                return $"Page {flag} {(random.Next(2) == 0 ? editor.PageUp(flag) : editor.PageDown(flag))}";
            case 22:
                return $"Undo {editor.Undo()}";
            case 23:
                return $"Redo {editor.Redo()}";
            case 24:
                return $"Insert {editor.Insert(above: flag)} {flag}";
            case 25:
                int kind = random.Next(3);
                return $"New {kind} {(kind == 0 ? editor.NewText() : kind == 1 ? editor.NewList() : editor.NewGrid())}";
            case 26:
                return $"Caption {editor.SetCaption(random.Next(2) == 0 ? null : random.Line())}";
            case 27:
                return $"Fit {editor.FitToContent()}";
            case 28:
                return $"Column {(flag ? editor.InsertColumn() : editor.RemoveColumn())} {flag}";
            case 29:
                return $"Row {editor.RemoveRow()}";
            case 30:
                return $"Width {editor.SetColumnWidth(flag ? null : 1 + random.Next(8))} header {(flag && editor.ToggleHeader())}";
            case 31:
                return $"Cut {editor.Cut()}";
            case 32:
                var cell = new PadPoint(random.Next(60) - 30, random.Next(30) - 15);
                editor.PlaceAt(cell);
                return $"PlaceAt {cell}";
            case 33:
                editor.Move(direction, cells: 4);
                return $"Move {direction} by 4 {(flag && editor.SelectAll())}";
            case 34 or 35 or 36:
                // Near the cursor, so that the content of its block is hit often.
                PadPoint near = editor.Layout.CursorCell;
                var at = new PadPoint(near.X + random.Next(9) - 4, near.Y + random.Next(5) - 2);
                switch (random.Next(4))
                {
                    case 0:
                        return $"PressAt {at} {editor.PressAt(at)}";
                    case 1:
                        return $"ClickAt {at} {editor.ClickAt(at)}";
                    case 2:
                        return $"DoubleClickAt {at} {editor.DoubleClickAt(at)}";
                    default:
                        _ = editor.IsSelectedAt(at);
                        return $"DragTo {at} {editor.DragTo(at)}";
                }

            default:
                return editor.Pad.Blocks.Length > 0
                    ? $"GoTo {editor.GoTo(editor.Pad.Blocks[random.Next(editor.Pad.Blocks.Length)].Id)}"
                    : "nothing";
        }
    }

    private static void Boundary(string text, int offset) =>
        Assert.True(offset == text.Length || StringInfo.ParseCombiningCharacters(text).Contains(offset), $"{offset} in {text}");

    private static void Check(PadEditor editor)
    {
        PadAssert.Equal(editor.Pad.Blocks, PadAssert.Read(editor.Pad.Text).Blocks.Select(
            (block, index) => block with { Id = editor.Pad.Blocks[index].Id }));

        PadLayout layout = editor.Layout;
        Assert.Equal(editor.Pad.Blocks.Length, layout.Blocks.Length);
        foreach (PadBlockView block in layout.Blocks)
        {
            Assert.True(block.Rect is { Width: >= 3, Height: >= 3 });
            for (int row = 0; row < block.Rect.Height; row++)
            {
                var cells = block.Row(row);
                Assert.Equal(block.Rect.Width, cells.Sum(cell => cell.Width));
                bool notched = block.Id == (editor.Cursor as OnBlockCursor)?.Block && block.Rect.Y + row == layout.CursorCell.Y;
                bool onCell = block.Id == (editor.Cursor as ContentCursor)?.Block
                    && editor.Cursor is GridCursor or TextCursor { Place.Kind: TextPlaceKind.Cell };
                Assert.Contains(cells[0].Text, notched ? "┥┽" : onCell ? "╭╰│├┃┠┋" : "╭╰│├");
                Assert.Contains(cells[^1].Text, notched ? "┝┾" : onCell ? "╮╯│┤┃┨┋" : "╮╯│┤");
                Assert.All(cells, cell => Assert.True(cell.Text.Length > 0 && !cell.Text.Any(char.IsControl), cell.Text));
            }
        }

        if (editor.Cursor is CanvasCursor canvas)
        {
            Assert.Equal(canvas.Cell, layout.CursorCell);
            return;
        }

        var bound = (BlockBoundCursor)editor.Cursor;
        PadBlock at = editor.Pad.Blocks.Single(block => block.Id == bound.Block);
        PadRect rect = layout.Blocks[^1].Rect;
        Assert.Equal(bound.Block, layout.Blocks[^1].Id);
        Assert.True(rect.Contains(layout.CursorCell), $"{editor.Cursor} {layout.CursorCell} {rect}");
        switch (editor.Cursor)
        {
            case EdgeCursor edge:
                Assert.NotEqual(PadEdges.None, rect.EdgesAt(edge.Cell));
                break;
            case OnBlockCursor on:
                Assert.True(rect.Contains(on.Cell) && rect.EdgesAt(on.Cell) == PadEdges.None, $"{on} {rect}");
                break;
            case ItemCursor item:
                var list = Assert.IsType<ListBlock>(at);
                Assert.InRange(item.Item, 0, list.Items.Length - 1);
                Assert.InRange(item.Anchor, 0, list.Items.Length - 1);
                break;
            case GridCursor cell:
                var grid = Assert.IsType<GridBlock>(at);
                Assert.InRange(cell.Row, 0, grid.Rows.Length - 1);
                Assert.InRange(cell.EndRow, 0, grid.Rows.Length - 1);
                Assert.InRange(cell.Column, 0, grid.ColumnWidths.Length - 1);
                Assert.InRange(cell.EndColumn, 0, grid.ColumnWidths.Length - 1);
                break;
            case TextCursor inside:
                string text = at switch
                {
                    TextBlock block => block.Content,
                    ListBlock items => items.Items[inside.Place.Row].Text,
                    _ => ((GridBlock)at).Rows[inside.Place.Row][inside.Place.Column],
                };
                Boundary(text, inside.Offset);
                Boundary(text, inside.Anchor);
                break;
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Random_commands_keep_the_pad_and_the_cursor_valid_and_can_be_undone(int part)
    {
        for (int seed = part * 100; seed < (part + 1) * 100; seed++)
        {
            var random = new RandomPads(seed);
            var editor = new PadEditor(Near(random));
            string first = editor.Pad.Text;
            var log = new List<string>();
            try
            {
                for (int step = 0; step < 150; step++)
                {
                    log.Add(Step(editor, random));
                    Check(editor);
                }

                string last = editor.Pad.Text;
                int steps = 0;
                while (editor.Undo())
                {
                    steps++;
                    Check(editor);
                }

                Assert.Equal(first, editor.Pad.Text);
                for (int step = 0; step < steps; step++)
                {
                    Assert.True(editor.Redo());
                    Check(editor);
                }

                Assert.Equal(last, editor.Pad.Text);
            }
            catch (Exception error)
            {
                Assert.Fail($"seed {seed} after {log.Count}: {error.Message}\n{string.Join(" | ", log.TakeLast(8))}\n{error.StackTrace}");
            }
        }
    }

    [Fact]
    public void Enter_then_Esc_and_Right_then_Left_come_back_and_Tab_reaches_every_block()
    {
        for (int seed = 0; seed < 1500; seed++)
        {
            var random = new RandomPads(seed);
            var editor = new PadEditor(Near(random));
            var reached = new HashSet<int>();
            int blocks = editor.Pad.Blocks.Length;
            for (int step = 0; step < blocks; step++)
            {
                editor.Tab();
                PadCursor on = editor.Cursor;
                reached.Add(((BlockBoundCursor)on).Block);
                if (editor.Enter())
                {
                    Assert.True(editor.Esc(), $"seed {seed}");
                    Assert.Equal(on, editor.Cursor);
                }
            }

            // An empty block that was entered is gone by now, but it was reached.
            Assert.Equal(blocks, reached.Count);
            for (int step = 0; step < 20; step++)
            {
                // From a free cell of the canvas onto a block and back.
                editor.PlaceAt(new PadPoint(random.Next(60) - 30, random.Next(30) - 15));
                if (editor.Cursor is CanvasCursor canvas && editor.Move(Directions[step % 4])
                    && editor.Cursor is EdgeCursor)
                {
                    editor.Move(Directions[step % 4 ^ 1]);
                    Assert.Equal(canvas, editor.Cursor);
                }
            }
        }
    }
}
