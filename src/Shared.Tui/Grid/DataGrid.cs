using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;
using Point = System.Drawing.Point;

namespace Shared.Tui.Grid;

/// <summary>
/// The grid of a model: the header and the rows as <see cref="GridLayout"/> lays them out, the cursor cell highlighted, and the cells drawn in
/// the style the data gives them (see <see cref="GridCellStyle"/>: dim for NULL in dbx, edited and marked cells in csvedit).
/// The keys move the cursor and scroll it into view (<see cref="HandleKey"/>); the wheel scrolls the rows without moving the cursor; a left
/// click selects the cell, and a click on the header toggles a column (or every column, on the gutter's header) without moving the cursor. A
/// click on a separator toggles freezing. With AreaFreezeControls enabled only header separators respond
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
/// <para>
/// <b>Range selection.</b> With <see cref="AllowsRangeSelection"/> on, the cells between the anchor and the cursor are selected (see
/// <see cref="GridPosition.AnchorRow"/> and <see cref="SelectedRange"/>). Shift extends the range while keeping the starting cell current;
/// a move without Shift clears the range. A left drag from a cell selects the rectangle from the press, which stays current, to the pointer, scrolling past the top
/// and bottom edges; a click on the gutter of a row selects that row. The selected cells are drawn on <see cref="SelectionBackground"/>, and the
/// cursor cell keeps the cursor's colours. With the option off the grid behaves as before (dbx).
/// </para>
/// <para>
/// <b>Inactive cursor.</b> The grid does not take the focus, so it says whether its owner has it: with <see cref="Active"/> false the cursor cell
/// is drawn on <see cref="InactiveCursorBackground"/> in the cell's own colours, so that the cursor's place stays visible without the cursor's
/// blue claiming the focus. The cursor's row band is the same either way.
/// </para>
/// <para>
/// <b>Dim tail.</b> A cell whose data gives a <see cref="IGridData.DimFrom"/> index is drawn in two runs: the text before the index in the
/// cell's own style, the rest (and an ellipsis cut inside it) dim. The cursor cell keeps the cursor's colours whole, unless the grid is inactive,
/// when its tail is dim on the inactive background. Searches match the whole cell's text, the tail included.
/// </para>
/// </remarks>
public sealed class DataGrid : View
{
    private static readonly Color DimText = new(0x80, 0x80, 0x80);
    private static readonly Color CursorText = new(0xFF, 0xFF, 0xFF);
    private static readonly Color CursorBackground = CursorRow.Background;

    /// <summary>
    /// The background of the selected cells of a range selection: a lighter blue than <see cref="CursorRow.Background"/>, so that the cursor's row
    /// and the selection read apart, and the cursor cell (on the cursor's colours) stands out in the selection.
    /// </summary>
    public static readonly Color SelectionBackground = new(0x3A, 0x62, 0x8C);

    /// <summary>
    /// The background of the cursor cell while the grid is not <see cref="Active"/>: a grey that marks where the cursor is without claiming the
    /// focus, which the cursor's blue does.
    /// </summary>
    public static readonly Color InactiveCursorBackground = new(0x4C, 0x56, 0x6A);

    /// <summary>
    /// The background of an edited cell (<see cref="GridCellStyle.Edited"/>): a dark amber, the SheetKraft "edited cells yellow" darkened so that
    /// <see cref="EditedText"/> reads on the dark and the light themes alike.
    /// </summary>
    public static readonly Color EditedBackground = new(0xB8, 0x86, 0x0B);

    /// <summary>The text of an edited cell: black, which reads on <see cref="EditedBackground"/> in both themes.</summary>
    public static readonly Color EditedText = new(0x00, 0x00, 0x00);

    /// <summary>The text of a marked cell (<see cref="GridCellStyle.Marked"/>): a blue that reads as a note on either theme's background.</summary>
    public static readonly Color MarkedText = new(0x3F, 0x8F, 0xB8);

    /// <summary>The Nord frost foreground of a computed cell.</summary>
    private static readonly Color ComputedText = new(0x88, 0xC0, 0xD0);
    private static readonly Color HeaderLetter = new(0xA3, 0xBE, 0x8C);
    private static readonly Color HeaderLetterDark = new(0x35, 0x60, 0x2B);
    private static readonly Color HeaderType = new(0x91, 0x9A, 0xA5);
    private static readonly Color HeaderTypeDark = new(0x49, 0x53, 0x5F);

    // The rows moved by one turn of the wheel.
    private const int WheelRows = 3;

    private IGridModel? _model;
    private Func<int, int, bool>? _highlight;
    private bool _active = true;
    private IDriver? _subscribedDriver;

    // The state of a left press on a row, until its release: the cell the press began on, whether the gutter, and whether the pointer moved.
    // A click that followed a drag is not a click: _suppressClick drops the Clicked event that some drivers send after the release.
    private bool _pressed;
    private bool _pressedGutter;
    private GridCell _pressCell;
    private bool _dragged;
    private bool _suppressClick;
    private bool _separatorPressed;
    private bool _separatorDragged;
    private bool _suppressSeparatorClick;
    private int _separatorMouseX;

    /// <summary>Creates the grid, showing nothing until it is given a model.</summary>
    public DataGrid()
    {
        CanFocus = false;

        // The driver, and so the terminal's default colors, is known once the view is initialized in the application.
        Initialized += (_, _) => Subscribe();
    }

    /// <summary>Raised when a left click selects a cell or a drag ends, so that the pane takes the focus and shows the cursor's place.</summary>
    public event Action? Clicked;

    /// <summary>
    /// Raised on a left double click on a cell (not on the header or the gutter), after the cursor has moved to it: the owner opens an editor
    /// there. The arguments are the row and the column, zero-based.
    /// </summary>
    public event Action<int, int>? CellActivated;

    /// <summary>Raised on a right click on a cell, with its zero-based row and column, without moving the cursor.</summary>
    public event Action<int, int>? CellRightClicked;

    /// <summary>
    /// Raised on a right click on a column's header cell (not on the gutter's header), with the column's index, zero-based. The click is taken only
    /// when there is a handler: with none, a right click is passed on as before.
    /// </summary>
    public event Action<int>? ColumnRightClicked;

    /// <summary>Raised when the rows are scrolled by <see cref="ScrollRows"/> (the wheel, a drag, Ctrl+Up and Ctrl+Down), so that an overlay on a cell can follow it.</summary>
    public event Action? Scrolled;

    /// <summary>
    /// Raised when the terminal pastes text while the grid has the focus (a bracketed paste). The text is sanitized as the view base does (tabs and
    /// line breaks kept). With no handler the paste is not taken.
    /// </summary>
    public event Action<string>? PasteRequested;

    /// <summary>Raised when a requested freeze cannot fit or belongs to the formula area.</summary>
    public event Action<string>? FreezeRefused;

    /// <summary>The model shown, or null.</summary>
    public IGridModel? Model => _model;

    /// <summary>A cell being referenced by an inline editor, independent of the grid cursor and selection.</summary>
    public (int Row, int Column)? ReferenceCell
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SetNeedsDraw();
        }
    }

    /// <summary>
    /// Whether the grid has a range selection: Shift with a move, a left drag and a click on the gutter select rectangles of cells (see the class
    /// remarks). Off by default, so that dbx's grid is unchanged.
    /// </summary>
    public bool AllowsRangeSelection { get; set; }

    /// <summary>Enables header-only freeze controls and a draggable area divider.</summary>
    public bool AreaFreezeControls { get; set; }

    /// <summary>
    /// Whether the grid's owner has the focus. The owner sets it from its focus (the grid cannot take the focus itself). While it is false the
    /// cursor cell is drawn on <see cref="InactiveCursorBackground"/> in the cell's own colours, and its dim tail (see
    /// <see cref="IGridData.DimFrom"/>) is dim on that background; while it is true the cursor cell is drawn in the cursor's colours. It is true
    /// by default, so an owner that never sets it keeps the cursor's look. Setting a different value redraws the grid.
    /// </summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value)
            {
                return;
            }

            _active = value;
            SetNeedsDraw();
        }
    }

    /// <summary>
    /// The rectangle of the range selection, from the anchor to the cursor or the whole area after Select All, or null when there is no range (or the option is off). The callers
    /// that act on the selection fall back to the cursor cell when it is null.
    /// </summary>
    public GridRange? SelectedRange
    {
        get
        {
            if (!AllowsRangeSelection || _model is null || _model.Layout.RowCount == 0 || _model.Layout.ColumnCount == 0)
            {
                return null;
            }

            GridPosition position = _model.Position;
            if (position.AnchorRow is not { } anchorRow || position.AnchorColumn is not { } anchorColumn)
            {
                return null;
            }

            GridLayout layout = _model.Layout;
            if (position.AllSelected)
            {
                return new GridRange(0, AreaFirst(layout, position.Column), layout.RowCount - 1, AreaLast(layout, position.Column));
            }

            var anchor = new GridCell(Math.Clamp(anchorRow, 0, layout.RowCount - 1), Math.Clamp(anchorColumn, 0, layout.ColumnCount - 1));
            var cursor = new GridCell(Math.Clamp(position.Row, 0, layout.RowCount - 1), Math.Clamp(position.Column, AreaFirst(layout, anchor.Column), AreaLast(layout, anchor.Column)));
            return GridRange.Between(anchor, cursor);
        }
    }

    /// <summary>
    /// Selects every cell of the active area; the current cell stays where it is. Does nothing
    /// when the range selection is off or the grid has no cells.
    /// </summary>
    public void SelectAll()
    {
        if (!AllowsRangeSelection || _model is null || _model.Layout.RowCount == 0 || _model.Layout.ColumnCount == 0)
        {
            return;
        }

        GridPosition position = _model.Position;
        position.ClearRange();
        position.AnchorRow = position.Row;
        position.AnchorColumn = position.Column;
        position.AllSelected = true;
        SetNeedsDraw();
    }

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

        _model.Selection.ToggleColumn(_model.Position.Column, _model.Layout.AreaBoundary);
        SetNeedsDraw();
    }

    /// <summary>Selects every column, or clears the selection when all are selected. Does nothing without a model.</summary>
    public void ToggleAllColumns()
    {
        if (_model is null)
        {
            return;
        }

        _model.Selection.ToggleAllColumns(_model.Position.Column, _model.Layout.AreaBoundary);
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

        if (AreaFreezeControls)
            TryFreeze(_model.Position.Column + 1);
        else
            _model.Layout.ToggleFreeze(_model.Position, _model.Position.Column + 1);
        SetNeedsDraw();
    }

    private void TryFreeze(int count)
    {
        if (_model is null) return;
        GridLayout layout = _model.Layout;
        if (!layout.TryToggleFreeze(_model.Position, count, Viewport.Width))
            FreezeRefused?.Invoke(layout.AreaBoundary is { } boundary && count > boundary
                ? "Freeze columns in the file area" : "Too many columns to freeze");
    }

    /// <summary>Toggles the area divider pin when the grid has one.</summary>
    public void ToggleSeparator()
    {
        if (_model is null || _model.Layout.AreaBoundary is null) return;
        _model.Layout.ToggleSeparator(_model.Position, Viewport.Width);
        SetNeedsDraw();
    }

    /// <summary>Moves the area divider by one keyboard step.</summary>
    public void StepSeparator(int direction)
    {
        if (_model is null || _model.Layout.AreaBoundary is null) return;
        _model.Layout.StepSeparator(_model.Position, Viewport.Width, direction);
        SetNeedsDraw();
    }

    private static int AreaFirst(GridLayout layout, int column) =>
        layout.AreaBoundary is > 0 and var boundary && boundary < layout.ColumnCount && column >= boundary ? boundary : 0;

    private static int AreaLast(GridLayout layout, int column) =>
        layout.AreaBoundary is > 0 and var boundary && boundary < layout.ColumnCount && column < boundary ? boundary - 1 : layout.ColumnCount - 1;

    private void ClearSelectionOnCrossing(GridLayout layout, int previous, int current)
    {
        if (_model is not null && layout.AreaBoundary is > 0 and var boundary && boundary < layout.ColumnCount
            && (previous < boundary) != (current < boundary))
            _model.Selection.ClearOtherArea(current, boundary);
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

    /// <summary>
    /// The screen rectangle, relative to the grid, of the text area of a visible cell: one row high, and as wide as the cell's shown text (cut at
    /// the right edge). The grid is scrolled to the cursor first, as it is when drawn, so the cursor's cell is always visible. The header is row -1.
    /// Null when the cell is not shown (scrolled out, or past the last row or column) or the grid has no model.
    /// </summary>
    /// <param name="row">The row, zero-based, or -1 for the header.</param>
    /// <param name="column">The column, zero-based.</param>
    public System.Drawing.Rectangle? CellRect(int row, int column)
    {
        if (_model is null || Viewport.Width <= 0 || Viewport.Height <= 0 || column < 0 || column >= _model.Layout.ColumnCount)
        {
            return null;
        }

        GridLayout layout = _model.Layout;
        GridPosition position = _model.Position;
        // Opening an editor on the starting cell can bring it back from outside the selection viewport.
        if (column == position.Column && (row == position.Row || row == -1)) position.FollowRangeEnd = false;
        layout.ScrollToCursor(position, Viewport.Width, Viewport.Height);
        return VisibleCellRect(row, column);
    }

    /// <summary>Screen bounds of an already visible cell or header (-1), without scrolling or changing selection.</summary>
    public System.Drawing.Rectangle? VisibleCellBounds(int row, int column)
    {
        if (_model is null || VisibleCellRect(row, column) is not { } rect) return null;
        if (row == -1) rect = new(rect.X, 0, rect.Width, _model.Layout.HeaderRows);
        return new System.Drawing.Rectangle(ViewportToScreen(rect.Location), rect.Size);
    }

    private System.Drawing.Rectangle? VisibleCellRect(int row, int column)
    {
        GridLayout layout = _model!.Layout;
        GridPosition position = _model.Position;
        int y;
        if (row == -1)
        {
            y = layout.HeaderRows - 1;
            if (y >= Viewport.Height) return null;
        }
        else
        {
            int offset = row - position.FirstRow;
            if (row < 0 || row >= layout.RowCount || offset < 0 || offset >= Viewport.Height - layout.HeaderRows)
            {
                return null;
            }

            y = offset + layout.HeaderRows;
        }

        foreach (GridSegment segment in layout.Segments(row == -1 ? null : row, position, Viewport.Width))
        {
            if (segment.Column == column)
            {
                return new System.Drawing.Rectangle(segment.X, y, TextWidth.Columns(segment.Text), 1);
            }
        }

        return null;
    }

    /// <summary>
    /// Shift extends a selection from the current cell. An ordinary move clears the selection
    /// and moves from that same cell. Returns false for other keys.
    /// </summary>
    /// <param name="key">The key.</param>
    public bool HandleKey(Key key)
    {
        if (_model is null)
        {
            return false;
        }

        GridMove? move = MoveOf(AllowsRangeSelection ? key.NoShift : key);
        if (move is not { } gridMove)
        {
            return false;
        }

        GridLayout layout = _model.Layout;
        GridPosition position = _model.Position;
        if (AllowsRangeSelection && key.IsShift)
        {
            var end = new GridCell(position.AnchorRow ?? position.Row, position.AnchorColumn ?? position.Column);
            var target = layout.MoveCell(end, gridMove, PageRows);
            position.AnchorRow = target.Row;
            position.AnchorColumn = Math.Clamp(target.Column, AreaFirst(layout, position.Column), AreaLast(layout, position.Column));
            position.FollowRangeEnd = true;
        }
        else
        {
            if (AllowsRangeSelection) position.ClearRange();
            int previousColumn = position.Column;
            layout.Move(position, gridMove, PageRows);
            ClearSelectionOnCrossing(layout, previousColumn, position.Column);
        }
        SetNeedsDraw();
        return true;
    }

    // The rows of a page: the rows below the header.
    private int PageRows => Math.Max(1, Viewport.Height - (_model?.Layout.HeaderRows ?? 1));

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
    protected override bool OnPaste(string text)
    {
        if (PasteRequested is null)
        {
            return base.OnPaste(text);
        }

        PasteRequested(text);
        return true;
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
                int offset = shown.Position.Row - shown.Position.FirstRow;
                if (offset >= 0) cursorY = offset + shown.Layout.HeaderRows;
            }
        }

        for (int y = 0; y < height; y++)
        {
            // The whole line is filled first, so the gaps between the cells and the padding to the right edge are shaded too. The cursor's row
            // takes its own background in place of the stripe, whatever its parity.
            Move(0, y);
            SetAttribute(y == cursorY ? highlighted : IsStriped(y, _model?.Layout.HeaderRows ?? 1) ? striped : normal);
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
        var edited = new Attribute(EditedText, EditedBackground);
        var marked = new Attribute(MarkedText, normal.Background);
        var computed = new Attribute(ComputedText, normal.Background);
        var divider = new Attribute(ComputedText, normal.Background, TextStyle.Bold);
        Color contrast = normal.Background.A != 0 ? normal.Background : App?.Driver?.DefaultAttribute?.Background ?? normal.Background;
        var pinnedDivider = new Attribute(ColorContrast.Pick(new Color(0x00, 0xFF, 0xFF), new Color(0x00, 0x72, 0x78), contrast), normal.Background, TextStyle.Bold);
        var areaDivider = new Attribute(ColorContrast.Pick(new Color(0x58, 0xA6, 0xB0), new Color(0x00, 0x68, 0x70), contrast), normal.Background, TextStyle.Bold);
        var frozenDivider = new Attribute(ColorContrast.Pick(new Color(0xFF, 0xE0, 0x00), new Color(0x88, 0x68, 0x00), contrast), normal.Background, TextStyle.Bold);
        Attribute? BoundaryAttribute(GridSegment segment) => !AreaFreezeControls || segment.Column >= 0 ? null
            : segment.Text.Contains('█') ? pinnedDivider
            : segment.Text.Contains('║') ? areaDivider
            : segment.Text.Contains('┃') ? frozenDivider : null;
        var cursor = new Attribute(CursorText, CursorBackground);
        var reference = new Attribute(new Color(0x20, 0x29, 0x22), HeaderLetter, TextStyle.Bold);
        GridRange? range = SelectedRange;

        // Both plain and two-row headers use the same name colours. Selection changes the background.
        var name = new Attribute(AppLook.ColumnHeader(contrast), normal.Background, TextStyle.Bold);
        var selectedName = new Attribute(AppLook.ColumnHeader(CursorBackground), CursorBackground, TextStyle.Bold);
        for (int headerRow = 0; headerRow < Math.Min(layout.HeaderRows, height); headerRow++)
        {
            foreach (GridSegment segment in layout.Segments(null, position, width))
            {
                GridColumnSelection selection = _model.Selection;
                bool selected = segment.Column >= 0 ? selection.SelectedColumns.Contains(segment.Column) : segment.X == 0 && selection.AllColumnsSelected;
                Move(segment.X, headerRow);
                if (segment.Column < 0)
                {
                    bool areaBoundary = segment.Boundary == layout.AreaBoundary && segment.Text.Contains('║');
                    SetAttribute(BoundaryAttribute(segment) ?? (areaBoundary ? divider : selected ? selectedHeader : header));
                    AddStr(segment.Text);
                    continue;
                }

                Attribute nameAttribute = selected ? selectedName : name;
                if (headerRow == 1 || layout.Data.HeaderParts(segment.Column) is not { } parts)
                {
                    SetAttribute(nameAttribute);
                    AddStr(headerRow == 1
                        ? TextWidth.Truncate(layout.HeaderName(segment.Column), TextWidth.Columns(segment.Text))
                        : segment.Text);
                    continue;
                }

                Color background = nameAttribute.Background;
                Color contrastBackground = selected ? CursorBackground : contrast;
                var letterAttribute = new Attribute(ColorContrast.Pick(HeaderLetter, HeaderLetterDark, contrastBackground), background, TextStyle.Bold);
                int widthBeforeType = Math.Max(0, layout.Widths[segment.Column] - TextWidth.Columns(parts.Type + parts.Mark));
                int letterWidth = Math.Min(TextWidth.Columns(parts.Letter), widthBeforeType);
                (string letter, string remainder) = SplitAtColumn(segment.Text, letterWidth);
                SetAttribute(letterAttribute);
                AddStr(letter);
                (string type, string mark) = SplitAtColumn(remainder, widthBeforeType - letterWidth + TextWidth.Columns(parts.Type));
                SetAttribute(new Attribute(ColorContrast.Pick(HeaderType, HeaderTypeDark, contrastBackground), background));
                AddStr(type);
                if (mark.Length > 0)
                {
                    SetAttribute(nameAttribute);
                    AddStr(mark);
                }
            }
        }

        for (int y = layout.HeaderRows; y < height; y++)
        {
            int row = position.FirstRow + y - layout.HeaderRows;
            if (row >= layout.RowCount)
            {
                break;
            }

            // The cursor's row takes its own background, and a striped row the stripe; a cell that has the normal background takes it, and a
            // cell with a background of its own keeps it.
            Color? band = y == cursorY ? cursorRow : IsStriped(y, layout.HeaderRows) ? stripe : null;
            foreach (GridSegment segment in layout.Segments(row, position, width))
            {
                bool isCursor = row == position.Row && segment.Column == position.Column;
                bool cursorActive = isCursor && Active;

                // The row number of the cursor's row is in the normal foreground, so that it reads as the cursor's line. An inactive cursor cell
                // keeps the cell's own foreground on the inactive cursor's background.
                Attribute attribute = BoundaryAttribute(segment) ?? (segment.Column < 0 && segment.Boundary == layout.AreaBoundary && segment.Text.Contains('║') ? divider
                    : segment.Column < 0 ? (segment.X == 0 && row == position.Row ? normal : dim)
                    : cursorActive ? cursor
                    : layout.Data.Style(row, segment.Column) switch
                    {
                        GridCellStyle.Dim => dim,
                        GridCellStyle.Edited => edited,
                        GridCellStyle.Marked => marked,
                        GridCellStyle.Computed => computed,
                        _ => normal,
                    });
                if (isCursor && !Active)
                {
                    attribute = new Attribute(attribute.Foreground, InactiveCursorBackground);
                }

                // The dim tail of a cell is drawn in the dim colour on the cell's own background, and it takes the same adjustments as the rest
                // of the cell. The cursor cell keeps the cursor's colours whole while the grid is active.
                int tailColumn = segment.Column >= 0 && !cursorActive ? layout.DimColumn(row, segment.Column) : -1;
                Attribute tail = new(DimText, attribute.Background);

                // A selected cell takes the selection's background; the cursor's cell keeps the cursor's colours.
                bool selectedCell = !isCursor && range is { } selected && selected.Contains(row, segment.Column);

                // A match of a search is drawn in the match colours, whole cell. The cursor's cell keeps the cursor's colours unless it is a match:
                // then it takes the active match's colours whether or not the grid has the focus, over the cursor, the inactive cursor and the band.
                bool matched = !isCursor && segment.Column >= 0 && _highlight?.Invoke(row, segment.Column) == true;
                bool cursorMatched = isCursor && segment.Column >= 0 && _highlight?.Invoke(row, segment.Column) == true;
                Attribute Paint(Attribute value)
                {
                    if (ReferenceCell == (row, segment.Column)) return reference;

                    if (cursorMatched)
                    {
                        return SearchColors.Active(value);
                    }

                    if (selectedCell)
                    {
                        value = new Attribute(value.Foreground, SelectionBackground);
                    }

                    if (matched)
                    {
                        value = SearchColors.Match(value);
                    }

                    value = band is { } background ? RowStripe.Apply(value, normal.Background, background) : value;
                    if (!matched && segment.Column >= 0)
                    {
                        Color actualBackground = value.Background.A != 0 ? value.Background : App?.Driver?.DefaultAttribute?.Background ?? value.Background;
                        if (layout.Data.CellForeground(row, segment.Column, actualBackground) is { } foreground)
                            value = new Attribute(foreground, value.Background);
                    }

                    return value;
                }

                if (tailColumn < 0)
                {
                    Move(segment.X, y);
                    SetAttribute(Paint(attribute));
                    AddStr(segment.Text);
                    continue;
                }

                // The text before the dim tail, then the tail: the tail's column is within the fitted text, and the text may be cut at the right
                // edge of the line, which the split respects.
                (string before, string after) = SplitAtColumn(segment.Text, tailColumn);
                Move(segment.X, y);
                SetAttribute(Paint(attribute));
                AddStr(before);
                if (after.Length > 0)
                {
                    Move(segment.X + TextWidth.Columns(before), y);
                    SetAttribute(Paint(tail));
                    AddStr(after);
                }
            }
        }

        return true;
    }

    // Whether a screen row is striped: the rows below the header are numbered from 0, and the odd-numbered ones are striped, so the rows
    // 2, 4, … of the screen. The header (row 0) is not.
    private static bool IsStriped(int y, int headerRows) => y >= headerRows && (y - headerRows) % 2 == 1;

    // The text split at a display column: the graphemes that start before the column, and the graphemes from it on. A text shorter than the
    // column is all before.
    private static (string Before, string After) SplitAtColumn(string text, int column)
    {
        int x = 0;
        foreach ((int offset, _, int columns) in TextWidth.Graphemes(text))
        {
            if (x >= column)
            {
                return (text[..offset], text[offset..]);
            }

            x += columns;
        }

        return (text, string.Empty);
    }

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

        // A double click on a cell moves the cursor there and raises CellActivated, so that the owner can open an editor. It is taken before the
        // range handling, so that the second press of the double click does not start a drag.
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) && mouse.Position is { Y: >= 1 } activated && TryCellAt(activated, out int activatedRow, out int activatedColumn))
        {
            GridPosition target = _model.Position;
            if (AllowsRangeSelection)
            {
                target.ClearRange();
            }

            target.Row = activatedRow;
            ClearSelectionOnCrossing(_model.Layout, target.Column, activatedColumn);
            target.Column = activatedColumn;
            SetNeedsDraw();
            Clicked?.Invoke();
            CellActivated?.Invoke(activatedRow, activatedColumn);
            return true;
        }

        // A right click on a column's header is raised with the column, when the owner has a handler (the owner shows its menu for the column).
        if (ColumnRightClicked is { } onRightClick && mouse.Flags.HasFlag(MouseFlags.RightButtonClicked) && mouse.Position is { } header && header.Y >= 0 && header.Y < _model.Layout.HeaderRows
            && _model.Layout.ColumnAt(header.X, _model.Position, Viewport.Width) is { } rightClicked)
        {
            onRightClick(rightClicked);
            return true;
        }

        if (CellRightClicked is { } onCellRightClick && mouse.Flags.HasFlag(MouseFlags.RightButtonClicked)
            && mouse.Position is { } cell && TryCellAt(cell, out int cellRow, out int cellColumn))
        {
            onCellRightClick(cellRow, cellColumn);
            return true;
        }

        if (AreaFreezeControls && HandleSeparatorMouse(mouse))
        {
            return true;
        }

        if (AllowsRangeSelection && HandleRangeMouse(mouse))
        {
            return true;
        }

        // In area mode only header separators are controls. Other grid users also accept row separators.
        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) && mouse.Position is { } point
            && _model.Layout.BoundaryAt(point.X, _model.Position, Viewport.Width) is { } boundary
            && (point.Y >= 0 && (point.Y < _model.Layout.HeaderRows || (!AreaFreezeControls && _model.Position.FirstRow + point.Y - _model.Layout.HeaderRows < _model.Layout.RowCount))))
        {
            if (boundary == _model.Layout.AreaBoundary)
                ToggleSeparator();
            else if (AreaFreezeControls)
                TryFreeze(boundary);
            else
                _model.Layout.ToggleFreeze(_model.Position, boundary);
            SetNeedsDraw();
            Clicked?.Invoke();
            return true;
        }

        // A quick second (or third) click arrives as a double (or triple) click; on the header it toggles again, as a single click does.
        bool repeated = mouse.Flags.HasFlag(MouseFlags.LeftButtonDoubleClicked) || mouse.Flags.HasFlag(MouseFlags.LeftButtonTripleClicked);
        bool clicked = mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || (repeated && mouse.Position is { } repeatPoint && repeatPoint.Y >= 0 && repeatPoint.Y < _model.Layout.HeaderRows);
        if (!clicked || mouse.Position is not { } position)
        {
            return base.OnMouseEvent(mouse);
        }

        GridLayout layout = _model.Layout;
        GridPosition cursor = _model.Position;

        // Header selections stay in one area. Crossing the divider also switches the active area.
        if (position.Y >= 0 && position.Y < layout.HeaderRows)
        {
            if (layout.ColumnAt(position.X, cursor, Viewport.Width) is { } headed)
            {
                if (layout.AreaBoundary is { } boundaryColumn)
                {
                    cursor.ClearRange();
                    if ((headed < boundaryColumn) != (cursor.Column < boundaryColumn)) cursor.Column = headed;
                }
                _model.Selection.ToggleColumn(headed, layout.AreaBoundary);
            }
            else if (position.X < layout.GutterWidth + 1)
            {
                _model.Selection.ToggleAllColumns(_model.Position.Column, _model.Layout.AreaBoundary);
            }

            SetNeedsDraw();
            Clicked?.Invoke();
            return true;
        }

        // A click on a row moves the cursor to its cell. A click below the last row selects nothing.
        int row = cursor.FirstRow + position.Y - layout.HeaderRows;
        if (row >= layout.RowCount)
        {
            return true;
        }

        // With the range selection on, a click drops the range; a click on the gutter selects the whole row, from its first column to its last.
        if (AllowsRangeSelection)
        {
            cursor.ClearRange();
        }

        cursor.Row = row;
        if (AllowsRangeSelection && position.X < layout.GutterWidth + 1)
        {
            cursor.AnchorRow = row;
            cursor.AnchorColumn = AreaLast(layout, cursor.Column);
            cursor.Column = AreaFirst(layout, cursor.Column);
        }
        else if (layout.ColumnAt(position.X, cursor, Viewport.Width) is { } column)
        {
            ClearSelectionOnCrossing(layout, cursor.Column, column);
            cursor.Column = column;
        }

        SetNeedsDraw();
        Clicked?.Invoke();
        return true;
    }

    private bool HandleSeparatorMouse(Mouse mouse)
    {
        bool clicked = mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked);
        if (_separatorPressed && mouse.Flags.HasFlag(MouseFlags.PositionReport)
            && !mouse.Flags.HasFlag(MouseFlags.LeftButtonReleased) && mouse.Position is { } moved)
        {
            int delta = moved.X - _separatorMouseX;
            if (delta != 0)
            {
                _separatorDragged = true;
                _separatorMouseX = moved.X;
                _model!.Layout.MoveSeparator(_model.Position, Viewport.Width, delta);
                SetNeedsDraw();
            }
            return true;
        }

        if (_separatorPressed && mouse.Flags.HasFlag(MouseFlags.LeftButtonReleased))
        {
            bool dragged = _separatorDragged;
            _separatorPressed = false;
            _separatorDragged = false;
            App?.Mouse.UngrabMouse();
            _suppressSeparatorClick = dragged && !clicked;
            return dragged || !clicked;
        }

        if (_suppressSeparatorClick && clicked)
        {
            _suppressSeparatorClick = false;
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed) && mouse.Position is { } point)
        {
            _suppressSeparatorClick = false;
            GridLayout layout = _model!.Layout;
            if (point.Y >= 0 && point.Y < layout.HeaderRows && layout.AreaBoundary is { } boundary
                && layout.BoundaryAt(point.X, _model.Position, Viewport.Width) == boundary)
            {
                _separatorPressed = true;
                _separatorDragged = false;
                _separatorMouseX = point.X;
                App?.Mouse.GrabMouse(this);
                return true;
            }
        }
        return false;
    }

    // The cell under a point of the rows (below the header): its row and column. False on the header, the gutter, a separator, or below the last row.
    private bool TryCellAt(Point point, out int row, out int column)
    {
        row = -1;
        column = -1;
        if (_model is null || point.Y < _model.Layout.HeaderRows)
        {
            return false;
        }

        GridLayout layout = _model.Layout;
        GridPosition position = _model.Position;
        row = position.FirstRow + point.Y - layout.HeaderRows;
        if (row >= layout.RowCount || layout.ColumnAt(point.X, position, Viewport.Width) is not { } found)
        {
            return false;
        }

        column = found;
        return true;
    }

    // The left button's press, drag and release on the rows, for the range selection. A press on a row starts a drag, which extends the range
    // while the pointer moves; the release ends it. Returns true when the event is taken. A click (LeftButtonClicked) that is not the end of a
    // drag is not taken: it goes on to the click handling, which places the cursor (or selects the row, on the gutter).
    private bool HandleRangeMouse(Mouse mouse)
    {
        bool clicked = mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked);
        bool moving = mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed) && mouse.Flags.HasFlag(MouseFlags.PositionReport);
        if (moving)
        {
            if (!_pressed || mouse.Position is not { } moved)
            {
                return false;
            }

            DragTo(moved);
            return true;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonReleased) && _pressed)
        {
            bool wasDragged = _dragged;
            _pressed = false;
            _dragged = false;
            App?.Mouse.UngrabMouse();

            // A drag's release may be followed by a click of the same gesture, which is not a click.
            _suppressClick = wasDragged && !clicked;
            if (wasDragged)
            {
                Clicked?.Invoke();
            }

            return !clicked || wasDragged;
        }

        if (mouse.Flags.HasFlag(MouseFlags.LeftButtonPressed) && mouse.Position is { } point)
        {
            _suppressClick = false;

            // The header is a click (a column's selection); a press below the last row is nothing.
            int row = _model!.Position.FirstRow + point.Y - _model.Layout.HeaderRows;
            if (point.Y < _model.Layout.HeaderRows || row >= _model.Layout.RowCount)
            {
                return false;
            }

            bool gutter = point.X < _model.Layout.GutterWidth + 1;
            int column = gutter
                ? AreaFirst(_model.Layout, _model.Position.Column)
                : _model.Layout.ColumnAt(point.X, _model.Position, Viewport.Width) ?? _model.Position.Column;
            _pressed = true;
            _dragged = false;
            _pressedGutter = gutter;
            _pressCell = new GridCell(row, column);
            App?.Mouse.GrabMouse(this);
            return true;
        }

        if (_suppressClick && clicked)
        {
            _suppressClick = false;
            return true;
        }

        return false;
    }

    // Puts the cursor on the press cell, and extends the range from it to the cell under a drag's pointer. A pointer above or below the rows
    // scrolls them by one row. A pointer off the columns (the gutter's side, or past the right edge) keeps the range's column; a drag from the
    // gutter selects whole rows.
    private void DragTo(Point point)
    {
        if (_model is null || _model.Layout.RowCount == 0)
        {
            return;
        }

        GridLayout layout = _model.Layout;
        GridPosition position = _model.Position;
        int row;
        if (point.Y < _model.Layout.HeaderRows)
        {
            ScrollRows(-1);
            row = position.FirstRow;
        }
        else if (point.Y >= Viewport.Height)
        {
            ScrollRows(1);
            row = position.FirstRow + PageRows - 1;
        }
        else
        {
            row = position.FirstRow + point.Y - layout.HeaderRows;
        }

        row = Math.Clamp(row, 0, layout.RowCount - 1);
        int column = _pressedGutter
            ? AreaLast(layout, _pressCell.Column)
            : layout.ColumnAt(point.X, position, Viewport.Width) ?? (_dragged ? position.AnchorColumn : null) ?? _pressCell.Column;
        column = Math.Clamp(column, AreaFirst(layout, _pressCell.Column), AreaLast(layout, _pressCell.Column));
        if (!_dragged && (row != _pressCell.Row || (!_pressedGutter && column != _pressCell.Column)))
        {
            _dragged = true;
        }

        position.Row = _pressCell.Row;
        ClearSelectionOnCrossing(layout, position.Column, _pressCell.Column);
        position.Column = _pressCell.Column;
        if (_dragged)
        {
            position.AnchorRow = row;
            position.AnchorColumn = column;
            position.FollowRangeEnd = true;
        }

        SetNeedsDraw();
    }

    /// <summary>
    /// Scrolls the rows by a number of rows, keeping the cursor where it is: the wheel and the drag scroll it past the cursor. With
    /// <paramref name="keepCursor"/> the scroll is refused when it would move the cursor's row out of the view (mdedit's Ctrl+Up and Ctrl+Down): a
    /// scroll past either end is refused too.
    /// </summary>
    /// <param name="rows">The rows to scroll: positive moves the rows up (the view down).</param>
    /// <param name="keepCursor">True to refuse a scroll that would leave the cursor's row out of the view.</param>
    public void ScrollRows(int rows, bool keepCursor = false)
    {
        if (_model is null)
        {
            return;
        }

        int visible = PageRows;
        GridPosition cursor = _model.Position;
        int last = Math.Max(0, _model.Layout.RowCount - visible);
        int target = cursor.FirstRow + rows;
        if (keepCursor && (target < 0 || target > last || cursor.Row < target || cursor.Row >= target + visible))
        {
            return;
        }

        cursor.FirstRow = Math.Clamp(target, 0, last);
        SetNeedsDraw();
        Scrolled?.Invoke();
    }
}
