using Cfgedit.Core.Model;
using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Cfgedit.Tui;

/// <summary>
/// The detail line above the key hints: the path of the focused part, its kind, and the description of the place (its help, or the value's own
/// description), on one line and cut with an ellipsis at the width. A table cell shows its logical value instead. A message replaces the detail
/// while it is shown. The line has a right part (the window's information, or the caret's place in text mode), drawn at the right edge. It is drawn
/// as the other editors' message lines are (see <see cref="MessageLine"/>). It never takes the focus.
/// </summary>
internal sealed class DetailLine : View
{
    private ConfigDocument? _document;
    private DocNode? _node;
    private DocPart? _part;
    private string? _message;
    private bool _messageIsError;
    private string _info = string.Empty;

    // The table's cell, when a table cell is shown instead of a part: its path, kind and raw value (null when the tree's part is shown).
    private string? _cellPath;
    private string? _cellKind;
    private string? _cellValue;

    // The schema problem of the focused part (or of its node), shown in place of the description: "✗ message", and how many more there are.
    private string? _problem;
    private int _problemMore;

    // The description of the place (the value's own, or the node's help), appended to the line after a dash (see Describe).
    private string? _description;

    /// <summary>Creates the line. It shows nothing until <see cref="Show"/> is called.</summary>
    public DetailLine()
    {
        CanFocus = false;
    }

    /// <summary>
    /// Shows the focused part of a node. The part is null for a node with no part of its own. When <paramref name="problem"/> is given, the
    /// line shows it in place of the path and kind: the marker and the message, then <c> (+n)</c> when <paramref name="more"/> is more than zero.
    /// The problem is cut at the width before the count, so the count stays visible. Without a problem, the line is the path, the kind and, when
    /// there is one, <c> — </c> and the description (see <see cref="Describe"/>).
    /// </summary>
    /// <param name="document">The document the node belongs to, or null to show nothing.</param>
    /// <param name="node">The node.</param>
    /// <param name="part">The focused part.</param>
    /// <param name="problem">The problem's text, such as <c>✗ message</c>, or null for the description.</param>
    /// <param name="more">How many other problems the node or part has.</param>
    /// <param name="description">The description of the place from its schema (one value's own, or the node's), or null.</param>
    public void Show(ConfigDocument? document, DocNode? node, DocPart? part, string? problem = null, int more = 0, string? description = null)
    {
        _document = document;
        _node = node;
        _part = part;
        _cellPath = null;
        _problem = problem;
        _problemMore = more;
        _description = description;
        SetNeedsDraw();
    }

    /// <summary>The problem's text at a width: the text cut with an ellipsis, then the count, as <c> (+n)</c> when there are more.</summary>
    /// <param name="problem">The problem's text.</param>
    /// <param name="more">The number of other problems.</param>
    /// <param name="width">The width in columns.</param>
    public static string ProblemText(string problem, int more, int width)
    {
        string suffix = more > 0 ? $" (+{more})" : string.Empty;
        return TextWidth.Truncate(problem, width - TextWidth.Columns(suffix)) + suffix;
    }

    /// <summary>
    /// Shows a table cell: its path, its kind and its value. The value is the logical value, with an empty JSON string as <c>""</c>; it
    /// is cut at the width like a part's value. The cell replaces the part until <see cref="Show"/> is called.
    /// </summary>
    /// <param name="path">The path of the cell, or of the row for the index column.</param>
    /// <param name="kind">The kind, such as <c>string</c>, or <c>missing</c>.</param>
    /// <param name="value">The logical value, or empty.</param>
    public void ShowCell(string path, string kind, string value)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(value);
        _document = null;
        _node = null;
        _part = null;
        _problem = null;
        _cellPath = path;
        _cellKind = kind;
        _cellValue = value;
        SetNeedsDraw();
    }

    /// <summary>
    /// The text the line shows at a width: the path, two spaces and the kind, then <c> — </c> and the description when there is one. The description
    /// is on one line (its white space collapsed). The whole is cut at the width with an ellipsis. The value is not shown: a table cell's is, by
    /// <see cref="ShowCell"/>.
    /// </summary>
    /// <param name="document">The document.</param>
    /// <param name="node">The node.</param>
    /// <param name="part">The focused part, or null.</param>
    /// <param name="description">The description, or null for none.</param>
    /// <param name="width">The width in columns.</param>
    public static string Describe(ConfigDocument document, DocNode node, DocPart? part, string? description, int width)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(node);
        return Line(PathText.Format(document, node, part), PathText.KindName(node, part), description, width);
    }

    /// <summary>
    /// The detail line's text from its parts: the path, two spaces, the kind, then <c> — </c> and the description (white space collapsed) when there
    /// is one, cut at the width with an ellipsis. Pure: the parts are given as text.
    /// </summary>
    /// <param name="path">The path of the place, as the line shows it.</param>
    /// <param name="kind">The kind of the part, such as <c>number</c>.</param>
    /// <param name="description">The description, or null or blank for none.</param>
    /// <param name="width">The width in columns.</param>
    internal static string Line(string path, string kind, string? description, int width)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(kind);
        string text = path + "  " + kind;
        if (HelpContent.Collapsed(description) is { Length: > 0 } one)
        {
            text += " — " + one;
        }

        return TextWidth.Truncate(text, width);
    }

    /// <summary>The path, the kind and the value, separated by two spaces, cut at the width.</summary>
    private static string Compose(string path, string kind, string value, int width) =>
        TextWidth.Truncate(path + "  " + kind + "  " + value, width);

    /// <summary>
    /// Sets the info at the right edge of the line: the window's title information (its format, mode and schema), and the caret's place in text
    /// mode. It stays while a message is shown, takes at most half the line, and the rest is cut with a gap of two columns before it (see
    /// <see cref="RightPartLayout"/>). Empty for none, and then the line is drawn as without it.
    /// </summary>
    /// <param name="info">The info, or empty.</param>
    public void SetInfo(string info)
    {
        ArgumentNullException.ThrowIfNull(info);
        _info = info;
        SetNeedsDraw();
    }

    /// <summary>True while a message replaces the detail.</summary>
    public bool HasMessage => _message is not null;

    /// <summary>
    /// Shows a message in place of the detail until <see cref="ClearMessage"/> is called. An error is drawn in the error colour, and
    /// information in the normal one.
    /// </summary>
    /// <param name="text">The message.</param>
    /// <param name="error">Whether the message is an error.</param>
    public void ShowMessage(string text, bool error)
    {
        ArgumentNullException.ThrowIfNull(text);
        _message = text;
        _messageIsError = error;
        SetNeedsDraw();
    }

    /// <summary>Removes the message, so that the detail comes back.</summary>
    public void ClearMessage()
    {
        if (_message is null)
        {
            return;
        }

        _message = null;
        SetNeedsDraw();
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The whole row is a band on <see cref="BarColors.Background"/>, as the message line's is. The detail is drawn in <see cref="BarColors.Text"/>, a
    /// message in bold: in <see cref="StatusColors.Error"/> when it is an error. The right part is drawn in the plain attribute.
    /// </remarks>
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Math.Max(0, Viewport.Width);
        if (width == 0)
        {
            return true;
        }

        // The info stays at the right edge, also while a message is shown; the rest of the line is cut to the columns it leaves.
        RightPartLayout layout = RightPartLayout.For(width, _info);
        width = layout.LeftWidth;
        var plain = new Attribute(BarColors.Text, BarColors.Background, TextStyle.None);
        Move(0, 0);
        if (_message is not null)
        {
            SetAttribute(new Attribute(_messageIsError ? StatusColors.Error : BarColors.Text, BarColors.Background, TextStyle.Bold));
            AddStr(TextWidth.Fit(_message, width));
        }
        else
        {
            string text = _cellPath is not null
                ? Compose(_cellPath, _cellKind!, RowLayout.DisplayValue(_cellValue!, width), width)
                : _problem is not null ? ProblemText(_problem, _problemMore, width)
                : _document is null || _node is null ? string.Empty
                : Describe(_document, _node, _part, _description, width);
            SetAttribute(plain);
            AddStr(TextWidth.Fit(text, width));
        }

        // The gap and the info, on the band in the plain attribute.
        SetAttribute(plain);
        AddStr(new string(' ', layout.RightStart - width) + layout.Right);
        return true;
    }
}
