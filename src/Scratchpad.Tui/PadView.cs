using Scratchpad.Core.Canvas;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Scratchpad.Tui;

/// <summary>
/// The canvas as far as it shows: the blocks that meet the viewport, in the order of <see cref="PadLayout.Blocks"/>, clipped at
/// the edges, and the terminal's cursor. It draws and scrolls; its keys, pastes and mouse are taken by the window.
/// </summary>
internal sealed class PadView : View
{
    // How far the cursor stays from the edges, where the view is large enough.
    private const int MarginRows = 2;
    private const int MarginColumns = 4;

    private readonly PadEditor _editor;

    // The canvas cell at the top left of the view; set when the size of the view is first known.
    private PadPoint _origin;
    private bool _placed;

    public PadView(PadEditor editor)
    {
        _editor = editor;
        CanFocus = true;
    }

    /// <summary>Takes a key; returns whether it was one of the editor's.</summary>
    public Func<Key, bool>? Keys { get; set; }

    /// <summary>Takes a mouse event; returns whether it did something with it.</summary>
    public Func<Mouse, bool>? Pointer { get; set; }

    /// <summary>Raised with the text of the terminal's paste.</summary>
    public event Action<string>? TextPasted;

    /// <summary>The canvas cell at the top left of the view.</summary>
    public PadPoint Origin
    {
        get => _origin;
        set
        {
            _origin = value;
            _placed = true;
            Show();
        }
    }

    /// <summary>The canvas cell at a position of the view.</summary>
    public PadPoint CellAt(System.Drawing.Point position) => new(_origin.X + position.X, _origin.Y + position.Y);

    /// <summary>The screen cell of the cursor, for a menu that opens at it.</summary>
    public System.Drawing.Point CursorScreenPosition
    {
        get
        {
            PadPoint cell = _editor.Layout.CursorCell;
            return ViewportToScreen(new System.Drawing.Point(cell.X - _origin.X, cell.Y - _origin.Y));
        }
    }

    /// <summary>The text of a paste as a view sanitizes it, for a paste that is read from the clipboard.</summary>
    public string Sanitize(string raw) => OnSanitizingPaste(raw);

    /// <summary>
    /// Scrolls as far as needed to show the cursor, and with <paramref name="wholeBlock"/> its block when that fits; then draws.
    /// </summary>
    public void Follow(bool wholeBlock = false)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        PadLayout layout = _editor.Layout;
        PadPoint cursor = layout.CursorCell;
        PadRect? block = _editor.Cursor is BlockBoundCursor bound ? layout.Block(bound.Block)?.Rect : null;
        int columns = Math.Min(MarginColumns, (width - 1) / 2);
        int rows = Math.Min(MarginRows, (height - 1) / 2);
        int x = _origin.X;
        int y = _origin.Y;
        if (!_placed)
        {
            // A pad with blocks starts at the block of the cursor, an empty one with (0, 0) a little inside.
            x = (block?.X ?? 0) - columns;
            y = (block?.Y ?? 0) - rows;
            _placed = true;
        }

        x = Within(x, cursor.X + columns - width + 1, cursor.X - columns);
        y = Within(y, cursor.Y + rows - height + 1, cursor.Y - rows);
        if (wholeBlock && block is { } rect)
        {
            if (rect.Width <= width)
            {
                int margin = Math.Min(columns, (width - rect.Width) / 2);
                x = Within(x, rect.Right + margin - width + 1, rect.X - margin);
            }

            if (rect.Height <= height)
            {
                int margin = Math.Min(rows, (height - rect.Height) / 2);
                y = Within(y, rect.Bottom + margin - height + 1, rect.Y - margin);
            }
        }

        _origin = new PadPoint(x, y);
        Show();
    }

    /// <summary>
    /// Scrolls as little as needed so that the row of a cell and the given number of columns from it are shown, where the view is
    /// large enough. Nothing moves when they are shown already.
    /// </summary>
    public void Reveal(PadPoint cell, int columns)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        columns = Math.Min(Math.Max(columns, 1), width);
        int x = Within(_origin.X, cell.X + columns - width, cell.X);
        int y = Within(_origin.Y, cell.Y - height + 1, cell.Y);
        if (x != _origin.X || y != _origin.Y)
        {
            Origin = new PadPoint(x, y);
        }
    }

    private static int Within(int value, int least, int most) => Math.Min(Math.Max(value, least), most);

    /// <summary>Draws the pad and the cursor again, without scrolling.</summary>
    public void Show()
    {
        UpdateCursor();
        SetNeedsDraw();
    }

    private void UpdateCursor()
    {
        PadLayout layout = _editor.Layout;
        int x = layout.CursorCell.X - _origin.X;
        int y = layout.CursorCell.Y - _origin.Y;
        CursorStyle style = layout.HasCaret ? CursorStyle.BlinkingBar : CursorStyle.BlinkingBlock;

        // On a block, an item or a grid cell the drawing alone shows the cursor.
        bool visible = _editor.Cursor is not (OnBlockCursor or ItemCursor or GridCursor)
            && x >= 0 && y >= 0 && x < Viewport.Width && y < Viewport.Height;
        Cursor = new Cursor { Position = visible ? ViewportToScreen(new System.Drawing.Point(x, y)) : null, Style = style };
    }

    protected override void OnViewportChanged(DrawEventArgs e)
    {
        base.OnViewportChanged(e);
        Follow();
    }

    protected override bool OnKeyDown(Key key) => Keys?.Invoke(key) == true || base.OnKeyDown(key);

    protected override bool OnMouseEvent(Mouse mouse) => Pointer?.Invoke(mouse) == true || base.OnMouseEvent(mouse);

    protected override bool OnPaste(string text)
    {
        TextPasted?.Invoke(text);
        return true;
    }

    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        if (width <= 0 || height <= 0)
        {
            return true;
        }

        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        Attribute? terminal = App?.Driver?.DefaultAttribute;
        Color background = normal.Background.A == 0 ? terminal?.Background ?? Color.None : normal.Background;

        // The screen is put together first: a later block covers an earlier one, also half of a wide character.
        var texts = new string?[width * height];
        var attributes = new Attribute[width * height];
        Array.Fill(texts, " ");
        Array.Fill(attributes, normal);
        PadLayout layout = _editor.Layout;
        foreach (PadBlockView block in layout.Blocks)
        {
            PadRect rect = block.Rect;
            long left = (long)rect.X - _origin.X;
            long top = (long)rect.Y - _origin.Y;
            if (left >= width || left + rect.Width <= 0 || top >= height || top + rect.Height <= 0)
            {
                continue;
            }

            for (int row = (int)Math.Max(0, -top); row < rect.Height && top + row < height; row++)
            {
                int y = (int)top + row;
                int x = (int)left;
                foreach (PadCell cell in block.Row(row))
                {
                    if (x >= width)
                    {
                        break;
                    }

                    if (x + cell.Width > 0)
                    {
                        Attribute attribute = PadColors.For(cell, normal, background, terminal, HasFocus);
                        Put(texts, attributes, y * width, width, x, cell, attribute);
                    }

                    x += cell.Width;
                }
            }
        }

        // Over every block: the cursor's block is in front.
        foreach (PadTick tick in layout.Blocks.SelectMany(block => block.Ticks))
        {
            int x = tick.Cell.X - _origin.X;
            int y = tick.Cell.Y - _origin.Y;
            if (x >= 0 && x < width && y >= 0 && y < height)
            {
                Attribute attribute = PadColors.For(tick.Drawn, normal, background, terminal, HasFocus);
                Put(texts, attributes, y * width, width, x, tick.Drawn, attribute);
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (texts[(y * width) + x] is { } text)
                {
                    Move(x, y);
                    SetAttribute(attributes[(y * width) + x]);
                    AddStr(text);
                }
            }
        }

        UpdateCursor();
        return true;
    }

    // Puts a cell at a column of a row. A column without text is the second of a wide character; what is left of a wide character
    // that is covered in part, and a cell that the edge of the view cuts, shows blanks.
    private static void Put(string?[] texts, Attribute[] attributes, int row, int width, int x, PadCell cell, Attribute attribute)
    {
        int from = Math.Max(0, x);
        int to = Math.Min(width, x + cell.Width);
        if (from > 0 && texts[row + from] is null)
        {
            texts[row + from - 1] = " ";
        }

        if (to < width && texts[row + to] is null)
        {
            texts[row + to] = " ";
        }

        bool whole = from == x && to == x + cell.Width;
        for (int column = from; column < to; column++)
        {
            texts[row + column] = !whole ? " " : column == x ? cell.Text : null;
            attributes[row + column] = attribute;
        }
    }
}
