using Dbx.Core.Execution;
using Shared.Tui;
using Shared.Tui.Grid;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The Messages tab: one line per message, with <c>Line &lt;n&gt;: </c> before the messages that have a line. Errors are in the error colour,
/// rows affected are dimmed and other messages are normal. A long line is cut with an ellipsis. The keys move the cursor line and scroll it into
/// view (<see cref="HandleKey"/>); the wheel scrolls without moving the cursor; a left click selects a line. The view does not take the focus.
/// </summary>
internal sealed class MessagesView : View
{
    private static readonly Color DimText = new(0x80, 0x80, 0x80);
    private static readonly Color ErrorText = new(0xFF, 0x6B, 0x6B);
    private static readonly Color CursorText = new(0xFF, 0xFF, 0xFF);
    private static readonly Color CursorBackground = new(0x26, 0x4F, 0x78);

    // The lines moved by one turn of the wheel.
    private const int WheelLines = 3;

    private QueryResults? _results;

    /// <summary>Creates the view, empty.</summary>
    public MessagesView()
    {
        CanFocus = false;
    }

    /// <summary>Raised when a left click selects a line, so that the pane takes the focus.</summary>
    public event Action? Clicked;

    /// <summary>The text of a message as the list shows it: the line prefix, then the text with its control characters marked.</summary>
    /// <param name="message">The message.</param>
    public static string DisplayText(ExecutionMessage message) => Prefix(message) + (ValueText.Format(message.Text) ?? string.Empty);

    /// <summary>The text of a message in full, for the value viewer and the copy: the line prefix, then the text as it is.</summary>
    /// <param name="message">The message.</param>
    public static string FullText(ExecutionMessage message) => Prefix(message) + message.Text;

    /// <summary>The message on the cursor line, or null when there is none.</summary>
    public ExecutionMessage? Current
    {
        get
        {
            if (_results is null || _results.Messages.Count == 0)
            {
                return null;
            }

            return _results.Messages[Math.Clamp(_results.MessagePosition.Row, 0, _results.Messages.Count - 1)];
        }
    }

    /// <summary>Shows the messages of a query tab's results, or nothing.</summary>
    /// <param name="results">The results, or null.</param>
    public void Show(QueryResults? results)
    {
        _results = results;
        SetNeedsDraw();
    }

    /// <summary>Moves the cursor line for a navigation key. Returns false for any other key.</summary>
    /// <param name="key">The key.</param>
    public bool HandleKey(Key key)
    {
        if (_results is null || _results.Messages.Count == 0)
        {
            return false;
        }

        GridPosition position = _results.MessagePosition;
        int last = _results.Messages.Count - 1;
        int page = Math.Max(1, Viewport.Height - 1);
        if (key == Key.CursorUp)
        {
            position.Row--;
        }
        else if (key == Key.CursorDown)
        {
            position.Row++;
        }
        else if (key == Key.PageUp)
        {
            position.Row -= page;
        }
        else if (key == Key.PageDown)
        {
            position.Row += page;
        }
        else if (key == Key.Home)
        {
            position.Row = 0;
        }
        else if (key == Key.End)
        {
            position.Row = last;
        }
        else
        {
            return false;
        }

        position.Row = Math.Clamp(position.Row, 0, last);
        SetNeedsDraw();
        return true;
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        for (int y = 0; y < height; y++)
        {
            Move(0, y);
            SetAttribute(normal);
            AddStr(new string(' ', width));
        }

        if (_results is null || _results.Messages.Count == 0 || width <= 0 || height <= 0)
        {
            return true;
        }

        IReadOnlyList<ExecutionMessage> messages = _results.Messages;
        GridPosition position = _results.MessagePosition;
        Scroll(position, messages.Count, height);
        var error = new Attribute(ErrorText, normal.Background);
        var dim = new Attribute(DimText, normal.Background);
        var cursor = new Attribute(CursorText, CursorBackground);
        for (int y = 0; y < height; y++)
        {
            int index = position.FirstRow + y;
            if (index >= messages.Count)
            {
                break;
            }

            ExecutionMessage message = messages[index];
            Attribute attribute = index == position.Row ? cursor
                : message.Kind == MessageKind.Error ? error
                : message.Kind == MessageKind.RowsAffected ? dim
                : normal;
            Move(0, y);
            SetAttribute(attribute);
            AddStr(TextWidth.Truncate(DisplayText(message), width));
        }

        return true;
    }

    // Keeps the cursor line in view: the first line shown moves to it when it is above, or when it is below the view.
    private static void Scroll(GridPosition position, int count, int height)
    {
        position.Row = Math.Clamp(position.Row, 0, count - 1);
        if (position.Row < position.FirstRow)
        {
            position.FirstRow = position.Row;
        }
        else if (position.Row >= position.FirstRow + height)
        {
            position.FirstRow = position.Row - height + 1;
        }

        position.FirstRow = Math.Clamp(position.FirstRow, 0, Math.Max(0, count - height));
    }

    /// <inheritdoc/>
    protected override bool OnMouseEvent(Mouse mouse)
    {
        if (_results is null || _results.Messages.Count == 0)
        {
            return base.OnMouseEvent(mouse);
        }

        GridPosition position = _results.MessagePosition;
        int count = _results.Messages.Count;
        if (mouse.Flags.HasFlag(MouseFlags.WheeledDown) || mouse.Flags.HasFlag(MouseFlags.WheeledUp))
        {
            int delta = mouse.Flags.HasFlag(MouseFlags.WheeledDown) ? WheelLines : -WheelLines;
            position.FirstRow = Math.Clamp(position.FirstRow + delta, 0, Math.Max(0, count - Viewport.Height));
            SetNeedsDraw();
            return true;
        }

        if (!mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked) || mouse.Position is not { } at)
        {
            return base.OnMouseEvent(mouse);
        }

        int index = position.FirstRow + at.Y;
        if (index < count)
        {
            position.Row = index;
            SetNeedsDraw();
            Clicked?.Invoke();
        }

        return true;
    }

    // The line prefix of a message that has a line of the editor: "Line 12: ", or nothing.
    private static string Prefix(ExecutionMessage message) => message.Line is { } line ? "Line " + line + ": " : string.Empty;
}
