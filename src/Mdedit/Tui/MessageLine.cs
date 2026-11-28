using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tui;

/// <summary>
/// The message line above the key hints: the status (the heading path in view mode, or empty in edit mode), or a message in its place while
/// one is shown. The position of the document is on the title bar (see <see cref="TitleBar"/>), not here. The whole row is a band on
/// <see cref="MdColors.StatusBackground"/>, the padding included, so the line stands apart from the document. The status is drawn in
/// <see cref="MdColors.StatusText"/>; a heading path (set with <c>headingPath</c>) starts with the marker <see cref="HeadingMarker"/>, and
/// a link's status does not. A message is drawn bold, in the error colour when it reports an error, else in the status text colour. It
/// never takes the focus.
/// </summary>
internal sealed class MessageLine : View
{
    /// <summary>The marker in front of a heading path: a section sign and a space. Only a non-empty heading path gets it.</summary>
    public const string HeadingMarker = "§ ";

    private string _status = string.Empty;
    private bool _statusIsHeadingPath;
    private string? _message;
    private bool _messageIsError;

    /// <summary>Creates the line. It shows nothing until <see cref="SetStatus"/> is called.</summary>
    public MessageLine()
    {
        CanFocus = false;
    }

    /// <summary>True while a message replaces the status.</summary>
    public bool HasMessage => _message is not null;

    /// <summary>
    /// Sets the status, which is cut at its right end to the width of the line. A non-empty heading path is drawn after
    /// <see cref="HeadingMarker"/>; the status is otherwise drawn as given.
    /// </summary>
    /// <param name="status">The heading path, the link's status, or empty.</param>
    /// <param name="headingPath">Whether the status is a heading path (true) or something else, such as a link's status (false).</param>
    public void SetStatus(string status, bool headingPath = false)
    {
        ArgumentNullException.ThrowIfNull(status);
        _status = status;
        _statusIsHeadingPath = headingPath;
        SetNeedsDraw();
    }

    /// <summary>Shows a message in place of the status, until <see cref="ClearMessage"/>.</summary>
    /// <param name="text">The message.</param>
    /// <param name="error">Whether the message reports an error.</param>
    public void ShowMessage(string text, bool error)
    {
        ArgumentNullException.ThrowIfNull(text);
        _message = text;
        _messageIsError = error;
        SetNeedsDraw();
    }

    /// <summary>Removes the message, if one is shown, and shows the status again.</summary>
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
    protected override bool OnDrawingContent(DrawContext? context)
    {
        int width = Math.Max(0, Viewport.Width);
        if (width == 0)
        {
            return true;
        }

        string status = _statusIsHeadingPath && _status.Length > 0 ? HeadingMarker + _status : _status;
        string text = TextWidth.Truncate(_message ?? status, width);
        Attribute attribute = _message is null
            ? new Attribute(MdColors.StatusText, MdColors.StatusBackground, TextStyle.None)
            : new Attribute(_messageIsError ? MdColors.Error : MdColors.StatusText, MdColors.StatusBackground, TextStyle.Bold);

        // The row is padded to the width, on the band, so a shorter text clears the longer one drawn before it and the band spans the row.
        Move(0, 0);
        SetAttribute(attribute);
        AddStr(text + new string(' ', Math.Max(0, width - TextWidth.Columns(text))));
        return true;
    }
}
