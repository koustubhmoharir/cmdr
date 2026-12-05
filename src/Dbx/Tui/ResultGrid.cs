using Dbx.Core.Execution;
using Shared.Tui;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The grid of a result set: the header and the rows as <see cref="GridLayout"/> lays them out, the cursor cell highlighted, NULL dimmed.
/// The keys move the cursor and scroll it into view (<see cref="HandleKey"/>); the wheel scrolls the rows without moving the cursor; a left
/// click selects the cell. The grid does not take the focus: its pane does, and passes it the keys.
/// </summary>
/// <remarks>
/// The rows are striped as the timeline of logvu is: every second row below the header, by its position on the screen, gets the
/// <see cref="RowStripe"/> background. A striped row is drawn in full, its row number and the gaps and the padding to the right edge
/// included; the header is not striped, and a cell with a background of its own (the cursor's) keeps it. The shade is redrawn when the
/// terminal reports its default colors.
/// </remarks>
internal sealed class ResultGrid : View
{
    private static readonly Color DimText = new(0x80, 0x80, 0x80);
    private static readonly Color CursorText = new(0xFF, 0xFF, 0xFF);
    private static readonly Color CursorBackground = new(0x26, 0x4F, 0x78);

    // The rows moved by one turn of the wheel.
    private const int WheelRows = 3;

    private ResultSetData? _set;
    private IDriver? _subscribedDriver;

    /// <summary>Creates the grid, showing nothing until it is given a result set.</summary>
    public ResultGrid()
    {
        CanFocus = false;

        // The driver, and so the terminal's default colors, is known once the view is initialized in the application.
        Initialized += (_, _) => Subscribe();
    }

    /// <summary>Raised when a left click selects a cell, so that the pane takes the focus.</summary>
    public event Action? Clicked;

    /// <summary>The result set shown, or null.</summary>
    public ResultSetData? Set => _set;

    /// <summary>Shows a result set, or nothing.</summary>
    /// <param name="set">The result set, or null.</param>
    public void Show(ResultSetData? set)
    {
        _set = set;
        SetNeedsDraw();
    }

    /// <summary>
    /// The column name and the full text of the cursor's value, for the value viewer and the copy: the full text of a value, or <c>NULL</c>.
    /// Null when the grid shows no row.
    /// </summary>
    public (string Title, string Text)? CurrentValue()
    {
        if (_set is null || _set.Rows.Count == 0)
        {
            return null;
        }

        GridPosition position = _set.Position;
        int row = Math.Clamp(position.Row, 0, _set.Rows.Count - 1);
        int column = Math.Clamp(position.Column, 0, _set.Columns.Count - 1);
        return (_set.Columns[column].Name, ValueText.Full(_set.Rows[row][column]) ?? GridLayout.NullText);
    }

    /// <summary>Moves the cursor for a navigation key. Returns false for any other key.</summary>
    /// <param name="key">The key.</param>
    public bool HandleKey(Key key)
    {
        if (_set is null)
        {
            return false;
        }

        GridMove? move = MoveOf(key);
        if (move is not { } gridMove)
        {
            return false;
        }

        GridLayout layout = _set.Layout;
        layout.Move(_set.Position, gridMove, PageRows);
        SetNeedsDraw();
        return true;
    }

    // The rows of a page: the rows below the header.
    private int PageRows => Math.Max(1, Viewport.Height - 1);

    // The key of a cursor move, or null for a key the grid does not use.
    private static GridMove? MoveOf(Key key)
    {
        if (key == Key.CursorUp)
        {
            return GridMove.Up;
        }

        if (key == Key.CursorDown)
        {
            return GridMove.Down;
        }

        if (key == Key.CursorLeft)
        {
            return GridMove.Left;
        }

        if (key == Key.CursorRight)
        {
            return GridMove.Right;
        }

        if (key == Key.PageUp)
        {
            return GridMove.PageUp;
        }

        if (key == Key.PageDown)
        {
            return GridMove.PageDown;
        }

        if (key == Key.Home)
        {
            return GridMove.FirstColumn;
        }

        if (key == Key.End)
        {
            return GridMove.LastColumn;
        }

        if (key == Key.Home.WithCtrl)
        {
            return GridMove.FirstRow;
        }

        if (key == Key.End.WithCtrl)
        {
            return GridMove.LastRow;
        }

        return null;
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        Color stripe = RowStripe.For(normal, App?.Driver?.DefaultAttribute);
        Attribute striped = RowStripe.Apply(normal, normal.Background, stripe);
        for (int y = 0; y < height; y++)
        {
            // The whole line is filled first, so the gaps between the cells and the padding to the right edge are striped too.
            Move(0, y);
            SetAttribute(IsStriped(y) ? striped : normal);
            AddStr(new string(' ', width));
        }

        if (_set is null || width <= 0 || height <= 0)
        {
            return true;
        }

        GridLayout layout = _set.Layout;
        GridPosition position = _set.Position;
        layout.ScrollToCursor(position, width, height);
        var header = new Attribute(normal.Foreground, normal.Background, TextStyle.Bold);
        var dim = new Attribute(DimText, normal.Background);
        var cursor = new Attribute(CursorText, CursorBackground);

        DrawSegments(0, layout.Segments(null, position.FirstColumn, width), header);
        for (int y = 1; y < height; y++)
        {
            int row = position.FirstRow + y - 1;
            if (row >= layout.RowCount)
            {
                break;
            }

            // A cell that has the normal background takes the stripe; a cell with a background of its own keeps it.
            bool shaded = IsStriped(y);
            foreach (GridSegment segment in layout.Segments(row, position.FirstColumn, width))
            {
                Attribute attribute = segment.Column < 0 ? dim
                    : row == position.Row && segment.Column == position.Column ? cursor
                    : layout.IsNull(row, segment.Column) ? dim
                    : normal;
                if (shaded)
                {
                    attribute = RowStripe.Apply(attribute, normal.Background, stripe);
                }

                Move(segment.X, y);
                SetAttribute(attribute);
                AddStr(segment.Text);
            }
        }

        return true;
    }

    // Whether a screen row is striped: the rows below the header are numbered from 0, and the odd-numbered ones are striped, so the rows
    // 2, 4, … of the screen. The header (row 0) is not.
    private static bool IsStriped(int y) => y > 0 && y % 2 == 0;

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Unsubscribe();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    /// Redraws when the driver's default attribute changes. The terminal reports its default colors a moment after startup, so the stripe
    /// starts from the fallback shade and switches to the terminal's shade when the reply arrives.
    /// </summary>
    private void Subscribe()
    {
        IDriver? driver = App?.Driver;
        if (driver is null || ReferenceEquals(driver, _subscribedDriver))
        {
            return;
        }

        Unsubscribe();
        driver.DefaultAttributeChanged += OnDefaultAttributeChanged;
        _subscribedDriver = driver;
    }

    private void Unsubscribe()
    {
        if (_subscribedDriver is { } driver)
        {
            driver.DefaultAttributeChanged -= OnDefaultAttributeChanged;
            _subscribedDriver = null;
        }
    }

    private void OnDefaultAttributeChanged(object? sender, ValueChangedEventArgs<Attribute?> e) => SetNeedsDraw();

    // Draws the segments of a line, all in one attribute.
    private void DrawSegments(int y, IReadOnlyList<GridSegment> segments, Attribute attribute)
    {
        foreach (GridSegment segment in segments)
        {
            Move(segment.X, y);
            SetAttribute(attribute);
            AddStr(segment.Text);
        }
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (_set is null)
        {
            return base.OnMouseEvent(mouse);
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown))
        {
            ScrollRows(WheelRows);
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            ScrollRows(-WheelRows);
            return true;
        }

        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } position)
        {
            return base.OnMouseEvent(mouse);
        }

        // The header takes the first row; a click there selects nothing.
        GridLayout layout = _set.Layout;
        GridPosition cursor = _set.Position;
        int row = cursor.FirstRow + position.Y - 1;
        if (position.Y < 1 || row >= layout.RowCount)
        {
            return true;
        }

        cursor.Row = row;
        if (layout.ColumnAt(position.X, cursor.FirstColumn, Viewport.Width) is { } column)
        {
            cursor.Column = column;
        }

        SetNeedsDraw();
        Clicked?.Invoke();
        return true;
    }

    // Scrolls the rows by a number of rows, keeping the cursor where it is.
    private void ScrollRows(int rows)
    {
        if (_set is null)
        {
            return;
        }

        int visible = PageRows;
        GridPosition cursor = _set.Position;
        cursor.FirstRow = Math.Clamp(cursor.FirstRow + rows, 0, Math.Max(0, _set.Layout.RowCount - visible));
        SetNeedsDraw();
    }
}
