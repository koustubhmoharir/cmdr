using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Shared.Tui.Grid;

/// <summary>
/// The grid of a model: the header and the rows as <see cref="GridLayout"/> lays them out, the cursor cell highlighted, and the cells the
/// data marks dim (NULL, for dbx) dimmed.
/// The keys move the cursor and scroll it into view (<see cref="HandleKey"/>); the wheel scrolls the rows without moving the cursor; a left
/// click selects the cell, and a click on the header toggles a column (or every column, on the gutter's header) without moving the cursor. A
/// click on a separator, on the header or on a row, freezes the columns to its left, or unfreezes them when they are frozen to it already
/// (see <see cref="GridLayout.ToggleFreeze"/>); <see cref="ToggleFreezeAtCursor"/> does the same through the cursor's column. The
/// grid does not take the focus: its pane does, and passes it the keys. Selected columns are drawn in the header, and the search's matches
/// are drawn in the cells (see <see cref="SetHighlight"/>).
/// </summary>
/// <remarks>
/// The rows are striped as the timeline of logvu is: every second row below the header, by its position on the screen, gets the
/// <see cref="RowStripe"/> background. A striped row is drawn in full, its row number and the gaps and the padding to the right edge
/// included; the header is not striped, and a cell with a background of its own (the cursor's) keeps it. The cursor's row gets the
/// <see cref="CursorRow"/> background instead of the stripe, whatever its parity, so that the whole line reads as the cursor's, and its row
/// number is drawn in the normal foreground. The shades are redrawn when the terminal reports its default colors.
/// </remarks>
public sealed class DataGrid : View
{
    private static readonly Color DimText = new(0x80, 0x80, 0x80);
    private static readonly Color CursorText = new(0xFF, 0xFF, 0xFF);
    private static readonly Color CursorBackground = CursorRow.Background;

    // The rows moved by one turn of the wheel.
    private const int WheelRows = 3;

    private IGridModel? _model;
    private Func<int, int, bool>? _highlight;
    private IDriver? _subscribedDriver;

    /// <summary>Creates the grid, showing nothing until it is given a model.</summary>
    public DataGrid()
    {
        CanFocus = false;

        // The driver, and so the terminal's default colors, is known once the view is initialized in the application.
        Initialized += (_, _) => Subscribe();
    }

    /// <summary>Raised when a left click selects a cell, so that the pane takes the focus.</summary>
    public event Action? Clicked;

    /// <summary>The model shown, or null.</summary>
    public IGridModel? Model => _model;

    /// <summary>Shows a model, or nothing.</summary>
    /// <param name="model">The model, or null.</param>
    public void Show(IGridModel? model)
    {
        _model = model;
        SetNeedsDraw();
    }

    /// <summary>
    /// Sets the cells drawn as matches of a search: the visible cell at a row and a column is a match when the function says so. Null draws no
    /// matches. The function is asked only for the cells on the screen.
    /// </summary>
    /// <param name="match">The function, or null.</param>
    public void SetHighlight(Func<int, int, bool>? match)
    {
        _highlight = match;
        SetNeedsDraw();
    }

    /// <summary>Selects the cursor's column, or clears its selection when it is selected. Does nothing without a model.</summary>
    public void ToggleCursorColumn()
    {
        if (_model is null || _model.Layout.ColumnCount == 0)
        {
            return;
        }

        _model.Selection.ToggleColumn(_model.Position.Column);
        SetNeedsDraw();
    }

    /// <summary>Selects every column, or clears the selection when all are selected. Does nothing without a model.</summary>
    public void ToggleAllColumns()
    {
        if (_model is null)
        {
            return;
        }

        _model.Selection.ToggleAllColumns();
        SetNeedsDraw();
    }

    /// <summary>
    /// Freezes the columns through the cursor's column, or unfreezes them when they are frozen through it already. Does nothing without a model
    /// or with no columns.
    /// </summary>
    public void ToggleFreezeAtCursor()
    {
        if (_model is null || _model.Layout.ColumnCount == 0)
        {
            return;
        }

        _model.Layout.ToggleFreeze(_model.Position, _model.Position.Column + 1);
        SetNeedsDraw();
    }

    /// <summary>Draws the grid again, for a change made by its owner: the cursor moved by a search, for example.</summary>
    public void Redraw() => SetNeedsDraw();

    /// <summary>
    /// The column name and the full text of the cursor's value, for the value viewer and the copy: the data's full text of a cell.
    /// Null when the grid shows no row.
    /// </summary>
    public (string Title, string Text)? CurrentValue()
    {
        if (_model is null || _model.Layout.RowCount == 0)
        {
            return null;
        }

        GridPosition position = _model.Position;
        GridLayout layout = _model.Layout;
        int row = Math.Clamp(position.Row, 0, layout.RowCount - 1);
        int column = Math.Clamp(position.Column, 0, layout.ColumnCount - 1);
        return (layout.Data.Header(column), layout.Data.FullText(row, column));
    }

    /// <summary>Moves the cursor for a navigation key. Returns false for any other key.</summary>
    /// <param name="key">The key.</param>
    public bool HandleKey(Key key)
    {
        if (_model is null)
        {
            return false;
        }

        GridMove? move = MoveOf(key);
        if (move is not { } gridMove)
        {
            return false;
        }

        GridLayout layout = _model.Layout;
        layout.Move(_model.Position, gridMove, PageRows);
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
        Color cursorRow = CursorRow.For(normal, App?.Driver?.DefaultAttribute);
        Attribute highlighted = RowStripe.Apply(normal, normal.Background, cursorRow);

        // The grid is scrolled to the cursor before the lines are filled, so that the screen row of the cursor is known; -1 when there is no
        // row, and so no cursor row.
        int cursorY = -1;
        if (_model is { } shown && width > 0 && height > 0)
        {
            shown.Layout.ScrollToCursor(shown.Position, width, height);
            if (shown.Layout.RowCount > 0)
            {
                cursorY = shown.Position.Row - shown.Position.FirstRow + 1;
            }
        }

        for (int y = 0; y < height; y++)
        {
            // The whole line is filled first, so the gaps between the cells and the padding to the right edge are shaded too. The cursor's row
            // takes its own background in place of the stripe, whatever its parity.
            Move(0, y);
            SetAttribute(y == cursorY ? highlighted : IsStriped(y) ? striped : normal);
            AddStr(new string(' ', width));
        }

        if (_model is null || width <= 0 || height <= 0)
        {
            return true;
        }

        GridLayout layout = _model.Layout;
        GridPosition position = _model.Position;
        var header = new Attribute(normal.Foreground, normal.Background, TextStyle.Bold);
        var selectedHeader = new Attribute(CursorText, CursorBackground, TextStyle.Bold);
        var dim = new Attribute(DimText, normal.Background);
        var cursor = new Attribute(CursorText, CursorBackground);

        // A selected column's header takes the cursor's colours, and so does the gutter's header when every column is selected. The gutter is
        // the first segment of a line; the separators are the other segments of no column.
        foreach (GridSegment segment in layout.Segments(null, position.FirstColumn, width, position.FrozenColumns))
        {
            GridColumnSelection selection = _model.Selection;
            bool selected = segment.Column >= 0 ? selection.SelectedColumns.Contains(segment.Column) : segment.X == 0 && selection.AllColumnsSelected;
            Move(segment.X, 0);
            SetAttribute(selected ? selectedHeader : header);
            AddStr(segment.Text);
        }

        for (int y = 1; y < height; y++)
        {
            int row = position.FirstRow + y - 1;
            if (row >= layout.RowCount)
            {
                break;
            }

            // The cursor's row takes its own background, and a striped row the stripe; a cell that has the normal background takes it, and a
            // cell with a background of its own keeps it.
            Color? band = y == cursorY ? cursorRow : IsStriped(y) ? stripe : null;
            foreach (GridSegment segment in layout.Segments(row, position.FirstColumn, width, position.FrozenColumns))
            {
                bool isCursor = row == position.Row && segment.Column == position.Column;

                // The row number of the cursor's row is in the normal foreground, so that it reads as the cursor's line.
                Attribute attribute = segment.Column < 0 ? (segment.X == 0 && row == position.Row ? normal : dim)
                    : isCursor ? cursor
                    : layout.IsDim(row, segment.Column) ? dim
                    : normal;

                // A match of a search is drawn in the match colours, whole cell. The cursor's cell keeps the cursor's colours.
                if (!isCursor && segment.Column >= 0 && _highlight?.Invoke(row, segment.Column) == true)
                {
                    attribute = SearchColors.Match(attribute);
                }

                if (band is { } background)
                {
                    attribute = RowStripe.Apply(attribute, normal.Background, background);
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

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (_model is null)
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

        // A single click on a separator freezes the columns to its left, or unfreezes them when they are frozen to it already. It is on the header
        // and on the rows shown, and it moves neither the cursor nor the column selection. Only the single click counts, so a double click
        // toggles once.
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) && mouse.Position is { } point
            && _model.Layout.BoundaryAt(point.X, _model.Position.FirstColumn, Viewport.Width, _model.Position.FrozenColumns) is { } boundary
            && (point.Y == 0 || _model.Position.FirstRow + point.Y - 1 < _model.Layout.RowCount))
        {
            _model.Layout.ToggleFreeze(_model.Position, boundary);
            SetNeedsDraw();
            Clicked?.Invoke();
            return true;
        }

        // A quick second (or third) click arrives as a double (or triple) click; on the header it toggles again, as a single click does.
        bool repeated = mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) || mouse.Flags.HasFlag(MouseFlags.LeftButtonTripleClicked);
        bool clicked = mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || (repeated && mouse.Position is { Y: 0 });
        if (!clicked || mouse.Position is not { } position)
        {
            return base.OnMouseEvent(mouse);
        }

        GridLayout layout = _model.Layout;
        GridPosition cursor = _model.Position;

        // A click on the header selects the column whose name it is on, and a click on the gutter's header every column. The cursor does not
        // move, but the pane takes the focus, as it does for a click on a cell.
        if (position.Y == 0)
        {
            if (layout.ColumnAt(position.X, cursor.FirstColumn, Viewport.Width, cursor.FrozenColumns) is { } headed)
            {
                _model.Selection.ToggleColumn(headed);
            }
            else if (position.X < layout.GutterWidth + 1)
            {
                _model.Selection.ToggleAllColumns();
            }

            SetNeedsDraw();
            Clicked?.Invoke();
            return true;
        }

        // A click on a row moves the cursor to its cell. A click below the last row selects nothing.
        int row = cursor.FirstRow + position.Y - 1;
        if (row >= layout.RowCount)
        {
            return true;
        }

        cursor.Row = row;
        if (layout.ColumnAt(position.X, cursor.FirstColumn, Viewport.Width, cursor.FrozenColumns) is { } column)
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
        if (_model is null)
        {
            return;
        }

        int visible = PageRows;
        GridPosition cursor = _model.Position;
        cursor.FirstRow = Math.Clamp(cursor.FirstRow + rows, 0, Math.Max(0, _model.Layout.RowCount - visible));
        SetNeedsDraw();
    }
}
