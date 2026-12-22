using Terminal.Gui.Drawing;

namespace Shared.Tui;

/// <summary>
/// The fixed colours of the bars: the tab row and the title bar, the band of the message line (<see cref="MessageLine"/>), logvu's status bar,
/// and other fixed-colour bar elements. These RGB values are independent of the theme's roles.
/// </summary>
public static class BarColors
{
    /// <summary>The background of a bar.</summary>
    public static readonly Color Background = new(0x2E, 0x34, 0x40);

    /// <summary>The text of a bar.</summary>
    public static readonly Color Text = new(0xE5, 0xE9, 0xF0);

    /// <summary>The fixed background of header buttons and the foreground of divider lines.</summary>
    public static readonly Color TargetBackground = new(0x4C, 0x56, 0x6A);

    /// <summary>The bright shortcut colour for header buttons and plain keys.</summary>
    public static readonly Color TargetKey = new(0xEB, 0xCB, 0x8B);

    /// <summary>The text of fixed-colour header buttons.</summary>
    public static readonly Color TargetText = new(0xEC, 0xEF, 0xF4);
}
