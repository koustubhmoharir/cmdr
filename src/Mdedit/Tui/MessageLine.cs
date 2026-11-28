using Shared.Tui;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace Mdedit.Tui;

/// <summary>
/// The message line above the key hints: the status (the heading path in view mode, or empty in edit mode), or a message in its place while
/// one is shown. The position of the document is on the title bar (see <see cref="TitleBar"/>), not here. A message is drawn bold, in the
/// error colour when it reports an error. It never takes the focus.
/// </summary>
internal sealed class MessageLine : View
{
    private string _status = string.Empty;
    private string? _message;
    private bool _messageIsError;

    /// <summary>Creates the line. It shows nothing until <see cref="SetStatus"/> is called.</summary>
    public MessageLine()
    {
        CanFocus = false;
    }

    /// <summary>True while a message replaces the status.</summary>
    public bool HasMessage => _message is not null;

    /// <summary>Sets the status, which is cut at its right end to the width of the line.</summary>
    /// <param name="status">The heading path, or empty.</param>
    public void SetStatus(string status)
    {
        ArgumentNullException.ThrowIfNull(status);
        _status = status;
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

        Attribute normal = GetAttributeForRole(VisualRole.Normal);
        string text = TextWidth.Truncate(_message ?? _status, width);
        Attribute attribute = _message is null
            ? normal
            : new Attribute(_messageIsError ? MdColors.Error : normal.Foreground, normal.Background, TextStyle.Bold);

        // The row is padded to the width, so a shorter text clears the longer one drawn before it.
        Move(0, 0);
        SetAttribute(attribute);
        AddStr(text + new string(' ', Math.Max(0, width - TextWidth.Columns(text))));
        return true;
    }
}
