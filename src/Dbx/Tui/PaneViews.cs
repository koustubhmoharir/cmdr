using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Dbx.Tui;

/// <summary>
/// The one-row line between the editor and the results: <c> Results </c> at the left, then a rule to the right edge. Later steps put the result
/// tabs on this row.
/// </summary>
internal sealed class ResultsDivider : View
{
    private const string Caption = " Results ";
    private const char Rule = '─';

    /// <summary>Creates the divider. It cannot take the focus.</summary>
    public ResultsDivider()
    {
        CanFocus = false;
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Viewport.Width;
        string text = TextWidth.Truncate(Caption, width);
        Move(0, 0);
        SetAttribute(GetAttributeForRole(VisualRole.Normal));
        AddStr(text);
        AddStr(new string(Rule, Math.Max(0, width - TextWidth.Columns(text))));
        return true;
    }
}

/// <summary>
/// The results pane before any query has run: <c>No results yet.</c> in the dimmed text colour, at the top left. It can take the focus, so that F6
/// reaches it.
/// </summary>
internal sealed class ResultsPlaceholder : View
{
    private const string Placeholder = "No results yet.";

    /// <summary>The colour of the dimmed text.</summary>
    private static readonly Color Dim = new(0x80, 0x80, 0x80);

    /// <summary>Creates the placeholder.</summary>
    public ResultsPlaceholder()
    {
        CanFocus = true;
    }

    /// <inheritdoc/>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        int width = Viewport.Width;
        Move(0, 0);
        SetAttribute(new Attribute(Dim, normal.Background));
        AddStr(TextWidth.Truncate(Placeholder, width));
        return true;
    }
}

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
