using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// A text centred in its area, both across and down, in the normal colours. Cut to the width when it is too wide. Used for the empty states of
/// the window.
/// </summary>
internal sealed class CenteredText : View
{
    private string _caption;

    /// <summary>Creates the view with its text.</summary>
    /// <param name="text">The text to centre.</param>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <c>null</c>.</exception>
    public CenteredText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        CanFocus = false;
        _caption = text;
    }

    /// <summary>The text shown.</summary>
    public string Caption
    {
        get => _caption;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _caption = value;
            SetNeedsDraw();
        }
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        int height = Viewport.Height;
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        string text = TextWidth.Truncate(_caption, width);
        int column = Math.Max(0, (width - TextWidth.Columns(text)) / 2);
        int row = Math.Max(0, height / 2);

        SetAttribute(normal);
        for (int r = 0; r < height; r++)
        {
            Move(0, r);
            AddStr(new string(' ', width));
        }

        Move(column, row);
        AddStr(text);
        return true;
    }
}
