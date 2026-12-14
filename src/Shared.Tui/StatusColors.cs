using Terminal.Gui.Drawing;

namespace Shared.Tui;

/// <summary>
/// The colours of the message line's messages. The band the line is drawn on and its status text are <see cref="BarColors"/>, as the tab row
/// is. The apps' message lines (<see cref="MessageLine"/>) use these, so an error reads the same in every app.
/// </summary>
public static class StatusColors
{
    /// <summary>The colour of a message that reports an error, on the message line's band.</summary>
    public static readonly Color Error = new(0xE8, 0x7B, 0x7B);
}
