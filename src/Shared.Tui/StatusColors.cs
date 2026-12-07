using Terminal.Gui.Drawing;

namespace Shared.Tui;

/// <summary>
/// The colours of the message line: the band it is drawn on, the status text, and the error colour of a message. The apps' message lines
/// (<see cref="MessageLine"/>) use them, so a band reads the same in every app.
/// </summary>
public static class StatusColors
{
    /// <summary>The background of the message line: the status, the messages and the empty row are all drawn on this band.</summary>
    public static readonly Color Background = new(0x21, 0x25, 0x2B);

    /// <summary>The text colour of the status on the message line's band.</summary>
    public static readonly Color Text = new(0xAB, 0xB2, 0xBF);

    /// <summary>The colour of a message that reports an error.</summary>
    public static readonly Color Error = new(0xD7, 0x5F, 0x5F);
}
