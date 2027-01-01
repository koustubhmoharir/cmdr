using Scratchpad.Core.Canvas;
using Shared.Tui;
using Terminal.Gui.Input;

namespace Scratchpad.Tui;

/// <summary>
/// The mouse. A click on a block puts the cursor on it, another one goes in, and a double click goes into the text there. A
/// drag does what Shift+arrow does at the place, and on the canvas it moves the view. The wheel moves the view too.
/// </summary>
internal sealed partial class PadWindow
{
    private const int WheelRows = 3;
    private const int WheelColumns = 6;

    // True while the editor works for the mouse: the view then does not follow the cursor.
    private bool _byMouse;

    // The button is down since a press at this position of the view, when the view showed the canvas from this cell.
    private (System.Drawing.Point Position, PadPoint Origin)? _pressed;
    private bool _dragged;

    // The destination of the link that was under the pointer at the last press.
    private string? _pressedLink;

    // The press was on the block that the cursor was on already, so that the click goes in.
    private bool _goesIn;

    // The last click went into a text: a double click that it is part of selects nothing.
    private bool _wentIntoText;

    private bool HandleMouse(Mouse mouse)
    {
        if (mouse.Position is not { } position)
        {
            return false;
        }

        // The horizontal flags contain the vertical ones, so they are tested first.
        MouseFlags flags = mouse.Flags;
        bool shift = flags.HasFlag(MouseFlags.Shift);

        // A Ctrl+click on a link follows it on the click, which comes after the release, so that the press and the release stay with this view.
        // The link is the one that was there at the press, as the press can put the cursor into the text and so lay it out anew.
        if (flags.HasFlag(MouseFlags.LeftButtonPressed) && !flags.HasFlag(MouseFlags.PositionReport))
        {
            _pressedLink = _editor.LinkAt(_view.CellAt(position));
        }

        if (flags.HasFlag(MouseFlags.LeftButtonClicked) && flags.HasFlag(MouseFlags.Ctrl) && !_dragged && _pressedLink is { } url)
        {
            FollowUrl(url);
            return true;
        }

        if (flags.HasFlag(MouseFlags.WheeledLeft) || (shift && flags.HasFlag(MouseFlags.WheeledUp)))
        {
            ScrollView(-WheelColumns, 0);
        }
        else if (flags.HasFlag(MouseFlags.WheeledRight) || (shift && flags.HasFlag(MouseFlags.WheeledDown)))
        {
            ScrollView(WheelColumns, 0);
        }
        else if (flags.HasFlag(MouseFlags.WheeledUp))
        {
            ScrollView(0, -WheelRows);
        }
        else if (flags.HasFlag(MouseFlags.WheeledDown))
        {
            ScrollView(0, WheelRows);
        }
        else if (flags.HasFlag(MouseFlags.LeftButtonDoubleClicked))
        {
            DoubleClick(position);
        }
        else if (flags.HasFlag(MouseFlags.RightButtonClicked))
        {
            ShowMenuAt(position, mouse.ScreenPosition);
        }
        else if (flags.HasFlag(MouseFlags.LeftButtonReleased))
        {
            Release(position);
        }
        else if (flags.HasFlag(MouseFlags.LeftButtonPressed))
        {
            if (flags.HasFlag(MouseFlags.PositionReport))
            {
                Drag(position);
            }
            else
            {
                Press(position);
            }
        }
        else
        {
            return false;
        }

        return true;
    }

    // The canvas does not move while a caption is edited: the field stays over its block.
    private void ScrollView(int columns, int rows)
    {
        if (_caption is null)
        {
            _view.Origin = new PadPoint(_view.Origin.X + columns, _view.Origin.Y + rows);
        }
    }

    private bool ByMouse(Func<PadPoint, bool> command, System.Drawing.Point position)
    {
        _byMouse = true;
        try
        {
            return command(_view.CellAt(position));
        }
        finally
        {
            _byMouse = false;
        }
    }

    private void Press(System.Drawing.Point position)
    {
        ClearMessage();
        _view.SetFocus();
        int? before = (_editor.Cursor as OnBlockCursor)?.Block;
        ByMouse(_editor.PressAt, position);
        _goesIn = before is not null && before == (_editor.Cursor as OnBlockCursor)?.Block;
        _pressed = (position, _view.Origin);
        _dragged = false;
        if (App is { } app && !app.Mouse.IsGrabbed(_view))
        {
            app.Mouse.GrabMouse(_view);
        }
    }

    private void Drag(System.Drawing.Point position)
    {
        if (_pressed is not var (start, origin) || (!_dragged && position == start))
        {
            return;
        }

        _dragged = true;
        if (_editor.Cursor is CanvasCursor)
        {
            _view.Origin = new PadPoint(origin.X + start.X - position.X, origin.Y + start.Y - position.Y);
            return;
        }

        // An edge or a block is taken along at the last row and column of the view, a selection only past them.
        int margin = _editor.Cursor is ContentCursor ? 0 : 1;
        int columns = Beyond(position.X, _view.Viewport.Width);
        int rows = Beyond(position.Y, _view.Viewport.Height);
        if (columns != 0 || rows != 0)
        {
            ScrollView(columns, rows);
        }

        ByMouse(_editor.DragTo, position);

        int Beyond(int at, int size) => at < margin ? -1 : at >= size - margin ? 1 : 0;
    }

    private void Release(System.Drawing.Point position)
    {
        if (_pressed is null)
        {
            return;
        }

        _pressed = null;
        App?.Mouse.UngrabMouse();
        _wentIntoText = !_dragged && _goesIn && ByMouse(_editor.ClickAt, position) && _editor.Cursor is TextCursor;
    }

    private void DoubleClick(System.Drawing.Point position)
    {
        if (_dragged || _wentIntoText)
        {
            return;
        }

        if (_editor.Cursor is CanvasCursor)
        {
            ShowNewBlockMenu();
        }
        else
        {
            ByMouse(_editor.DoubleClickAt, position);
        }
    }

    // The context menu of the place under the pointer. A selection that is there stays.
    private void ShowMenuAt(System.Drawing.Point position, System.Drawing.Point screen)
    {
        ClearMessage();
        _view.SetFocus();
        if (!_editor.IsSelectedAt(_view.CellAt(position)))
        {
            ByMouse(_editor.PressAt, position);
        }

        ShowContextMenu(new System.Drawing.Rectangle(screen, new System.Drawing.Size(1, 1)));
    }
}
